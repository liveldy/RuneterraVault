namespace RuneterraVault.Core.LoL;

public sealed record ChampionSkinNode(
    int SkinIndex,
    string Label,
    string BinPath,
    string? SimpleSkinPath,
    string? SkeletonPath,
    IReadOnlyList<string> TexturePaths,
    int AudioBankCount,
    int EventCount);

public sealed record ChampionCatalogItem(
    string Alias,
    string BaseWadPath,
    string? ZhCnWadPath,
    string? EnUsWadPath,
    IReadOnlyList<string> AvailableLocales,
    IReadOnlyList<ChampionSkinNode> Skins)
{
    public string DisplayTitle => Alias;
    public string LocaleBadge => AvailableLocales.Count > 0 ? string.Join(" / ", AvailableLocales) : "Base";
    public int SkinCount => Skins.Count;
}

/// <summary>
/// Discovers champions directly from Game\DATA\FINAL\Champions WADs (zero dependency on LeagueClient)
/// and inspects skin0..N .bin files to organize models, textures, and voice banks per champion skin.
/// </summary>
public static class ChampionCatalogService
{
    public static IReadOnlyList<ChampionCatalogItem> DiscoverChampions(string inputPath)
    {
        var (gameData, _) = WadScanner.ResolveInstallDirectories(inputPath);
        var champsDir = Path.Combine(gameData, "FINAL", "Champions");
        if (!Directory.Exists(champsDir))
            champsDir = Directory.EnumerateDirectories(gameData, "Champions", SearchOption.AllDirectories).FirstOrDefault() ?? "";
        if (!Directory.Exists(champsDir))
            return Array.Empty<ChampionCatalogItem>();

        var grouped = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.EnumerateFiles(champsDir, "*.wad.client", SearchOption.TopDirectoryOnly))
        {
            var name = Path.GetFileName(file);
            var alias = ExtractChampionAlias(name);
            if (!grouped.TryGetValue(alias, out var list))
            {
                list = new List<string>();
                grouped[alias] = list;
            }
            list.Add(file);
        }

        var items = new List<ChampionCatalogItem>(grouped.Count);
        foreach (var (alias, files) in grouped.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
        {
            var baseWad = files.FirstOrDefault(f => Path.GetFileName(f).Equals($"{alias}.wad.client", StringComparison.OrdinalIgnoreCase))
                          ?? files[0];
            var zhWad = files.FirstOrDefault(f => f.EndsWith(".zh_CN.wad.client", StringComparison.OrdinalIgnoreCase));
            var enWad = files.FirstOrDefault(f => f.EndsWith(".en_US.wad.client", StringComparison.OrdinalIgnoreCase));
            var locales = new List<string>();
            if (zhWad is not null) locales.Add("zh_CN");
            if (enWad is not null) locales.Add("en_US");
            foreach (var f in files)
            {
                var fn = Path.GetFileName(f);
                if (fn.Equals($"{alias}.wad.client", StringComparison.OrdinalIgnoreCase)) continue;
                var loc = fn.Replace($"{alias}.", "", StringComparison.OrdinalIgnoreCase).Replace(".wad.client", "", StringComparison.OrdinalIgnoreCase);
                if (!locales.Contains(loc, StringComparer.OrdinalIgnoreCase)) locales.Add(loc);
            }

            items.Add(new ChampionCatalogItem(alias, baseWad, zhWad, enWad, locales, Array.Empty<ChampionSkinNode>()));
        }
        return items;
    }

    public static IReadOnlyList<ChampionSkinNode> LoadChampionSkins(ChampionCatalogItem champ, NameTable? names = null)
    {
        var skins = new List<ChampionSkinNode>();
        using var wad = ReadOnlyWadArchive.Open(champ.BaseWadPath);
        var aliasLower = champ.Alias.ToLowerInvariant();

        // Probe skin0..skin99 and also any named skin*.bin from NameTable
        var probedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i <= 80; i++)
            probedPaths.Add($"data/characters/{aliasLower}/skins/skin{i}.bin");

