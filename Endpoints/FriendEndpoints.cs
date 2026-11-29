using System.Text.Json;
using fyserver.Models;
using fyserver.Serialization;
using fyserver.Services;

namespace fyserver.Endpoints;

/// <summary>好友列表、好友申请与好友对战邀请。</summary>
public static class FriendEndpoints
{
    private const int PreviousOpponentCount = 10;

    public static IEndpointRouteBuilder MapFriendEndpoints(this IEndpointRouteBuilder app)
    {
        // 带前缀的形式兼容旧客户端拼出的地址。
        foreach (var pattern in new[] { "/players/{id:int}/friends", "/{prefix}/players/{id:int}/friends" })
        {
            app.MapGet(pattern, ListAsync);
            app.MapPost(pattern, AddAsync);
            // 客户端用 {"friend_id": n, "status": "accepted"} 同意申请。
            app.MapMethods(pattern, ["PUT", "PATCH"], RespondAsync);
            app.MapDelete(pattern, RemoveAsync);
        }

        app.MapGet("/players/notifications/{id:int}", async (int id, HttpContext context, AuthService auth) =>
        {
            if (await auth.GetPlayerIdFromAuthAsync(context) != id) return Results.Unauthorized();
            return Results.Text("[]", "application/json");
        });
        app.MapPost("/players/notifications/{id:int}", ChallengeAsync);

        return app;
    }

    private static async Task<IResult> ListAsync(int id, HttpContext context, AuthService auth, UserStoreService users,
        FriendService friends, MatchManagerService matches, MatchHistoryService history, WebSocketHubService hub)
    {
        var playerId = await auth.GetPlayerIdFromAuthAsync(context);
        if (playerId <= 0) return Results.Unauthorized();
        if (playerId != id) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var cancellationToken = context.RequestAborted;

        if (context.Request.Query["action"] == "get-status")
        {
            if (!int.TryParse(context.Request.Query["friend_id"], out var friendId)) return Results.BadRequest();
            var link = await friends.GetAsync(playerId, friendId, cancellationToken);
            // 非好友不透露在线与对战状态。
            var accepted = link?.Accepted == true;
            var status = new FriendStatusResponse(friendId, link?.StatusFor(playerId) ?? "none",
                accepted && hub.TryGetClient(friendId, out _), accepted ? BusyStatus(matches, friendId) : null);
            return Results.Json(status, FyJsonContext.Default.FriendStatusResponse);
        }

        var entries = new List<FriendEntry>();
        foreach (var link in await friends.ListAsync(playerId, cancellationToken))
        {
            var other = await users.GetByIdAsync(link.Other(playerId));
            if (other == null) continue;
            entries.Add(new FriendEntry(other.Id, other.Name, other.Tag, link.StatusFor(playerId),
                link.Accepted && hub.TryGetClient(other.Id, out _), link.Accepted ? BusyStatus(matches, other.Id) : null));
        }

        var opponents = new List<PreviousOpponent>();
        var seen = new HashSet<int>();
        foreach (var summary in await history.ListRecentAsync(PreviousOpponentCount, playerId: playerId, cancellationToken: cancellationToken))
        {
            var isLeft = summary.LeftPlayerId == playerId;
            var opponentId = isLeft ? summary.RightPlayerId : summary.LeftPlayerId;
            if (opponentId <= 0 || opponentId == playerId || !seen.Add(opponentId)) continue;
            var opponent = await users.GetByIdAsync(opponentId);
            if (opponent == null) continue;

            var record = await history.GetAsync(summary.MatchId, cancellationToken);
            var data = record?.StartingInfo?.MatchAndStartingData.Match;
            var deckId = isLeft ? data?.DeckIdRight : data?.DeckIdLeft;
            var deck = deckId is { } key && opponent.Decks.TryGetValue(key, out var found)
                ? found.DeckCode.Split('~')[0]
                : "";
            opponents.Add(new PreviousOpponent(opponent.Id, opponent.Name, opponent.Tag, deck));
        }

        return Results.Json(new FriendsResponse(entries, opponents), FyJsonContext.Default.FriendsResponse);
    }

    private static async Task<IResult> AddAsync(int id, JsonElement body, HttpContext context, AuthService auth,
        UserStoreService users, FriendService friends, WebSocketHubService hub)
    {
        var playerId = await auth.GetPlayerIdFromAuthAsync(context);
        if (playerId <= 0) return Results.Unauthorized();
        if (playerId != id) return Results.StatusCode(StatusCodes.Status403Forbidden);

        User? target = null;
        if (ReadInt(body, "friend_id") is > 0 and { } friendId)
            target = await users.GetByIdAsync(friendId);
        else if (ReadString(body, "friend_name") is { Length: > 0 } name && ReadInt(body, "friend_tag") is { } tag)
            target = (await users.GetAllUsersAsync()).FirstOrDefault(u =>
                u.Tag == tag && string.Equals(u.Name, name, StringComparison.OrdinalIgnoreCase));
        else
            return Failure(400, "缺少好友 ID 或名称与 Tag");

        if (target == null || target.Name == User.AnonymousName) return Failure(404, "没有找到该玩家");

        var result = await friends.RequestAsync(playerId, target.Id, context.RequestAborted);
        return await CompleteAsync(result, playerId, target.Id, hub);
    }

