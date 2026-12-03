using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RuneterraVault.Core.LoL;

public sealed record ClientChampionLocalization(
    int ChampionId,
    string Alias,
    string Name,
    string Title,
    string ShortBio,
    Dictionary<int, string> SkinNames);

public sealed record ClientEncyclopediaRecord(
    string Category,
    string Id,
    string Name,
    string SubTitle,
    string Description,
    string? IconAssetPath,
    string RawJson);

/// <summary>
/// Reads structured game metadata, localizations (zh_CN), and icons/splashes from
/// LeagueClient\Plugins\rcp-be-lol-game-data WAD packages.
/// </summary>
public sealed partial class LeagueClientDataService : IDisposable
{
    private readonly List<ReadOnlyWadArchive> _gameDataWads = new();
    private bool _disposed;

    public LeagueClientDataService(string clientPluginsDir)
    {
        var gameDataPluginDir = Path.Combine(clientPluginsDir, "rcp-be-lol-game-data");
        if (!Directory.Exists(gameDataPluginDir)) return;

        // Put zh_CN-assets.wad first so localized JSONs take priority
        var wadFiles = Directory.EnumerateFiles(gameDataPluginDir, "*.wad", SearchOption.TopDirectoryOnly)
            .OrderByDescending(f => Path.GetFileName(f).Contains("zh_CN", StringComparison.OrdinalIgnoreCase))
            .ThenBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var f in wadFiles)
        {
            try
            {
                _gameDataWads.Add(ReadOnlyWadArchive.Open(f));
            }
            catch
            {
                // Ignore corrupted/partial WADs cleanly
            }
        }
    }

    public bool HasData => _gameDataWads.Count > 0;

    public static IReadOnlyDictionary<string, ClientChampionLocalization> TryLoadChampionLocalization(string clientPluginsDir)
    {
        try
        {
            using var svc = new LeagueClientDataService(clientPluginsDir);
            return svc.HasData
                ? svc.LoadChampionLocalizations()
                : new Dictionary<string, ClientChampionLocalization>(StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return new Dictionary<string, ClientChampionLocalization>(StringComparer.OrdinalIgnoreCase);
        }
    }

    public Dictionary<string, ClientChampionLocalization> LoadChampionLocalizations()
    {
        var map = new Dictionary<string, ClientChampionLocalization>(StringComparer.OrdinalIgnoreCase);
        if (!TryReadJson("plugins/rcp-be-lol-game-data/global/zh_cn/v1/champion-summary.json", out var doc) &&
            !TryReadJson("plugins/rcp-be-lol-game-data/global/default/v1/champion-summary.json", out doc))
            return map;

        using (doc)
        {
            if (doc!.RootElement.ValueKind != JsonValueKind.Array) return map;
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                int id = el.TryGetProperty("id", out var idEl) && idEl.TryGetInt32(out var iv) ? iv : -1;
                if (id <= 0) continue;
                var alias = el.TryGetProperty("alias", out var alEl) ? alEl.GetString() ?? "" : "";
                var name = el.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? "" : "";
                var desc = el.TryGetProperty("description", out var dEl) ? dEl.GetString() ?? "" : "";
                if (string.IsNullOrWhiteSpace(alias)) continue;
                map[alias] = new ClientChampionLocalization(id, alias, name, desc, "", new Dictionary<int, string>());
            }
        }
        return map;
    }

    public ClientChampionLocalization? LoadChampionDetail(int championId)
    {
        if (championId <= 0) return null;
        if (!TryReadJson($"plugins/rcp-be-lol-game-data/global/zh_cn/v1/champions/{championId}.json", out var doc))
            return null;

        using (doc)
        {
            var root = doc!.RootElement;
            var alias = GetStr(root, "alias");
            var name = GetStr(root, "name");
            var title = GetStr(root, "title");
            var bio = GetStr(root, "shortBio");
            var skins = new Dictionary<int, string>();

            if (root.TryGetProperty("skins", out var skinsEl) && skinsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var sk in skinsEl.EnumerateArray())
                {
                    if (sk.TryGetProperty("id", out var skIdEl) && skIdEl.TryGetInt32(out var fullId))
                    {
                        int skinIdx = fullId % 1000;
                        var skName = GetStr(sk, "name");
                        if (!string.IsNullOrWhiteSpace(skName))
                            skins[skinIdx] = skName;
                    }
                }
            }
            return new ClientChampionLocalization(championId, alias, name, title, bio, skins);
        }
    }

    public static readonly IReadOnlyList<(string Key, string Label, string JsonPath)> EncyclopediaCategories =
        new List<(string, string, string)>
        {
            ("champions", "英雄档案", "v1/champion-summary.json"),
            ("items", "装备道具", "v1/items.json"),
            ("perks", "符文系统", "v1/perks.json"),
            ("spells", "召唤师技能", "v1/summoner-spells.json"),
            ("companions", "小小英雄", "v1/companions.json"),
            ("wards", "守卫眼皮", "v1/ward-skins.json"),
            ("icons", "召唤师头像", "v1/summoner-icons.json"),
            ("maps", "地图与模式", "v1/maps.json"),
            ("tft-champions", "云顶弈子", "v1/tftchampions.json"),
            ("tft-items", "云顶装备", "v1/tftitems.json")
        };

    public IReadOnlyList<ClientEncyclopediaRecord> LoadCategory(string categoryKey, int limit = 2500)
    {
        var spec = EncyclopediaCategories.FirstOrDefault(c => c.Key.Equals(categoryKey, StringComparison.OrdinalIgnoreCase));
        if (string.IsNullOrEmpty(spec.JsonPath)) return Array.Empty<ClientEncyclopediaRecord>();

        var zhPath = "plugins/rcp-be-lol-game-data/global/zh_cn/" + spec.JsonPath;
        var defPath = "plugins/rcp-be-lol-game-data/global/default/" + spec.JsonPath;
        if (!TryReadJson(zhPath, out var doc) && !TryReadJson(defPath, out doc))
            return Array.Empty<ClientEncyclopediaRecord>();

        var list = new List<ClientEncyclopediaRecord>();
        using (doc)
        {
            var root = doc!.RootElement;
            IEnumerable<JsonElement> items = root.ValueKind == JsonValueKind.Array
                ? root.EnumerateArray()
                : TryExtractArray(root);

            foreach (var el in items)
            {
                if (list.Count >= limit) break;
                string id = GetIdString(el);
                if (id == "-1" || id == "0" && categoryKey == "champions") continue;

                string name = FirstNonEmpty(GetStr(el, "name"), GetStr(el, "title"), GetStr(el, "displayName"), $"#{id}");
                string subtitle = categoryKey switch
                {
                    "champions" => $"{GetStr(el, "description")} · {GetStr(el, "alias")}",
                    "items" => el.TryGetProperty("priceTotal", out var pr) ? $"总价 {pr} 金币 · {JoinArray(el, "categories")}" : JoinArray(el, "categories"),
                    "spells" => el.TryGetProperty("cooldown", out var cd) ? $"冷却 {cd}s" : "",
                    "companions" => $"{GetStr(el, "speciesName")} · {GetStr(el, "rarity")}",
                    "maps" => GetStr(el, "mapStringId"),
                    _ => GetStr(el, "title", GetStr(el, "rarity"))
                };
                string rawDesc = FirstNonEmpty(
                    GetStr(el, "shortDesc"),
                    GetStr(el, "longDesc"),
                    GetStr(el, "description"),
                    GetStr(el, "tooltip"));
                string cleanDesc = StripHtmlTags(rawDesc);

                string? iconPath = FirstNonEmptyNullable(
                    GetStr(el, "squarePortraitPath"),
                    GetStr(el, "iconPath"),
                    GetStr(el, "imagePath"),
                    GetStr(el, "loadoutsIcon"),
                    GetStr(el, "wardImagePath"),
                    GetStr(el, "squareIconPath"));

                if (categoryKey == "maps" && id == "11") iconPath ??= "/lol-game-data/assets/content/src/LeagueClient/MapAssets/sr_icon.png";

                list.Add(new ClientEncyclopediaRecord(
                    spec.Label,
                    id,
                    name,
                    subtitle.Trim(' ', '·'),
                    cleanDesc,
                    iconPath,
                    JsonSerializer.Serialize(el, new JsonSerializerOptions { WriteIndented = true })));
            }
        }
        return list;
    }

    public byte[]? TryReadGameDataAsset(string? rawAssetPath, out string? resolvedWadPath)
    {
        resolvedWadPath = null;
        if (string.IsNullOrWhiteSpace(rawAssetPath)) return null;

        var rel = rawAssetPath.Replace('\\', '/').Trim();
        const string prefix = "/lol-game-data/assets/";
        if (rel.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            rel = rel[prefix.Length..];
        rel = rel.TrimStart('/').ToLowerInvariant();

        var candidates = new[]
        {
            $"plugins/rcp-be-lol-game-data/global/zh_cn/{rel}",
            $"plugins/rcp-be-lol-game-data/global/default/{rel}",
            $"plugins/rcp-be-lol-game-data/tencent/zh_cn/{rel}",
            $"plugins/rcp-be-lol-game-data/tencent/default/{rel}"
        };

        foreach (var path in candidates)
        {
            ulong hash = PathHashing.HashWadPath(path);
            foreach (var wad in _gameDataWads)
            {
                if (wad.TryGetBytes(hash, out var data))
                {
                    resolvedWadPath = path;
                    return data;
                }
            }
        }
        return null;
    }

    public bool TryReadJson(string wadPath, out JsonDocument? doc)
    {
        ulong hash = PathHashing.HashWadPath(wadPath);
        foreach (var wad in _gameDataWads)
        {
            if (wad.TryGetBytes(hash, out var bytes))
            {
                try
                {
                    doc = JsonDocument.Parse(bytes);
                    return true;
                }
                catch
                {
                    // Skip invalid JSON
                }
            }
        }
        doc = null;
        return false;
    }

    private static IEnumerable<JsonElement> TryExtractArray(JsonElement obj)
    {
        if (obj.ValueKind != JsonValueKind.Object) return Array.Empty<JsonElement>();
        foreach (var prop in obj.EnumerateObject())
        {
            if (prop.Value.ValueKind == JsonValueKind.Array && prop.Value.GetArrayLength() > 0)
                return prop.Value.EnumerateArray();
        }
        return Array.Empty<JsonElement>();
    }

    private static string GetIdString(JsonElement el)
    {
        foreach (var key in new[] { "id", "itemId", "contentId", "mapStringId", "character_record" })
        {
            if (el.TryGetProperty(key, out var p))
            {
                return p.ValueKind == JsonValueKind.Number ? p.GetRawText() : (p.GetString() ?? "");
            }
        }
        return "";
    }

    private static string GetStr(JsonElement el, string prop, string fallback = "") =>
        el.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.String ? (p.GetString() ?? fallback) : fallback;

    private static string FirstNonEmpty(params string[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "";

    private static string? FirstNonEmptyNullable(params string[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

    private static string JoinArray(JsonElement el, string prop)
    {
        if (!el.TryGetProperty(prop, out var p) || p.ValueKind != JsonValueKind.Array) return "";
        return string.Join(", ", p.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()));
    }

    private static string StripHtmlTags(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return "";
        var replaced = raw.Replace("<br>", "\n", StringComparison.OrdinalIgnoreCase)
                          .Replace("<br/>", "\n", StringComparison.OrdinalIgnoreCase)
                          .Replace("<hr>", "\n---\n", StringComparison.OrdinalIgnoreCase);
        return HtmlTagRegex().Replace(replaced, "").Trim();
    }

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex HtmlTagRegex();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var w in _gameDataWads)
            w.Dispose();
        _gameDataWads.Clear();
    }
}