        foreach (var entry in wad.ReadEntries(names))
        {
            if (entry.Path is not null &&
                entry.Path.StartsWith($"data/characters/{aliasLower}/skins/", StringComparison.OrdinalIgnoreCase) &&
                entry.Extension == "bin" &&
                !entry.Path.Contains("/particles/", StringComparison.OrdinalIgnoreCase))
            {
                probedPaths.Add(entry.Path.ToLowerInvariant());
            }
        }

        foreach (var binPath in probedPaths.OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            if (!wad.TryGetBytesByPath(binPath, out var bytes)) continue;
            try
            {
                var doc = PropertyBinDocument.Parse(bytes);
                var meta = doc.ExtractSkinMetadata();
                int idx = ParseSkinIndex(binPath);
                string label = idx == 0 ? "Skin 0 · 基础外观" : $"Skin {idx}";
                int eventCount = meta.BankUnits.Sum(b => b.Events.Count);
                foreach (var th in meta.TextureHashes)
                {
                    var resolved = names?.GetWadPath(th);
                    if (!string.IsNullOrEmpty(resolved) &&
                        (resolved.EndsWith(".tex", StringComparison.OrdinalIgnoreCase) || resolved.EndsWith(".dds", StringComparison.OrdinalIgnoreCase)) &&
                        !meta.TexturePaths.Contains(resolved, StringComparer.OrdinalIgnoreCase))
                    {
                        meta.TexturePaths.Add(resolved);
                    }
                }
                skins.Add(new ChampionSkinNode(
                    idx,
                    label,
                    binPath,
                    meta.SimpleSkinPath,
                    meta.SkeletonPath,
                    meta.TexturePaths,
                    meta.BankUnits.Count,
                    eventCount));
            }
            catch
            {
                // Skip non-skin bin if present
            }
        }

        return skins.OrderBy(s => s.SkinIndex).ToList();
    }

    public static VoiceMappingReport MapChampionVoice(
        ChampionCatalogItem champ,
        ChampionSkinNode skin,
        string locale,
        NameTable? names = null,
        bool includeSfx = false)
    {
        using var baseWad = ReadOnlyWadArchive.Open(champ.BaseWadPath);
        var locPath = locale.Equals("zh_CN", StringComparison.OrdinalIgnoreCase) ? champ.ZhCnWadPath
                    : locale.Equals("en_US", StringComparison.OrdinalIgnoreCase) ? champ.EnUsWadPath
                    : null;
        using var locWad = !string.IsNullOrEmpty(locPath) && File.Exists(locPath)
            ? ReadOnlyWadArchive.Open(locPath)
            : null;

        var binBytes = baseWad.TryGetBytesByPath(skin.BinPath, out var b) ? b : Array.Empty<byte>();
        var binDoc = binBytes.Length > 0 ? PropertyBinDocument.Parse(binBytes) : new PropertyBinDocument();

        return VoiceEventMapper.MapChampionSkinAudio(
            champ.Alias,
            skin.Label,
            locale,
            baseWad,
            locWad,
            binDoc,
            names,
            includeSfx);
    }

    private static string ExtractChampionAlias(string wadFileName)
    {
        var stem = wadFileName.EndsWith(".wad.client", StringComparison.OrdinalIgnoreCase)
            ? wadFileName[..^".wad.client".Length]
            : Path.GetFileNameWithoutExtension(wadFileName);
        var dot = stem.IndexOf('.');
        return dot > 0 ? stem[..dot] : stem;
    }

    private static int ParseSkinIndex(string binPath)
    {
        var name = Path.GetFileNameWithoutExtension(binPath);
        if (name.StartsWith("skin", StringComparison.OrdinalIgnoreCase) && int.TryParse(name[4..], out int n))
            return n;
        return 999;
    }
}
