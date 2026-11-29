using System.Data.Common;
using System.Text.Json;
using fyserver.Models;
using fyserver.Serialization;

namespace fyserver.Services;

/// <summary>好友操作结果。StatusCode 直接作为 HTTP 状态码返回。</summary>
public sealed record FriendResult(int StatusCode, string Message)
{
    public bool Ok => StatusCode < 300;
}

/// <summary>
/// 好友关系的规则与持久化。关系单独存放（不写入玩家对象，避免与卡组等整对象保存互相覆盖）：
/// 关系型模式使用 fy_friends 表，本地模式使用 data/friends.json。
/// </summary>
public sealed class FriendService(UserDatabaseConfigurationService databaseConfiguration)
{
    public const int MaxFriends = 100;
    public const int MaxPendingRequests = 50;
    private const string LocalPath = "./data/friends.json";

    // 单进程服务：所有读写串行化，使数量上限与“是否已存在”的判断保持原子。
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _schemaKey;

    public Task<List<FriendLink>> ListAsync(int userId, CancellationToken cancellationToken = default) =>
        WithGateAsync(() => LoadAsync(userId, cancellationToken), cancellationToken);

    public async Task<FriendLink?> GetAsync(int userId, int otherId, CancellationToken cancellationToken = default) =>
        (await ListAsync(userId, cancellationToken)).FirstOrDefault(x => x.Other(userId) == otherId);

    public async Task<bool> AreFriendsAsync(int userId, int otherId, CancellationToken cancellationToken = default) =>
        (await GetAsync(userId, otherId, cancellationToken))?.Accepted == true;

    /// <summary>发送好友申请；对方已经向自己发过申请时直接成为好友。</summary>
    public Task<FriendResult> RequestAsync(int userId, int targetId, CancellationToken cancellationToken = default) =>
        WithGateAsync(async () =>
        {
            if (userId == targetId) return new FriendResult(400, "不能添加自己为好友");
            var mine = await LoadAsync(userId, cancellationToken);
            var existing = mine.FirstOrDefault(x => x.Other(userId) == targetId);
            if (existing != null)
            {
                if (existing.Accepted) return new FriendResult(409, "你们已经是好友了");
                if (existing.RequesterId == userId) return new FriendResult(409, "好友申请已发送，请等待对方同意");
                return await AcceptCoreAsync(existing, userId, mine, cancellationToken);
            }

            var theirs = await LoadAsync(targetId, cancellationToken);
            if (mine.Count(x => x.Accepted) >= MaxFriends) return new FriendResult(409, $"好友数量已达上限（{MaxFriends}）");
            if (theirs.Count(x => x.Accepted) >= MaxFriends) return new FriendResult(409, "对方好友数量已达上限");
            if (mine.Count(x => !x.Accepted && x.RequesterId == userId) >= MaxPendingRequests)
                return new FriendResult(409, $"待处理的好友申请已达上限（{MaxPendingRequests}）");
            if (theirs.Count(x => !x.Accepted && x.RequesterId != targetId) >= MaxPendingRequests)
                return new FriendResult(409, "对方待处理的好友申请已满");

            await SaveAsync(new FriendLink(Math.Min(userId, targetId), Math.Max(userId, targetId), userId, false), cancellationToken);
            return new FriendResult(201, "好友申请已发送");
        }, cancellationToken);

    public Task<FriendResult> AcceptAsync(int userId, int requesterId, CancellationToken cancellationToken = default) =>
        WithGateAsync(async () =>
        {
            var mine = await LoadAsync(userId, cancellationToken);
            var link = mine.FirstOrDefault(x => x.Other(userId) == requesterId);
            if (link == null || link.Accepted || link.RequesterId != requesterId)
                return new FriendResult(404, "没有来自该玩家的好友申请");
            return await AcceptCoreAsync(link, userId, mine, cancellationToken);
        }, cancellationToken);

    /// <summary>删除好友、拒绝或撤回申请。</summary>
    public Task<bool> RemoveAsync(int userId, int otherId, CancellationToken cancellationToken = default) =>
        WithGateAsync(() => DeleteAsync(Math.Min(userId, otherId), Math.Max(userId, otherId), cancellationToken), cancellationToken);

    public async Task RemoveAllAsync(int userId, CancellationToken cancellationToken = default)
    {
        foreach (var link in await ListAsync(userId, cancellationToken))
            await RemoveAsync(userId, link.Other(userId), cancellationToken);
    }

    private async Task<FriendResult> AcceptCoreAsync(FriendLink link, int userId, List<FriendLink> mine, CancellationToken cancellationToken)
    {
        if (mine.Count(x => x.Accepted) >= MaxFriends) return new FriendResult(409, $"好友数量已达上限（{MaxFriends}）");
        var theirs = await LoadAsync(link.Other(userId), cancellationToken);
        if (theirs.Count(x => x.Accepted) >= MaxFriends) return new FriendResult(409, "对方好友数量已达上限");
        await SaveAsync(link with { Accepted = true }, cancellationToken);
        return new FriendResult(201, "已成为好友");
    }

