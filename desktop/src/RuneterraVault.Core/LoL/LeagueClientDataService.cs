using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RuneterraVault.Core.LoL;

public sealed record ClientSkinChromaMeta(
    int ChromaId,
    int SkinIndex,
    string Name,
    string ChromaPath,
    IReadOnlyList<string> Colors,
    string Description,
    bool IsMythicChroma,
    string RaritySummary);

public sealed record ClientSkinMeta(
    int SkinId,
    int SkinIndex,
    string Name,
    string LoadScreenPath,
    string TilePath,
    string SplashPath,
    string Rarity,
    string RarityLabel,
    bool IsMythicOrSpecial,
    bool IsLegacy,
    string? RarityGemPath,
    string Description,
    string FeaturesText,
    IReadOnlyList<ClientSkinChromaMeta> Chromas,
    IReadOnlyList<ClientSkinMeta> QuestTiers);

public sealed record ClientSpellInfo(
    string SlotKey,
    string Name,
    string AbilityIconPath,
    string Description,
    string CooldownText,
    string CostText);

public sealed record RichChampionProfile(
    int ChampionId,
    string Alias,
    string Name,
    string Title,
    string ShortBio,
    string SquarePortraitPath,
    IReadOnlyList<string> Roles,
    int StyleScore,
    int DifficultyScore,
    string DamageType,
    string AttackType,
    int DamageScore,
    int DurabilityScore,
    int CrowdControlScore,
    int MobilityScore,
    int UtilityScore,
    ClientSpellInfo? Passive,
    IReadOnlyList<ClientSpellInfo> Spells,
    IReadOnlyList<ClientSkinMeta> Skins);

public sealed record CompanionJsonMeta(
    int ItemId,
    int SpeciesId,
    string Name,
    string SpeciesName,
    int Level,
    string Rarity,
    string TFTRarity,
    string Description,
    string LoadoutsIcon,
    bool TftOnly);

public sealed record BgmTrackRecord(
    string Id,
    string Title,
    string UsageScenario,
    string CategoryTag,
    string SourceWadPath,
    string InternalPath,
    ulong EntryHash,
    string Extension,
    long SizeBytes,
    uint StreamId = 0,
    string? WpkOrBnkPath = null)
{
    public string SizeLabel => WadSummaryItem.FormatBytes(SizeBytes);
}

public sealed record ClientChampionLocalization(
    int ChampionId,
    string Alias,
    string Name,
    string Title,
    string ShortBio,
    Dictionary<int, string> SkinNames,
    string? SquarePortraitPath = null,
    IReadOnlyList<ClientSkinMeta>? RichSkins = null);

public sealed record ClientEncyclopediaRecord(
    string Category,
    string Id,
    string Name,
    string SubTitle,
    string Description,
    string? IconAssetPath,
    string RawJson,
    int? NumericId = null,
    string? CategoryKey = null);

/// <summary>
/// Reads structured game metadata, localizations (zh_CN), and icons/splashes/BGM from
/// LeagueClient\Plugins\rcp-be-lol-game-data and sibling client plugin WAD packages.
/// </summary>
public sealed partial class LeagueClientDataService : IDisposable
{
    private readonly List<ReadOnlyWadArchive> _gameDataWads = new();
    private readonly string _clientPluginsDir;
    private bool _disposed;

