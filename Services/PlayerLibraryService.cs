using System.Text.Json;
using System.Text.Json.Nodes;
using fyserver.Models;
using fyserver.Serialization;

namespace fyserver.Services;

/// <summary>某个 cardset 在卡牌库中的统计与开关状态。</summary>
public sealed record CardSetStatus(string Name, int Cards, int Headquarters, bool Enabled);

/// <summary>
/// 卡牌库、物品与卡组编码表（替代原 PlayerLibrary 静态类）。启动时初始化一次。
/// 卡牌库按 cardset 过滤：关闭列表保存在 config/library.json，新出现的 cardset 默认启用。
/// </summary>
public class PlayerLibraryService
{
    /// <summary>library/cards.json 中查不到 cardset 的卡牌归入此类。</summary>
    public const string UnknownCardSet = "Unknown";
    private const string ConfigPath = "./config/library.json";
    private const string HeadquartersPrefix = "card_location_";

    private readonly object _gate = new();
    private readonly List<(LibraryItem Item, string CardSet)> _cards = new();
    private HashSet<string> _disabled = new(StringComparer.OrdinalIgnoreCase);
    private volatile LibraryResponse _library = new(new List<LibraryItem>(), new List<object>());

    /// <summary>下发给客户端的卡牌库（仅含已启用的 cardset）。整体替换，读取方无需加锁。</summary>
    public LibraryResponse Library => _library;

    public List<Item> Items { get; } = new();

    /// <summary>卡组编码表始终完整，不受 cardset 开关影响，已有卡组仍能正常解析。</summary>
    public Dictionary<string, CardLookup> DeckCodeTable { get; } = new();

    public void InitLibrary(string deckCodePath, string emojiPath, string cardbackPath, string cardsPath)
    {
        List<DeckCodeCard> cs = JsonSerializer.Deserialize(File.ReadAllText(deckCodePath), ConfigJsonContext.Default.ListDeckCodeCard) ?? new();
        List<string> emojis = JsonSerializer.Deserialize(File.ReadAllText(emojiPath), ConfigJsonContext.Default.ListString) ?? new();
        List<string> cbs = JsonSerializer.Deserialize(File.ReadAllText(cardbackPath), ConfigJsonContext.Default.ListString) ?? new();
        var cardSets = LoadCardSets(cardsPath);

        foreach (var c in cs)
            _cards.Add((new LibraryItem(c.card, 40, 0, c.ID, 0), cardSets.GetValueOrDefault(c.card, UnknownCardSet)));

        // 多张卡共用同一编码时，优先取 cards.json 中实际存在的卡（OrderBy 保持其余条目的原顺序）。
        foreach (var c in cs.OrderBy(c => cardSets.ContainsKey(c.card) ? 0 : 1))
            DeckCodeTable.TryAdd(c.deck_code_id, new CardLookup(c.card, c.deck_code_id, c.ID));

        foreach (var e in emojis)
            Items.Add(new Item("{}", e, 0));

        foreach (var c in cbs)
            Items.Add(new Item("{}", c, 0));

        lock (_gate)
        {
            _disabled = LoadDisabled();
            Rebuild();
        }
    }

    public List<CardSetStatus> CardSets()
    {
        lock (_gate)
        {
            return _cards.GroupBy(x => x.CardSet, StringComparer.OrdinalIgnoreCase)
                .Select(g => new CardSetStatus(g.Key, g.Count(),
                    g.Count(x => x.Item.CardType.StartsWith(HeadquartersPrefix, StringComparison.OrdinalIgnoreCase)),
                    !_disabled.Contains(g.Key)))
                .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    /// <summary>保存关闭的 cardset 并立即生效；包含未知名称时拒绝整个请求。</summary>
    public (bool Ok, string Message) SetDisabledCardSets(IEnumerable<string> disabled)
    {
        lock (_gate)
        {
            var known = _cards.Select(x => x.CardSet).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var next = disabled.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var invalid = next.Where(name => !known.Contains(name)).ToList();
            if (invalid.Count > 0) return (false, "未知的 cardset：" + string.Join(", ", invalid));

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath)!);
                var root = new JsonObject
                {
                    ["disabledCardSets"] = new JsonArray(next.Order(StringComparer.OrdinalIgnoreCase)
                        .Select(name => (JsonNode?)JsonValue.Create(name)).ToArray())
                };
                var temp = ConfigPath + ".tmp";
                File.WriteAllText(temp, root.ToJsonString(new() { WriteIndented = true }));
                File.Move(temp, ConfigPath, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return (false, "保存卡牌库配置失败：" + ex.Message);
            }

            _disabled = next;
            Rebuild();
            return (true, $"已保存，当前卡牌库包含 {_library.Cards.Count} 张卡牌；客户端重新登录后生效");
        }
    }

    private void Rebuild() => _library = new LibraryResponse(
        _cards.Where(x => !_disabled.Contains(x.CardSet)).Select(x => x.Item).ToList(),
        new List<object>());

    /// <summary>读取卡牌名到 cardset 的映射（KardsCardExtractor 生成的 cards.json）。</summary>
    private static Dictionary<string, string> LoadCardSets(string path)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(path))
        {
            Console.WriteLine($"未找到 {path}，全部卡牌的 cardset 视为 {UnknownCardSet}");
            return result;
        }
        if (JsonNode.Parse(File.ReadAllText(path)) is not JsonArray cards) return result;
        foreach (var node in cards.OfType<JsonObject>())
        {
            var name = node["card_name"]?.GetValue<string>();
            var cardSet = node["cardset"]?.GetValue<string>();
            if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(cardSet)) result[name] = cardSet;
        }
        return result;
    }

    private static HashSet<string> LoadDisabled()
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(ConfigPath)) return result;
        try
        {
            if (JsonNode.Parse(File.ReadAllText(ConfigPath))?["disabledCardSets"] is JsonArray names)
                foreach (var name in names)
                    if (name?.GetValue<string>() is { Length: > 0 } text) result.Add(text);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or IOException)
        {
            Console.WriteLine($"读取 {ConfigPath} 失败，全部 cardset 保持启用：{ex.Message}");
            result.Clear();
        }
        return result;
    }
}