    private async Task<T> WithGateAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try { return await action(); }
        finally { _gate.Release(); }
    }

    // ---- 持久化（调用方持有 _gate） ----

    private UserDatabaseSettings Settings() =>
        databaseConfiguration.Load() ?? throw new InvalidOperationException("用户数据库尚未完成初始化");

    private async Task<List<FriendLink>> LoadAsync(int userId, CancellationToken cancellationToken)
    {
        var settings = Settings();
        if (settings.Provider == "local")
            return (await ReadLocalAsync(cancellationToken)).Where(x => x.UserLow == userId || x.UserHigh == userId).ToList();

        await using var connection = await OpenAsync(settings, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT user_low, user_high, requester_id, accepted FROM fy_friends WHERE user_low = @user OR user_high = @user";
        MatchHistoryService.AddParameter(command, "@user", userId);
        var result = new List<FriendLink>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            result.Add(new FriendLink(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3) != 0));
        return result;
    }

    private async Task SaveAsync(FriendLink link, CancellationToken cancellationToken)
    {
        var settings = Settings();
        if (settings.Provider == "local")
        {
            var all = await ReadLocalAsync(cancellationToken);
            all.RemoveAll(x => x.UserLow == link.UserLow && x.UserHigh == link.UserHigh);
            all.Add(link);
            await WriteLocalAsync(all, cancellationToken);
            return;
        }

        await using var connection = await OpenAsync(settings, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = settings.Provider == "postgresql"
            ? "INSERT INTO fy_friends (user_low, user_high, requester_id, accepted) VALUES (@low, @high, @requester, @accepted) ON CONFLICT (user_low, user_high) DO UPDATE SET requester_id = EXCLUDED.requester_id, accepted = EXCLUDED.accepted"
            : "INSERT INTO fy_friends (user_low, user_high, requester_id, accepted) VALUES (@low, @high, @requester, @accepted) ON DUPLICATE KEY UPDATE requester_id = VALUES(requester_id), accepted = VALUES(accepted)";
        MatchHistoryService.AddParameter(command, "@low", link.UserLow);
        MatchHistoryService.AddParameter(command, "@high", link.UserHigh);
        MatchHistoryService.AddParameter(command, "@requester", link.RequesterId);
        MatchHistoryService.AddParameter(command, "@accepted", link.Accepted ? 1 : 0);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<bool> DeleteAsync(int low, int high, CancellationToken cancellationToken)
    {
        var settings = Settings();
        if (settings.Provider == "local")
        {
            var all = await ReadLocalAsync(cancellationToken);
            if (all.RemoveAll(x => x.UserLow == low && x.UserHigh == high) == 0) return false;
            await WriteLocalAsync(all, cancellationToken);
            return true;
        }

        await using var connection = await OpenAsync(settings, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM fy_friends WHERE user_low = @low AND user_high = @high";
        MatchHistoryService.AddParameter(command, "@low", low);
        MatchHistoryService.AddParameter(command, "@high", high);
        return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
    }

    private async Task<DbConnection> OpenAsync(UserDatabaseSettings settings, CancellationToken cancellationToken)
    {
        var connection = MatchHistoryService.CreateConnection(settings);
        try
        {
            await connection.OpenAsync(cancellationToken);
            var schemaKey = $"{settings.Provider}|{settings.Host}|{settings.Port}|{settings.Database}|{settings.Username}";
            if (_schemaKey == schemaKey) return connection;

            var statements = settings.Provider == "postgresql"
                ? new[]
                {
                    "CREATE TABLE IF NOT EXISTS fy_friends (user_low INTEGER NOT NULL, user_high INTEGER NOT NULL, requester_id INTEGER NOT NULL, accepted INTEGER NOT NULL, PRIMARY KEY (user_low, user_high))",
                    "CREATE INDEX IF NOT EXISTS ix_fy_friends_high ON fy_friends (user_high)"
                }
                : new[]
                {
                    "CREATE TABLE IF NOT EXISTS fy_friends (user_low INT NOT NULL, user_high INT NOT NULL, requester_id INT NOT NULL, accepted INT NOT NULL, PRIMARY KEY (user_low, user_high), INDEX ix_fy_friends_high (user_high))"
                };
            foreach (var sql in statements)
            {
                await using var command = connection.CreateCommand();
                command.CommandText = sql;
                await command.ExecuteNonQueryAsync(cancellationToken);
            }
            _schemaKey = schemaKey;
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private static async Task<List<FriendLink>> ReadLocalAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(LocalPath)) return [];
        // 文件损坏时让异常抛出，避免用空列表覆盖已有关系。
        return JsonSerializer.Deserialize(await File.ReadAllTextAsync(LocalPath, cancellationToken),
            FyJsonContext.Default.ListFriendLink) ?? [];
    }

    private static async Task WriteLocalAsync(List<FriendLink> links, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(LocalPath)!);
        var temp = LocalPath + ".tmp";
        await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(links, FyJsonContext.Default.ListFriendLink), cancellationToken);
        File.Move(temp, LocalPath, true);
    }
}
