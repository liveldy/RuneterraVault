namespace RuneterraVault.Core.LoL;

public sealed record LittleLegendCatalogItem(
    string SpeciesKey,
    string ChineseSpeciesName,
    string EnglishName,
    string CompanionsWadPath,
    IReadOnlyList<string> SkinBinPaths,
    string? IconAssetPath = null,
    string? IconWadPath = null)
{
    public int VariantCount => SkinBinPaths.Count;

    public string DisplayTitle =>
        !string.IsNullOrWhiteSpace(ChineseSpeciesName) &&
        !string.Equals(ChineseSpeciesName, EnglishName, StringComparison.OrdinalIgnoreCase)
            ? $"{ChineseSpeciesName} ({EnglishName})"
            : EnglishName;

    public string GetDisplayName(bool showChinese) => showChinese ? DisplayTitle : EnglishName;
}

/// <summary>
/// Discovers Little Legends (Tacticians) from Game\DATA\FINAL\Companions.wad.client
/// and enriches Chinese names, star levels, and preview icons from companions.json.
/// </summary>
public static class LittleLegendsCatalogService
{
    public static IReadOnlyList<LittleLegendCatalogItem> DiscoverLittleLegends(
        string inputPath,
        IReadOnlyDictionary<int, CompanionJsonMeta>? companionMetaByItemId = null,
        NameTable? names = null)
    {
        var (gameData, _) = WadScanner.ResolveInstallDirectories(inputPath);
        if (string.IsNullOrEmpty(gameData) || !Directory.Exists(gameData))
            return Array.Empty<LittleLegendCatalogItem>();

        var companionsWad = Path.Combine(gameData, "FINAL", "Companions.wad.client");
        if (!File.Exists(companionsWad))
        {
            companionsWad = Directory.EnumerateFiles(gameData, "Companions.wad.client", SearchOption.AllDirectories)
                .FirstOrDefault() ?? "";
        }
        if (string.IsNullOrEmpty(companionsWad) || !File.Exists(companionsWad))
            return Array.Empty<LittleLegendCatalogItem>();

        using var wad = ReadOnlyWadArchive.Open(companionsWad);
        var entries = wad.ReadEntries(names);

        var grouped = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in entries)
        {
            if (e.Path is null || e.Extension != "bin") continue;
            // data/characters/<petkey>/skins/skin<N>.bin
            if (!e.Path.StartsWith("data/characters/", StringComparison.OrdinalIgnoreCase)) continue;
            var parts = e.Path.Split('/');
            if (parts.Length < 5 || !parts[3].Equals("skins", StringComparison.OrdinalIgnoreCase)) continue;
            var fileName = parts[4];
            if (!fileName.StartsWith("skin", StringComparison.OrdinalIgnoreCase)) continue;

            var speciesKey = parts[2].ToLowerInvariant();
            if (!grouped.TryGetValue(speciesKey, out var list))
            {
                list = new List<string>();
                grouped[speciesKey] = list;
            }
            list.Add(e.Path.ToLowerInvariant());
        }

