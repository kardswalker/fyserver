namespace fyserver.Services;

/// <summary>尚未被处理的好友对战邀请（仅内存，超时自动失效）。</summary>
public sealed class ChallengeService
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);
    private readonly object _gate = new();
    private readonly Dictionary<int, (int Target, DateTime ExpiresAt)> _invites = new();

    /// <summary>登记邀请；任一方正在参与另一个邀请时返回 false。</summary>
    public bool TryInvite(int inviter, int target)
    {
        lock (_gate)
        {
            Prune();
            var busy = _invites.Any(x =>
                !(x.Key == inviter && x.Value.Target == target) &&
                (x.Key == inviter || x.Key == target || x.Value.Target == inviter || x.Value.Target == target));
            if (busy) return false;
            _invites[inviter] = (target, DateTime.UtcNow + Lifetime);
            return true;
        }
    }

    /// <summary>取走一条邀请（接受、拒绝或撤回）。不存在或已过期返回 false。</summary>
    public bool TryTake(int inviter, int target)
    {
        lock (_gate)
        {
            Prune();
            return _invites.TryGetValue(inviter, out var invite) && invite.Target == target && _invites.Remove(inviter);
        }
    }

    public void CancelFor(int userId)
    {
        lock (_gate)
        {
            foreach (var key in _invites.Where(x => x.Key == userId || x.Value.Target == userId).Select(x => x.Key).ToList())
                _invites.Remove(key);
        }
    }

    private void Prune()
    {
        var now = DateTime.UtcNow;
        foreach (var key in _invites.Where(x => x.Value.ExpiresAt <= now).Select(x => x.Key).ToList())
            _invites.Remove(key);
    }
}
