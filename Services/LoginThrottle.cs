namespace fyserver.Services;

/// <summary>
/// 后台登录限速（内存计数，重启清零）。同一来源 IP 15 分钟内最多 5 次失败；
/// 同一用户名跨 IP 最多 30 次，限制分布式猜密码。
/// </summary>
public sealed class LoginThrottle
{
    private const int PerAddress = 5;
    private const int PerUser = 30;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(15);
    private readonly object _gate = new();
    private readonly Dictionary<string, List<DateTime>> _attempts = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>登记一次尝试（先计数后验密码，并发请求无法绕过）；超限返回 false。</summary>
    public bool TryBegin(string? address, string? username, out TimeSpan retryAfter)
    {
        lock (_gate)
        {
            var now = DateTime.UtcNow;
            if (_attempts.Count > 10000) Prune(now);
            var byAddress = Recent("ip:" + address, now);
            var byUser = Recent("user:" + username?.Trim(), now);
            var blocked = byAddress.Count >= PerAddress ? byAddress : byUser.Count >= PerUser ? byUser : null;
            if (blocked != null)
            {
                retryAfter = blocked[0] + Window - now;
                return false;
            }
            byAddress.Add(now);
            byUser.Add(now);
            retryAfter = TimeSpan.Zero;
            return true;
        }
    }

    public void RecordSuccess(string? address, string? username)
    {
        lock (_gate)
        {
            _attempts.Remove("ip:" + address);
            _attempts.Remove("user:" + username?.Trim());
        }
    }

    private List<DateTime> Recent(string key, DateTime now)
    {
        if (!_attempts.TryGetValue(key, out var times)) _attempts[key] = times = [];
        times.RemoveAll(time => now - time >= Window);
        return times;
    }

    private void Prune(DateTime now)
    {
        foreach (var key in _attempts.Where(pair => pair.Value.All(time => now - time >= Window)).Select(pair => pair.Key).ToList())
            _attempts.Remove(key);
    }
}