    private static async Task<IResult> RespondAsync(int id, JsonElement body, HttpContext context, AuthService auth,
        FriendService friends, WebSocketHubService hub)
    {
        var playerId = await auth.GetPlayerIdFromAuthAsync(context);
        if (playerId <= 0) return Results.Unauthorized();
        if (playerId != id) return Results.StatusCode(StatusCodes.Status403Forbidden);
        if (ReadInt(body, "friend_id") is not { } friendId) return Failure(400, "缺少 friend_id");

        if (ReadString(body, "status") is { } status && status != "accepted")
        {
            if (!await friends.RemoveAsync(playerId, friendId, context.RequestAborted)) return Failure(404, "好友关系不存在");
            return await CompleteAsync(new FriendResult(200, "已拒绝"), playerId, friendId, hub);
        }

        var result = await friends.AcceptAsync(playerId, friendId, context.RequestAborted);
        return await CompleteAsync(result, playerId, friendId, hub);
    }

    private static async Task<IResult> RemoveAsync(int id, HttpContext context, AuthService auth,
        FriendService friends, ChallengeService challenges, WebSocketHubService hub)
    {
        var playerId = await auth.GetPlayerIdFromAuthAsync(context);
        if (playerId <= 0) return Results.Unauthorized();
        if (playerId != id) return Results.StatusCode(StatusCodes.Status403Forbidden);

        // DELETE 带请求体，手动读取。
        int? friendId = null;
        try
        {
            using var document = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted);
            friendId = ReadInt(document.RootElement, "friend_id");
        }
        catch (JsonException) { }
        if (friendId is not { } other) return Failure(400, "缺少 friend_id");

        if (!await friends.RemoveAsync(playerId, other, context.RequestAborted)) return Failure(404, "好友关系不存在");
        challenges.CancelFor(playerId);
        await hub.SendRefreshFriendsAsync(other, playerId);
        return Results.NoContent();
    }

    /// <summary>
    /// 好友对战邀请。str_1 为动作：request/cancel 由邀请者发给对方，accept/decline 由被邀请者提交到自己的地址。
    /// 服务端校验后经 WebSocket 转发；双方随后以 extra_data = "challenge:对方ID" 进入大厅。
    /// </summary>
    private static async Task<IResult> ChallengeAsync(int id, JsonElement body, HttpContext context, AuthService auth,
        FriendService friends, ChallengeService challenges, MatchManagerService matches, WebSocketHubService hub)
    {
        var playerId = await auth.GetPlayerIdFromAuthAsync(context);
        if (playerId <= 0) return Results.Unauthorized();
        if (ReadString(body, "notification") != "challenge") return Failure(400, "未知通知类型");
        var action = ReadString(body, "str_1");
        if (ReadInt(body, "from_player_id") is not { } fromId) return Failure(400, "缺少 from_player_id");

        // inviter 是 from_player_id；request/cancel 时它必须是本人。
        var fromInviter = action is "request" or "cancel";
        if (!fromInviter && action is not ("accept" or "decline")) return Failure(400, "未知操作");
        if (fromInviter ? fromId != playerId : id != playerId) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var otherId = fromInviter ? id : fromId;

        if (!await friends.AreFriendsAsync(playerId, otherId, context.RequestAborted)) return Failure(403, "对方不是你的好友");

        if (action == "request")
        {
            if (!hub.TryGetClient(otherId, out _)) return Failure(400, "对方不在线");
            if (BusyStatus(matches, playerId) != null) return Failure(409, "你正在对战中");
            if (BusyStatus(matches, otherId) != null) return Failure(409, "对方正在对战中");
            if (!challenges.TryInvite(playerId, otherId)) return Failure(409, "你或对方还有未处理的对战邀请");
        }
        else if (!(fromInviter ? challenges.TryTake(playerId, otherId) : challenges.TryTake(otherId, playerId)))
        {
            return Failure(404, "对战邀请不存在或已过期");
        }

        var payload = new ChallengeNotification(
            Id: ReadInt(body, "id") ?? 1,
            FromPlayerId: fromId,
            Notification: "challenge",
            Int1: ReadInt(body, "int_1") ?? 0,
            Int2: ReadInt(body, "int_2") ?? 0,
            Str1: action!,
            Str2: ReadString(body, "str_2") ?? "");
        await hub.SendToUserAsync(otherId, new WebSocketMessage(
            Message: "challenge",
            Channel: "notification",
            Context: JsonSerializer.Serialize(payload, FyJsonContext.Default.ChallengeNotification),
            Timestamp: DateTime.UtcNow.ToString("o"),
            Sender: playerId.ToString(),
            Receiver: otherId.ToString()));
        return Results.StatusCode(StatusCodes.Status201Created);
    }

    /// <summary>玩家正在进行真人对局时返回 "pvp"，否则为 null。</summary>
    public static string? BusyStatus(MatchManagerService matches, int userId) =>
        matches.FindOngoingMatch(userId) != null ? "pvp" : null;

    private static async Task<IResult> CompleteAsync(FriendResult result, int playerId, int otherId, WebSocketHubService hub)
    {
        if (!result.Ok) return Failure(result.StatusCode, result.Message);
        await hub.SendRefreshFriendsAsync(otherId, playerId);
        return Results.Json(new FriendIdResponse(otherId), FyJsonContext.Default.FriendIdResponse, statusCode: result.StatusCode);
    }

    private static IResult Failure(int statusCode, string message) =>
        Results.Text(message, "text/plain; charset=utf-8", statusCode: statusCode);

    private static int? ReadInt(JsonElement body, string name)
    {
        if (body.ValueKind != JsonValueKind.Object || !body.TryGetProperty(name, out var value)) return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)) return number;
        return value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), out number) ? number : null;
    }

    private static string? ReadString(JsonElement body, string name) =>
        body.ValueKind == JsonValueKind.Object && body.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
