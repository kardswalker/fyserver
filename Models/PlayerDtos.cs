using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace fyserver.Models;

public record ProviderDetail(
    string PaymentProvider
);

// Session DTOs as records
public record Session(
    string Provider,
    ProviderDetail ProviderDetails,
    string ClientType,
    string Build,
    string PlatformType,
    string AppGuid,
    string Version,
    string PlatformInfo,
    string PlatformVersion,
    string AccountLinking,
    string Language,
    bool AutomaticAccountCreation,
    string Username,
    string Password
);

public record MiniSitNGo(
    string EndDate,
    [property: JsonPropertyName("hasWon")] bool HasWon,
    int Id,
    string Name,
    string RulesJsonStr,
    string StartDate
);

public record Entitlement(
    string EntitlementType,
    string Name
);

// Config records
public record CurrentUser(
    int ClientId,
    int Exp,
    string ExternalId,
    int Iat,
    int IdentityId,
    string Iss,
    string Jti,
    string Language,
    string Payment,
    string PlayerId,
    string Provider,
    List<string> Roles,
    string Tier,
    int UserId,
    string UserName
);

public record Endpoints(
    string Draft,
    string Email,
    string Lobbyplayers,
    string Matches,
    string Matches2,
    string MyDraft,
    string MyItems,
    string MyPlayer,
    string Players,
    string Purchase,
    string Root,
    string Session,
    string Store,
    string Tourneys,
    string Transactions,
    string ViewOffers
);

public record Config(
    CurrentUser? CurrentUser,
    Endpoints Endpoints
);

// Library/Cards records
public record Card(
    string CardType,
    int Count,
    int GoldCardCount,
    int Id,
    int RecentlyCraftedCount
);

public record Library(
    List<Card> Cards,
    List<object> NewCards
);

public record ItemsResponse(
    string Date,
    List<EquippedItem> EquippedItems,
    List<Item> Items
);

// WebSocket messages as records
/// <summary>WebSocket 消息。MatchId 用 JsonElement 宽容接收（客户端可能发数字/字符串/缺失）。</summary>
/// <summary>好友对战邀请在 WebSocket context 字段中的内容（序列化为 snake_case）。</summary>
public record ChallengeNotification(
    int Id,
    int FromPlayerId,
    string Notification,
    [property: System.Text.Json.Serialization.JsonPropertyName("int_1")] int Int1,
    [property: System.Text.Json.Serialization.JsonPropertyName("int_2")] int Int2,
    [property: System.Text.Json.Serialization.JsonPropertyName("str_1")] string Str1,
    [property: System.Text.Json.Serialization.JsonPropertyName("str_2")] string Str2
);

public record WebSocketMessage(
    string Timestamp,
    string? Context = "",
    string Message = "",
    string Channel = "",
    string? Sender = "",
    string? Receiver = "",
    JsonElement? MatchId = null
);

public record ClientInfo(
    User User,
    WebSocket Client
);