    public LeagueClientDataService(string clientPluginsDir)
    {
        _clientPluginsDir = clientPluginsDir;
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
    public string ClientPluginsDirectory => _clientPluginsDir;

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
                var alias = GetStr(el, "alias");
                if (string.IsNullOrWhiteSpace(alias) || alias.StartsWith("TFT", StringComparison.OrdinalIgnoreCase)) continue;
                var name = GetStr(el, "name");
                var desc = GetStr(el, "description");
                var portrait = FirstNonEmptyNullable(GetStr(el, "squarePortraitPath"), $"/lol-game-data/assets/v1/champion-icons/{id}.png");
                map[alias] = new ClientChampionLocalization(id, alias, name, desc, "", new Dictionary<int, string>(), portrait);
            }
        }
        return map;
    }

    public ClientChampionLocalization? LoadChampionDetail(int championId)
    {
        var rich = LoadRichChampionProfile(championId);
        if (rich is null) return null;

        var skinNames = new Dictionary<int, string>();
        foreach (var sk in rich.Skins)
        {
            if (!string.IsNullOrWhiteSpace(sk.Name))
                skinNames[sk.SkinIndex] = sk.Name;
            foreach (var ch in sk.Chromas)
            {
                if (!string.IsNullOrWhiteSpace(ch.Name))
                    skinNames[ch.SkinIndex] = ch.Name;
            }
            foreach (var tier in sk.QuestTiers)
            {
                if (!string.IsNullOrWhiteSpace(tier.Name))
                    skinNames.TryAdd(tier.SkinIndex, tier.Name);
            }
        }
        return new ClientChampionLocalization(
            rich.ChampionId,
            rich.Alias,
            rich.Name,
            rich.Title,
            rich.ShortBio,
            skinNames,
            rich.SquarePortraitPath,
            rich.Skins);
    }

    public RichChampionProfile? LoadRichChampionProfile(int championId)
    {
        if (championId <= 0) return null;
        if (!TryReadJson($"plugins/rcp-be-lol-game-data/global/zh_cn/v1/champions/{championId}.json", out var doc) &&
            !TryReadJson($"plugins/rcp-be-lol-game-data/global/default/v1/champions/{championId}.json", out doc))
            return null;

        using (doc)
        {
            var root = doc!.RootElement;
            var alias = GetStr(root, "alias");
            var name = GetStr(root, "name");
            var title = GetStr(root, "title");
            var bio = StripHtmlTags(GetStr(root, "shortBio"));
            var portrait = FirstNonEmpty(GetStr(root, "squarePortraitPath"), $"/lol-game-data/assets/v1/champion-icons/{championId}.png");

            var roles = new List<string>();
            if (root.TryGetProperty("roles", out var rolesEl) && rolesEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var r in rolesEl.EnumerateArray())
                    if (r.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(r.GetString()))
                        roles.Add(TranslateRole(r.GetString()!));
            }

            int style = 0, difficulty = 0;
            string dmgType = "", atkType = "";
            if (root.TryGetProperty("tacticalInfo", out var tac) && tac.ValueKind == JsonValueKind.Object)
            {
                style = GetInt(tac, "style");
                difficulty = GetInt(tac, "difficulty");
                dmgType = TranslateDamageType(GetStr(tac, "damageType"));
                atkType = GetStr(tac, "attackType").Equals("ranged", StringComparison.OrdinalIgnoreCase) ? "远程" : "近战";
            }

            int dmgScore = 0, durScore = 0, ccScore = 0, mobScore = 0, utilScore = 0;
            if (root.TryGetProperty("playstyleInfo", out var ps) && ps.ValueKind == JsonValueKind.Object)
            {
                dmgScore = GetInt(ps, "damage");
                durScore = GetInt(ps, "durability");
                ccScore = GetInt(ps, "crowdControl");
                mobScore = GetInt(ps, "mobility");
                utilScore = GetInt(ps, "utility");
            }

            ClientSpellInfo? passive = null;
            if (root.TryGetProperty("passive", out var pas) && pas.ValueKind == JsonValueKind.Object)
            {
                passive = new ClientSpellInfo(
                    "被动",
                    GetStr(pas, "name"),
                    GetStr(pas, "abilityIconPath"),
                    StripHtmlTags(GetStr(pas, "description")),
                    "",
                    "");
            }

            var spells = new List<ClientSpellInfo>();
            if (root.TryGetProperty("spells", out var spArr) && spArr.ValueKind == JsonValueKind.Array)
            {
                string[] slotLabels = { "Q", "W", "E", "R" };
                int idx = 0;
                foreach (var sp in spArr.EnumerateArray())
                {
                    var key = idx < slotLabels.Length ? slotLabels[idx] : $"#{idx + 1}";
                    spells.Add(new ClientSpellInfo(
                        key,
                        GetStr(sp, "name"),
                        GetStr(sp, "abilityIconPath"),
                        StripHtmlTags(GetStr(sp, "description")),
                        FormatCoeffArray(sp, "cooldownCoefficients", "s"),
                        FormatCoeffArray(sp, "costCoefficients", "")));
                    idx++;
                }
            }

            var skins = new List<ClientSkinMeta>();
            if (root.TryGetProperty("skins", out var skinsEl) && skinsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var sk in skinsEl.EnumerateArray())
                    skins.Add(ParseSkinMeta(sk));
            }

            return new RichChampionProfile(
                championId, alias, name, title, bio, portrait, roles,
                style, difficulty, dmgType, atkType,
                dmgScore, durScore, ccScore, mobScore, utilScore,
                passive, spells, skins);
        }
    }

    private static ClientSkinMeta ParseSkinMeta(JsonElement sk)
    {
        int fullId = GetInt(sk, "id");
        int skinIdx = fullId % 1000;
        var skName = GetStr(sk, "name");
        var loadScreen = FirstNonEmpty(GetStr(sk, "loadScreenPath"), GetStr(sk, "loadScreenVintagePath"), GetStr(sk, "tilePath"), GetStr(sk, "splashPath"));
        var tile = FirstNonEmpty(GetStr(sk, "tilePath"), loadScreen);
        var splash = FirstNonEmpty(GetStr(sk, "splashPath"), GetStr(sk, "uncenteredSplashPath"), loadScreen);
        var rarity = GetStr(sk, "rarity");
        var skinType = GetStr(sk, "skinType");
        int regRarity = GetInt(sk, "regionRarityId");
        bool isLegacy = sk.TryGetProperty("isLegacy", out var leg) && leg.ValueKind == JsonValueKind.True;
        var gemPath = GetStr(sk, "rarityGemPath");
        var desc = StripHtmlTags(FirstNonEmpty(GetStr(sk, "description"), GetStr(sk, "shortName")));
        var features = StripHtmlTags(GetStr(sk, "featuresText"));

        var (rarityLabel, isMythicOrSpecial) = ClassifySkinRarity(rarity, skinType, skName, regRarity);

        var chromas = new List<ClientSkinChromaMeta>();
        if (sk.TryGetProperty("chromas", out var chArr) && chArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var ch in chArr.EnumerateArray())
            {
                int cid = GetInt(ch, "id");
                var cname = GetStr(ch, "name");
                var cpath = FirstNonEmpty(GetStr(ch, "chromaPath"), GetStr(ch, "tilePath"));
                var cdesc = StripHtmlTags(GetStr(ch, "description"));
                var colors = new List<string>();
                if (ch.TryGetProperty("colors", out var colArr) && colArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var col in colArr.EnumerateArray())
                        if (col.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(col.GetString()))
                            colors.Add(col.GetString()!);
                }

                int maxRarity = 0;
                var rarParts = new List<string>();
                if (ch.TryGetProperty("rarities", out var rArr) && rArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var rr in rArr.EnumerateArray())
                    {
                        var reg = GetStr(rr, "region");
                        int rv = GetInt(rr, "rarity");
                        if (rv > maxRarity) maxRarity = rv;
                        if (!string.IsNullOrEmpty(reg) || rv > 0) rarParts.Add($"{reg}:{rv}");
                    }
                }
                bool isMythicChroma = maxRarity >= 4 ||
                    (maxRarity >= 3) ||
                    cname.Contains("至强", StringComparison.OrdinalIgnoreCase) ||
                    cname.Contains("典范", StringComparison.OrdinalIgnoreCase) ||
                    cname.Contains("金色神话", StringComparison.OrdinalIgnoreCase) ||
                    cname.Contains("臻彩", StringComparison.OrdinalIgnoreCase);

                chromas.Add(new ClientSkinChromaMeta(
                    cid,
                    cid % 1000,
                    cname,
                    cpath,
                    colors,
                    cdesc,
                    isMythicChroma,
                    string.Join(" / ", rarParts)));
            }
        }

        var questTiers = new List<ClientSkinMeta>();
        if (sk.TryGetProperty("questSkinInfo", out var qs) && qs.ValueKind == JsonValueKind.Object &&
            qs.TryGetProperty("tiers", out var tiersEl) && tiersEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var tier in tiersEl.EnumerateArray())
                questTiers.Add(ParseSkinMeta(tier));
        }

        return new ClientSkinMeta(
            fullId,
            skinIdx,
            skName,
            loadScreen,
            tile,
            splash,
            rarity,
            rarityLabel,
            isMythicOrSpecial,
            isLegacy,
            string.IsNullOrWhiteSpace(gemPath) ? null : gemPath,
            desc,
            features,
            chromas,
            questTiers);
    }

    private static (string Label, bool IsSpecial) ClassifySkinRarity(string rarity, string skinType, string name, int regRarity)
    {
        if (name.Contains("至臻", StringComparison.OrdinalIgnoreCase))
            return ("至臻", true);
        if (name.Contains("臻彩", StringComparison.OrdinalIgnoreCase))
            return ("臻彩", true);
        return rarity switch
        {
            "kTranscendent" => ("殿堂传奇", true),
            "kExalted" => ("圣堂级", true),
            "kUltimate" => ("终极皮肤", true),
            "kMythic" => ("神话 / 臻彩", true),
            "kLegendary" => ("传说 T2", false),
            "kEpic" => ("史诗 T3", false),
            _ when skinType.Equals("Ultimate", StringComparison.OrdinalIgnoreCase) => ("终极皮肤", true),
            _ when regRarity == 8 => ("神话", true),
            _ when regRarity == 5 => ("传说", false),
            _ => ("标准皮肤", false)
        };
    }

    public static readonly IReadOnlyList<(string Key, string Label, string JsonPath)> EncyclopediaCategories =
        new List<(string, string, string)>
        {
            ("champions", "英雄", "v1/champion-summary.json"),
            ("items", "装备道具", "v1/items.json"),
            ("perks", "符文系统", "v1/perks.json"),
            ("spells", "召唤师技能", "v1/summoner-spells.json"),
            ("companions", "小小英雄", "v1/companions.json"),
            ("wards", "守卫皮肤", "v1/ward-skins.json"),
            ("icons", "召唤师头像", "v1/summoner-icons.json"),
            ("maps", "地图与模式", "v1/maps.json"),
            ("tft-champions", "云顶弈子", "v1/tftchampions.json"),
            ("tft-items", "云顶装备", "v1/tftitems.json"),
            ("bgm", "背景音乐", "")
        };

    public IReadOnlyList<ClientEncyclopediaRecord> LoadCategory(string categoryKey, int limit = 8000)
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

                // Unwrap nested character_record in v1/tftchampions.json!
                JsonElement rec = el;
                string outerName = GetStr(el, "name");
                if (categoryKey == "tft-champions" &&
                    el.TryGetProperty("character_record", out var cr) &&
                    cr.ValueKind == JsonValueKind.Object)
                {
                    rec = cr;
                }

                string id = GetIdString(rec);
                if (string.IsNullOrWhiteSpace(id)) id = GetIdString(el);
                if (string.IsNullOrWhiteSpace(id)) id = outerName;
                if (categoryKey == "champions")
                {
                    var alias = GetStr(rec, "alias");
                    if (id == "-1" || id == "0" || alias.StartsWith("TFT", StringComparison.OrdinalIgnoreCase))
                        continue;
                }

                int? numId = int.TryParse(id, out var iv) ? iv : null;

                string name = FirstNonEmpty(
                    GetStr(rec, "display_name"),
                    GetStr(rec, "name"),
                    GetStr(rec, "title"),
                    GetStr(rec, "displayName"),
                    outerName,
                    $"#{id}");

                string subtitle = categoryKey switch
                {
                    "champions" => $"{GetStr(rec, "description")} · {GetStr(rec, "alias")}",
                    "items" => rec.TryGetProperty("priceTotal", out var pr) ? $"总价 {pr} 金币 · {JoinArray(rec, "categories")}" : JoinArray(rec, "categories"),
                    "spells" => rec.TryGetProperty("cooldown", out var cd) ? $"冷却 {cd}s" : "",
                    "companions" => $"{GetStr(rec, "speciesName")} · {GetInt(rec, "level", 1)}星 · {GetStr(rec, "rarity")}",
                    "maps" => GetStr(rec, "mapStringId"),
                    "tft-champions" => FormatTftChampionSubtitle(rec),
                    _ => FirstNonEmpty(GetStr(rec, "title"), GetStr(rec, "rarity"))
                };

                string rawDesc = categoryKey == "tft-champions"
                    ? FormatTftChampionDescription(rec)
                    : FirstNonEmpty(
                        GetStr(rec, "shortDesc"),
                        GetStr(rec, "longDesc"),
                        GetStr(rec, "description"),
                        GetStr(rec, "tooltip"),
                        GetStr(rec, "tooltip_text"));
                string cleanDesc = StripHtmlTags(rawDesc);

                string? iconPath = FirstNonEmptyNullable(
                    GetStr(rec, "squarePortraitPath"),
                    GetStr(rec, "squareIconPath"),
                    GetStr(rec, "squareSplashIconPath"),
                    GetStr(rec, "iconPath"),
                    GetStr(rec, "icon_path"),
                    GetStr(rec, "imagePath"),
                    GetStr(rec, "loadoutsIcon"),
                    GetStr(rec, "wardImagePath"));

                if (categoryKey == "champions" && numId is > 0 && string.IsNullOrWhiteSpace(iconPath))
                    iconPath = $"/lol-game-data/assets/v1/champion-icons/{numId}.png";
                if (categoryKey == "maps")
                    iconPath ??= ResolveMapFallbackIcon(id);

                list.Add(new ClientEncyclopediaRecord(
                    spec.Label,
                    id,
                    name,
                    subtitle.Trim(' ', '·'),
                    cleanDesc,
                    iconPath,
                    JsonSerializer.Serialize(el, new JsonSerializerOptions { WriteIndented = true }),
                    numId,
                    categoryKey));
            }
        }
        return list;
    }

    public Dictionary<int, CompanionJsonMeta> LoadCompanionsByItemId()
    {
        var map = new Dictionary<int, CompanionJsonMeta>();
        if (!TryReadJson("plugins/rcp-be-lol-game-data/global/zh_cn/v1/companions.json", out var doc) &&
            !TryReadJson("plugins/rcp-be-lol-game-data/global/default/v1/companions.json", out doc))
            return map;

        using (doc)
        {
            if (doc!.RootElement.ValueKind != JsonValueKind.Array) return map;
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                int itemId = GetInt(el, "itemId");
                if (itemId <= 0) continue;
                var rawName = GetStr(el, "name");
                var rawSpecies = GetStr(el, "speciesName");
                map[itemId] = new CompanionJsonMeta(
                    itemId,
                    GetInt(el, "speciesId"),
                    IsLocPlaceholder(rawName) ? "" : rawName,
                    IsLocPlaceholder(rawSpecies) ? "" : rawSpecies,
                    Math.Max(1, GetInt(el, "level", 1)),
                    GetStr(el, "rarity"),
                    GetStr(el, "TFTRarity"),
                    StripHtmlTags(GetStr(el, "description")),
                    GetStr(el, "loadoutsIcon"),
                    el.TryGetProperty("TFTOnly", out var to) && to.ValueKind == JsonValueKind.True);
            }
        }
        return map;
    }

    private static bool IsLocPlaceholder(string? value) =>
        string.IsNullOrWhiteSpace(value) ||
        value.StartsWith("companion_", StringComparison.OrdinalIgnoreCase) ||
        value.StartsWith("game_", StringComparison.OrdinalIgnoreCase);

    public static IReadOnlyList<BgmTrackRecord> LoadBgmCatalog(string inputRootOrDir, NameTable? names = null)
    {
        names ??= NameTable.Empty;
        var results = new List<BgmTrackRecord>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var (gameData, clientPlugins) = WadScanner.ResolveInstallDirectories(inputRootOrDir);

        // 1. Scan LeagueClient\Plugins for native .ogg background music tracks
        if (!string.IsNullOrEmpty(clientPlugins) && Directory.Exists(clientPlugins))
        {
            foreach (var wadFile in Directory.EnumerateFiles(clientPlugins, "*.wad", SearchOption.AllDirectories)
                         .OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    using var wad = ReadOnlyWadArchive.Open(wadFile);
                    foreach (var entry in wad.ReadEntries(names))
                    {
                        if (entry.Path is null) continue;
                        var ext = entry.Extension;
                        if (ext is not ("ogg" or "mp3" or "wav")) continue;

                        var lower = entry.Path.ToLowerInvariant();
                        if (lower.Contains("/champion-sfx-audios/", StringComparison.Ordinal) ||
                            lower.Contains("/vo/", StringComparison.Ordinal) ||
                            lower.Contains("/sfx-", StringComparison.Ordinal))
                            continue;

                        bool isBgm = (lower.Contains("music", StringComparison.Ordinal) ||
                                      lower.Contains("/mus-", StringComparison.Ordinal) ||
                                      lower.Contains("/mx-", StringComparison.Ordinal) ||
                                      lower.Contains("amb_", StringComparison.Ordinal) ||
                                      lower.Contains("champ-select-background", StringComparison.Ordinal))
                                     && !lower.Contains("click-track", StringComparison.Ordinal);
                        if (!isBgm) continue;

                        var key = $"{wadFile}|{entry.Hash}";
                        if (!seen.Add(key)) continue;

                        var (title, scenario, tag) = DescribeBgmUsage(entry.Path, isWwise: false);
                        results.Add(new BgmTrackRecord(
                            $"{Path.GetFileNameWithoutExtension(wadFile)}:{entry.Hash:x8}",
                            title,
                            scenario,
                            tag,
                            wadFile,
                            entry.Path,
                            entry.Hash,
                            ext,
                            entry.UncompressedSize));
                    }
                }
                catch
                {
                    // Skip partial WAD cleanly
                }
            }
        }

        // 2. Scan Game\DATA\FINAL\Maps\Shipping & Common.wad.client for Wwise in-game music banks (.wpk / mus_*_audio.bnk)
        if (!string.IsNullOrEmpty(gameData) && Directory.Exists(gameData))
        {
            var finalDir = Path.Combine(gameData, "FINAL");
            var candidates = new List<string>();
            var commonWad = Path.Combine(finalDir, "Common.wad.client");
            if (File.Exists(commonWad)) candidates.Add(commonWad);
            var mapsDir = Path.Combine(finalDir, "Maps", "Shipping");
            if (Directory.Exists(mapsDir))
            {
                foreach (var mw in Directory.EnumerateFiles(mapsDir, "*.wad.client", SearchOption.TopDirectoryOnly)
                             .Where(f => !f.EndsWith(".en_US.wad.client", StringComparison.OrdinalIgnoreCase) &&
                                         !f.EndsWith(".zh_CN.wad.client", StringComparison.OrdinalIgnoreCase))
                             .OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                    candidates.Add(mw);
            }

            foreach (var wadFile in candidates)
            {
                try
                {
                    using var wad = ReadOnlyWadArchive.Open(wadFile);
                    foreach (var entry in wad.ReadEntries(names))
                    {
                        if (entry.Path is null) continue;
                        var lower = entry.Path.ToLowerInvariant();
                        var fileName = Path.GetFileName(lower);
                        if (!fileName.StartsWith("mus_", StringComparison.Ordinal)) continue;
                        if (fileName.EndsWith("_events.bnk", StringComparison.Ordinal)) continue;
                        if (entry.Extension is not ("wpk" or "bnk")) continue;
                        if (!wad.TryGetBytes(entry.Hash, out var containerBytes)) continue;

                        var wwise = WwiseContainer.Parse(containerBytes);
                        if (wwise.Streams.Count == 0) continue;

                        var (baseTitle, scenario, tag) = DescribeBgmUsage(entry.Path, isWwise: true, wadFile: Path.GetFileName(wadFile));
                        int trackIdx = 0;
                        foreach (var st in wwise.Streams.OrderByDescending(s => s.Length))
                        {
                            // Skip tiny <30KB stinger cues unless there's only one stream
                            if (wwise.Streams.Count > 3 && st.Length < 40_000 && trackIdx >= 8) continue;
                            trackIdx++;
                            results.Add(new BgmTrackRecord(
                                $"wem:{entry.Hash:x8}:{st.WemId}",
                                $"{baseTitle} #{trackIdx} (WEM {st.WemId})",
                                scenario,
                                tag,
                                wadFile,
                                $"{entry.Path}#{st.WemId}.wem",
                                entry.Hash,
                                "wem",
                                st.Length,
                                st.WemId,
                                entry.Path));
                            if (trackIdx >= 12) break;
                        }
                    }
                }
                catch
                {
                    // Keep partial map scan resilient
                }
            }
        }

        return results
            .OrderBy(r => r.CategoryTag, StringComparer.Ordinal)
            .ThenBy(r => r.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static (string Title, string UsageScenario, string CategoryTag) DescribeBgmUsage(string path, bool isWwise, string? wadFile = null)
    {
        var lower = path.ToLowerInvariant();
        var file = Path.GetFileNameWithoutExtension(path);

        if (lower.Contains("music-inqueue-loop-summonersrift", StringComparison.Ordinal))
            return ("召唤师峡谷 · 匹配队列音乐", "玩家点击「开始寻找对局」后，在召唤师峡谷匹配排队等待期间循环播放。", "排队大厅");
        if (lower.Contains("music-inqueue-loop-howlingabyss", StringComparison.Ordinal) || lower.Contains("music-inqueue-loop-bridgeofprogress", StringComparison.Ordinal))
            return ($"极地大乱斗 · 排队音乐 ({file})", "玩家排队匹配极地大乱斗 / 进步之桥期间在客户端背景循环播放。", "排队大厅");
        if (lower.Contains("music-inqueue-loop-cherry", StringComparison.Ordinal))
            return ("斗魂竞技场 · 匹配队列音乐", "玩家进入斗魂竞技场 (Arena) 排队等待对局确认时循环播放。", "排队大厅");
        if (lower.Contains("music-inqueue-loop-urf", StringComparison.Ordinal))
            return ("无限火力 · 匹配队列音乐", "无限火力 / URF 限时模式排队等待期间循环播放。", "排队大厅");
        if (lower.Contains("music-inqueue-loop-teamfighttactics", StringComparison.Ordinal))
            return ($"云顶之弈 · 匹配队列音乐 ({file})", "云顶之弈排位或匹配模式（含各赛季主题变奏）寻找对局期间播放。", "云顶之弈");
        if (lower.Contains("music-inqueue-loop-ruby", StringComparison.Ordinal))
            return ("特殊挑战模式 (Ruby) · 排队音乐", "限时特殊挑战 / PVE 玩法队列等待对局时播放。", "排队大厅");
        if (lower.Contains("music-cs-draft-posassign", StringComparison.Ordinal))
            return ("征召选人 · 分配位置与开场", "排位/征召选人开始、向玩家展示所分配位置（上/野/中/下/辅）时播放。", "选人 BP");
        if (lower.Contains("music-cs-draft-pickintent", StringComparison.Ordinal))
            return ("征召选人 · 预选意向阶段", "选人初始约 15 秒，供双方队友预先亮出想选英雄时播放。", "选人 BP");
        if (lower.Contains("music-cs-draft-ban-base", StringComparison.Ordinal))
            return ("征召选人 · 禁用英雄基础音乐", "禁用 (Ban) 阶段的主背景音乐循环。", "选人 BP");
        if (lower.Contains("music-cs-draft-ban-intensity", StringComparison.Ordinal))
            return ($"征召选人 · 禁用紧张感叠加层 ({file})", "Ban 阶段倒计时推进、即将超时或临近结束时叠加强化的紧张氛围音轨。", "选人 BP");
        if (lower.Contains("music-cs-draft-ban-to-pick", StringComparison.Ordinal))
            return ("征召选人 · Ban 转 Pick 过渡音效", "双方禁用完毕、切换至正式轮选英雄 (Pick) 瞬间播放的转场过渡音乐。", "选人 BP");
        if (lower.Contains("music-cs-draft-pick-base", StringComparison.Ordinal))
            return ("征召选人 · 选用英雄基础音乐", "排位/征召正式选人 (Pick) 阶段背景主旋律。", "选人 BP");
        if (lower.Contains("music-cs-draft-pick-intensity", StringComparison.Ordinal))
            return ($"征召选人 · 选人高潮叠加层 ({file})", "随选人轮次接近尾声逐步叠加交响打击乐层，营造备战压迫感。", "选人 BP");
        if (lower.Contains("music-cs-draft-finalization-60sec", StringComparison.Ordinal))
            return ("征召选人 · 最后锁定备战阶段", "双方 10 位英雄全部选定后、调整符文天赋并等待加载进入峡谷的最后阶段。", "选人 BP");
        if (lower.Contains("music-cs-draft-finalization", StringComparison.Ordinal))
            return ("征召选人 · 进入载入收尾乐段", "选人锁定结束后切入加载界面的收束尾奏。", "选人 BP");
        if (lower.Contains("music-champselect-draftpick-loop-jade", StringComparison.Ordinal) || lower.Contains("champ-select-background", StringComparison.Ordinal))
            return ($"活动专属模式选人背景音乐 ({file})", "客户端特殊限时玩法（如翡翠 / Jade 专属活动模式）进入选人队列与 BP 界面时循环播放。", "选人 BP");
        if (lower.Contains("amb_forgeentrance", StringComparison.Ordinal))
            return ($"铁匠锻造活动入口氛围音乐 ({file})", "打开赛季特色锻造工坊 / 圣所活动入口界面停驻浏览时循环播放的氛围背景音。", "大厅与活动");
        if (lower.Contains("music-cs-allrandom", StringComparison.Ordinal))
            return ($"极地大乱斗 / 随机模式选人音乐 ({file})", "嚎哭深渊 / 进步之桥 / 随机无限火力选人摇骰子及换人备战阶段播放。", "选人 BP");
        if (lower.Contains("music-cs-blindpick", StringComparison.Ordinal) || lower.Contains("music-cs-assassinate", StringComparison.Ordinal))
            return ($"自选 / 特殊模式选人音乐 ({file})", "匹配自选（或血月杀 / 雪战无限火力等活动模式）选人界面播放。", "选人 BP");
        if (lower.Contains("music-ac-home", StringComparison.Ordinal) || lower.Contains("mus-pm-hub", StringComparison.Ordinal) ||
            lower.Contains("eventhub", StringComparison.Ordinal) || lower.Contains("hub-loop", StringComparison.Ordinal) ||
            lower.Contains("-theme", StringComparison.Ordinal) || lower.Contains("bkgd", StringComparison.Ordinal))
            return ($"活动中心 / 主题大厅背景音乐 ({file})", "客户端主页、赛季主题活动中心（双城之战 / 名人堂 / 赛季通行证 / 云顶中心）停驻浏览时播放。", "大厅与活动");
        if (lower.Contains("honor", StringComparison.Ordinal))
            return ($"荣誉等级系统展示氛围音 ({file})", "玩家打开「个人生涯 -> 荣誉等级」或触发荣誉升级结算展示动画时循环播放。", "客户端功能");
        if (lower.Contains("music-splash-ss19", StringComparison.Ordinal))
            return ("客户端经典登录 / 启幕主题曲", "早年客户端启幕 / 宣传页面保留的经典主题背景配乐。", "大厅与活动");

        if (isWwise)
        {
            if (lower.Contains("map11", StringComparison.Ordinal) || (wadFile?.Contains("Map11", StringComparison.OrdinalIgnoreCase) ?? false))
                return ($"召唤师峡谷 · 局内动态音乐 ({file})", "《英雄联盟》召唤师峡谷 5v5 对局中随开局出兵、元素峡谷地形变化及季节活动（如莲华/冬境）动态触发的局内 BGM。", "对局 · 峡谷");
            if (lower.Contains("map12", StringComparison.Ordinal) || (wadFile?.Contains("Map12", StringComparison.OrdinalIgnoreCase) ?? false))
                return ($"极地大乱斗 · 局内音乐 ({file})", "嚎哭深渊 / 进步之桥 / 屠夫之桥 极地大乱斗对局开局及团战阶段播放的局内 BGM。", "对局 · 大乱斗");
            if (lower.Contains("map22", StringComparison.Ordinal) || (wadFile?.Contains("Map22", StringComparison.OrdinalIgnoreCase) ?? false))
                return ($"云顶之弈 · 棋盘与回合配乐 ({file})", "云顶之弈局内根据玩家装备的传说棋盘皮肤与各战斗/选秀阶段切换的主题音乐。", "对局 · 云顶");
            if (lower.Contains("map30", StringComparison.Ordinal) || (wadFile?.Contains("Map30", StringComparison.OrdinalIgnoreCase) ?? false))
                return ($"斗魂竞技场 · 局内战斗音乐 ({file})", "斗魂竞技场 2v2v2v2 筹备回合与角斗回合战斗期间循环播放的背景音乐。", "对局 · 竞技场");
            if (lower.Contains("mus_global", StringComparison.Ordinal) || (wadFile?.Contains("Common", StringComparison.OrdinalIgnoreCase) ?? false))
                return ($"全局通用战斗事件配乐 ({file})", "多地图共享的通用局内过场、胜利/失败结算及全图氛围音轨。", "对局 · 通用");
        }

        return (file, $"客户端或游戏内音频资源（来源: {wadFile ?? Path.GetFileName(path)}）在对应大厅/模式场景播放。", "其他音乐");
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
            $"plugins/rcp-be-lol-game-data/tencent/default/{rel}",
            rel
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

    private static string FormatTftChampionSubtitle(JsonElement rec)
    {
        int rarity = GetInt(rec, "rarity");
        int cost = rarity >= 0 ? rarity + 1 : 0;
        var costStr = cost > 0 ? $"{cost} 费" : "特殊弈子";
        var traits = JoinArrayObjects(rec, "traits", "name");
        return string.IsNullOrEmpty(traits) ? costStr : $"{costStr} · {traits}";
    }

    private static string FormatTftChampionDescription(JsonElement rec)
    {
        var sb = new StringBuilder();
        var cid = GetStr(rec, "character_id");
        if (!string.IsNullOrEmpty(cid)) sb.AppendLine($"弈子标识: {cid}");
        int rarity = GetInt(rec, "rarity");
        if (rarity >= 0) sb.AppendLine($"费用 / 稀有度: {rarity + 1} 费 (rarity={rarity})");
        var traits = JoinArrayObjects(rec, "traits", "name");
        if (!string.IsNullOrEmpty(traits)) sb.AppendLine($"羁绊词条: {traits}");
        if (rec.TryGetProperty("stats", out var stats) && stats.ValueKind == JsonValueKind.Object)
        {
            var hp = stats.TryGetProperty("hp", out var hpE) ? hpE.GetRawText() : "";
            var ad = stats.TryGetProperty("damage", out var adE) ? adE.GetRawText() : "";
            var armor = stats.TryGetProperty("armor", out var arE) ? arE.GetRawText() : "";
            var mana = stats.TryGetProperty("mana", out var mnE) ? mnE.GetRawText() : "";
            if (!string.IsNullOrEmpty(hp))
                sb.AppendLine($"基础属性: 生命 {hp} · 攻击 {ad} · 护甲 {armor} · 法力 {mana}");
        }
        return sb.ToString().Trim();
    }

    private static string ResolveMapFallbackIcon(string id) => id switch
    {
        "11" => "/lol-game-data/assets/content/src/LeagueClient/MapAssets/sr_icon.png",
        "12" => "/lol-game-data/assets/content/src/LeagueClient/MapAssets/ha_icon.png",
        "22" => "/lol-game-data/assets/content/src/LeagueClient/MapAssets/tft_icon.png",
        "30" => "/lol-game-data/assets/content/src/LeagueClient/MapAssets/arena_icon.png",
        _ => ""
    };

    private static string TranslateRole(string r) => r.ToLowerInvariant() switch
    {
        "mage" => "法师",
        "assassin" => "刺客",
        "fighter" => "战士",
        "tank" => "坦克",
        "marksman" => "射手",
        "support" => "辅助",
        _ => r
    };

    private static string TranslateDamageType(string dt) => dt switch
    {
        "kMagic" => "魔法伤害",
        "kPhysical" => "物理伤害",
        "kMixed" => "混合伤害",
        _ => dt
    };

    private static string FormatCoeffArray(JsonElement el, string prop, string unit)
    {
        if (!el.TryGetProperty(prop, out var arr) || arr.ValueKind != JsonValueKind.Array) return "";
        var vals = new List<string>();
        int idx = 0;
        foreach (var item in arr.EnumerateArray())
        {
            if (idx >= 5) break;
            if (item.ValueKind == JsonValueKind.Number && item.TryGetDouble(out var d))
                vals.Add(Math.Abs(d - Math.Round(d)) < 0.05 ? ((int)Math.Round(d)).ToString(CultureInfo.InvariantCulture) : d.ToString("0.#", CultureInfo.InvariantCulture));
            idx++;
        }
        return vals.Count > 0 ? string.Join(" / ", vals) + unit : "";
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
        foreach (var key in new[] { "id", "itemId", "contentId", "mapStringId", "character_id", "name" })
        {
            if (el.TryGetProperty(key, out var p))
            {
                if (p.ValueKind == JsonValueKind.Number) return p.GetRawText();
                if (p.ValueKind == JsonValueKind.String) return p.GetString() ?? "";
            }
        }
        return "";
    }

    private static int GetInt(JsonElement el, string prop, int fallback = 0) =>
        el.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out var iv) ? iv : fallback;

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

    private static string JoinArrayObjects(JsonElement el, string prop, string childKey)
    {
        if (!el.TryGetProperty(prop, out var p) || p.ValueKind != JsonValueKind.Array) return "";
        var items = new List<string>();
        foreach (var item in p.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
                items.Add(item.GetString() ?? "");
            else if (item.ValueKind == JsonValueKind.Object)
            {
                var v = GetStr(item, childKey);
                if (!string.IsNullOrWhiteSpace(v)) items.Add(v);
            }
        }
        return string.Join(" · ", items.Where(x => !string.IsNullOrWhiteSpace(x)));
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