        var items = new List<LittleLegendCatalogItem>(grouped.Count);
        foreach (var (speciesKey, binList) in grouped.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
        {
            var sortedBins = binList
                .OrderBy(ParseSkinIndex)
                .ThenBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToList();

            string englishName = PrettifyPetKey(speciesKey);
            string? chineseSpecies = null;
            string? iconAsset = null;
            string? iconWad = null;

            // Read first available skin bin (~1KB) to correlate championSkinId -> companions.json
            foreach (var firstBin in sortedBins.Take(3))
            {
                if (!wad.TryGetBytesByPath(firstBin, out var bytes)) continue;
                try
                {
                    var meta = PropertyBinDocument.Parse(bytes).ExtractSkinMetadata(names);
                    if (meta.ChampionSkinId is int sid &&
                        companionMetaByItemId is not null &&
                        companionMetaByItemId.TryGetValue(sid, out var jMeta))
                    {
                        var candidate = !string.IsNullOrWhiteSpace(jMeta.SpeciesName) ? jMeta.SpeciesName : jMeta.Name;
                        if (!string.IsNullOrWhiteSpace(candidate) &&
                            !candidate.StartsWith("companion_", StringComparison.OrdinalIgnoreCase))
                        {
                            chineseSpecies = candidate;
                        }
                        iconAsset = jMeta.LoadoutsIcon;
                    }
                    iconWad ??= meta.IconCirclePath ?? meta.LoadscreenPath;
                    if (!string.IsNullOrWhiteSpace(chineseSpecies) || !string.IsNullOrWhiteSpace(iconWad))
                        break;
                }
                catch
                {
                    // Skip broken stub bin cleanly
                }
            }

            items.Add(new LittleLegendCatalogItem(
                speciesKey,
                chineseSpecies ?? englishName,
                englishName,
                companionsWad,
                sortedBins,
                iconAsset,
                iconWad));
        }

        return items
            .OrderByDescending(i => i.ChineseSpeciesName != i.EnglishName)
            .ThenBy(i => i.ChineseSpeciesName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static IReadOnlyList<ChampionSkinNode> LoadVariants(
        LittleLegendCatalogItem companion,
        IReadOnlyDictionary<int, CompanionJsonMeta>? companionMetaByItemId = null,
        NameTable? names = null)
    {
        if (!File.Exists(companion.CompanionsWadPath))
            return Array.Empty<ChampionSkinNode>();

        using var wad = ReadOnlyWadArchive.Open(companion.CompanionsWadPath);
        var entries = wad.ReadEntries(names).Where(e => e.Path is not null).ToList();
        var speciesToken = $"/{companion.SpeciesKey}/";
        var allAnms = entries
            .Where(e => e.Extension == "anm" && e.Path!.Contains(speciesToken, StringComparison.OrdinalIgnoreCase))
            .Select(e => e.Path!)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var depCache = new Dictionary<string, (PropertyBinDocument Doc, SkinMetadataSummary Meta)>(StringComparer.OrdinalIgnoreCase);
        var variants = new List<ChampionSkinNode>();

        foreach (var binPath in companion.SkinBinPaths)
        {
            if (!wad.TryGetBytesByPath(binPath, out var bytes)) continue;
            try
            {
                int idx = ParseSkinIndex(binPath);
                var doc = PropertyBinDocument.Parse(bytes);
                var quickMeta = doc.ExtractSkinMetadata(names);

                CompanionJsonMeta? jMeta = null;
                if (quickMeta.ChampionSkinId is int sid && companionMetaByItemId is not null)
                    companionMetaByItemId.TryGetValue(sid, out jMeta);

                string? locName = jMeta is not null && !string.IsNullOrWhiteSpace(jMeta.Name)
                    ? $"{jMeta.Name} · {jMeta.Level}★"
                    : (!string.IsNullOrWhiteSpace(quickMeta.ChampionSkinName) && !quickMeta.ChampionSkinName.StartsWith("companion_", StringComparison.OrdinalIgnoreCase)
                        ? $"{quickMeta.ChampionSkinName} · {(jMeta?.Level ?? Math.Max(1, idx))}★"
                        : $"形态 {idx}");

                bool isSpecial = jMeta?.Rarity is "Mythic" or "Ultimate" or "Legendary" ||
                                 (jMeta?.Name.Contains("至臻", StringComparison.OrdinalIgnoreCase) ?? false);

                var node = ChampionCatalogService.BuildSkinNodeFromBin(
                    binPath,
                    bytes,
                    idx,
                    locName,
                    wad,
                    names,
                    allAnms,
                    depCache,
                    jMeta?.LoadoutsIcon,
                    isChroma: false,
                    isMythicChroma: isSpecial,
                    chromaColors: null,
                    defaultBaseLabel: $"形态 #{idx}");
                if (node is not null && (!string.IsNullOrEmpty(node.SimpleSkinPath) || node.TexturePaths.Count > 0))
                    variants.Add(node);
            }
            catch
            {
                // Keep loading remaining companion tiers
            }
        }

        return variants.OrderBy(v => v.SkinIndex).ToList();
    }

    private static int ParseSkinIndex(string binPath)
    {
        var stem = Path.GetFileNameWithoutExtension(binPath);
        return stem.StartsWith("skin", StringComparison.OrdinalIgnoreCase) && int.TryParse(stem[4..], out int idx)
            ? idx
            : 9999;
    }

    private static string PrettifyPetKey(string key)
    {
        if (key.StartsWith("petchibi", StringComparison.OrdinalIgnoreCase) && key.Length > 8)
            return "Chibi " + char.ToUpperInvariant(key[8]) + key[9..];
        if (key.StartsWith("petstyletwo", StringComparison.OrdinalIgnoreCase) && key.Length > 11)
            return "Unbound " + char.ToUpperInvariant(key[11]) + key[12..];
        if (key.StartsWith("pet", StringComparison.OrdinalIgnoreCase) && key.Length > 3)
            return char.ToUpperInvariant(key[3]) + key[4..];
        return key;
    }
}
