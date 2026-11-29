using System.Text.Json;
using fyserver.Models;
using fyserver.Serialization;
using fyserver.Services;

namespace fyserver.Endpoints;

/// <summary>
/// 游戏客户端的观战入口。客户端开始观战时发送 only_info=false（match_id=-1），
/// 之后以 only_info=true 带上 match_id 与下一个需要的 action_id 轮询新动作。
/// 返回体与重连/回放相同；不含 match 字段表示“等待对局开始”。
/// </summary>
public static class SpectateEndpoints
{
    private const string SpectatorRole = "spectator";

    public static IEndpointRouteBuilder MapSpectateEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapMethods("/matches/v2/spectate", ["PUT", "POST"], SpectateAsync);
        return app;
    }

    private static async Task<IResult> SpectateAsync(JsonElement payload, HttpContext context, AuthService auth,
        FriendService friends, MatchManagerService matches, MatchHistoryService history, CodecService codec)
    {
        var user = await auth.GetUserFromAuthAsync(context);
        if (user == null) return Results.Unauthorized();
        if (payload.ValueKind != JsonValueKind.Object ||
            !payload.TryGetProperty("player_to_spectate_id", out var targetNode) ||
            !targetNode.TryGetInt32(out var targetId) || targetId <= 0 || targetId == user.Id)
            return Results.BadRequest();
        var onlyInfo = payload.TryGetProperty("only_info", out var infoNode) && infoNode.ValueKind == JsonValueKind.True;
        var actionId = payload.TryGetProperty("action_id", out var actionNode) && actionNode.TryGetInt32(out var a) ? a : 0;
        var matchId = payload.TryGetProperty("match_id", out var matchNode) && matchNode.TryGetInt32(out var m) ? m : -1;

        // 观战能看到双方手牌与牌库：仅限好友，或由后台授予 spectator 角色的账号。
        if (!user.Roles.Contains(SpectatorRole) &&
            !await friends.AreFriendsAsync(user.Id, targetId, context.RequestAborted))
            return Results.StatusCode(StatusCodes.Status403Forbidden);

        var polling = onlyInfo && matchId > 0;
        var match = polling ? matches.GetMatch(matchId) : matches.FindOngoingMatch(targetId);
        if (match != null && match.HasPlayer(targetId))
        {
            // 不允许借观战查看自己正在进行的对局。
            if (match.HasPlayer(user.Id)) return Results.StatusCode(StatusCodes.Status403Forbidden);

            var info = match.MatchStartingInfo;
            var mulliganLeft = match.MulliganLeft;
            var mulliganRight = match.MulliganRight;
            var ended = !string.IsNullOrEmpty(match.WinnerSide);
            // 双方调度完成后起始局面才确定。
            if (info != null && mulliganLeft != null && mulliganRight != null && (polling || !ended))
            {
                var actions = match.GetActionsByMinActionId(polling ? actionId : 0);
                var state = MatchViewBuilder.Build(info, actions, codec, targetId, mulliganLeft, mulliganRight);
                state.Match = state.Match with
                {
                    CurrentActionId = match.currentActionId,
                    CurrentTurn = match.Turns,
                    PlayerStatusLeft = match.PlayerStatusLeft,
                    PlayerStatusRight = match.PlayerStatusRight,
                    Status = ended ? GameConstants.Finished : "running",
                    WinnerSide = match.WinnerSide ?? ""
                };
                return Results.Json(state, FyJsonContext.Default.MatchReconnect);
            }
        }

        // 对局已从内存移除：从历史记录补齐观战者还没收到的动作。
        if (polling)
        {
            var record = await history.GetAsync(matchId, context.RequestAborted);
            if (record?.Summary.Status == "completed" && record.StartingInfo != null &&
                (record.Summary.LeftPlayerId == targetId || record.Summary.RightPlayerId == targetId) &&
                record.Summary.LeftPlayerId != user.Id && record.Summary.RightPlayerId != user.Id)
            {
                var actions = await MatchViewBuilder.LoadActionsAsync(history, matchId, Math.Max(actionId - 1, 0), context.RequestAborted);
                if (actions != null)
                {
                    var state = MatchViewBuilder.BuildFinished(record, actions, codec, targetId);
                    return Results.Json(state, FyJsonContext.Default.MatchReconnect);
                }
            }
        }

        return Results.Json(new EmptyResponseDto(), FyJsonContext.Default.EmptyResponseDto);
    }
}
