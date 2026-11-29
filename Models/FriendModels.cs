namespace fyserver.Models;

/// <summary>一对玩家之间的好友关系；UserLow &lt; UserHigh，同一对玩家只有一条记录。</summary>
public sealed record FriendLink(int UserLow, int UserHigh, int RequesterId, bool Accepted)
{
    public int Other(int userId) => UserLow == userId ? UserHigh : UserLow;

    /// <summary>客户端好友列表中的 status，相对于查看者。</summary>
    public string StatusFor(int userId) =>
        Accepted ? "accepted" : RequesterId == userId ? "request_sent" : "request_received";
}

public sealed record FriendEntry(
    int PlayerId,
    string PlayerName,
    int PlayerTag,
    string Status,
    bool IsOnline,
    string? BusyStatus
);

public sealed record PreviousOpponent(
    int PlayerId,
    string Name,
    int Tag,
    string Deck
);

public sealed record FriendsResponse(
    List<FriendEntry> Friends,
    List<PreviousOpponent> PreviousOpponents
);

public sealed record FriendIdResponse(int FriendId);

public sealed record FriendStatusResponse(
    int FriendId,
    string Status,
    bool IsOnline,
    string? BusyStatus
);
