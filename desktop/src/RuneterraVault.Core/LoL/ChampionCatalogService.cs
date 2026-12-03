namespace RuneterraVault.Core.LoL;

public sealed record ChampionSkinNode(
    int SkinIndex,
    string Label,
    string BinPath,
    string? SimpleSkinPath,
    string? SkeletonPath,
    IReadOnlyList<string> TexturePaths,
    int AudioBankCount,
    int EventCount,
    string? DefaultTexturePath = null,
    IReadOnlyDictionary<string, string>? SubmeshTextures = null,
    IReadOnlySet<string>? InitialHiddenSubmeshes = null,
    IReadOnlyList<string>? AnimationPaths = null);

public sealed record ChampionCatalogItem(
    string Alias,
    string BaseWadPath,
    string? ZhCnWadPath,
    string? EnUsWadPath,
    IReadOnlyList<string> AvailableLocales,
    IReadOnlyList<ChampionSkinNode> Skins,
    string? ChineseName = null,
    string? ChineseTitle = null)
{
    public string DisplayTitle =>
        !string.IsNullOrWhiteSpace(ChineseName) && !string.Equals(ChineseName, Alias, StringComparison.OrdinalIgnoreCase)
            ? $"{ChineseName} · {ChineseTitle ?? Alias} ({Alias})"
            : Alias;

    public string LocaleBadge => AvailableLocales.Count > 0 ? string.Join(" / ", AvailableLocales) : "Base";
    public int SkinCount => Skins.Count;
}

/// <summary>
/// Discovers champions from Game\DATA\FINAL\Champions WADs and optionally enriches
/// Chinese names/titles/skin labels from LeagueClient\Plugins\rcp-be-lol-game-data.
/// </summary>
public static class ChampionCatalogService
{
    public static IReadOnlyList<ChampionCatalogItem> DiscoverChampions(
        string inputPath,
        IReadOnlyDictionary<string, ClientChampionLocalization>? localization = null)
    {
        var (gameData, clientPlugins) = WadScanner.ResolveInstallDirectories(inputPath);
        string champsDir = "";
        if (!string.IsNullOrEmpty(gameData) && Directory.Exists(gameData))
        {
            var candidate = Path.Combine(gameData, "FINAL", "Champions");
            champsDir = Directory.Exists(candidate)
                ? candidate
                : Directory.EnumerateDirectories(gameData, "Champions", SearchOption.AllDirectories).FirstOrDefault() ?? "";
        }
        if (string.IsNullOrEmpty(champsDir) || !Directory.Exists(champsDir))
            return Array.Empty<ChampionCatalogItem>();

        localization ??= !string.IsNullOrEmpty(clientPlugins)
            ? LeagueClientDataService.TryLoadChampionLocalization(clientPlugins)
            : null;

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

            ClientChampionLocalization? locInfo = null;
            localization?.TryGetValue(alias, out locInfo);
            items.Add(new ChampionCatalogItem(alias, baseWad, zhWad, enWad, locales, Array.Empty<ChampionSkinNode>(), locInfo?.Name, locInfo?.Title));
        }
        return items;
    }

    public static IReadOnlyList<ChampionSkinNode> LoadChampionSkins(
        ChampionCatalogItem champ,
        NameTable? names = null,
        IReadOnlyDictionary<int, string>? localizedSkinNames = null)
    {
        var skins = new List<ChampionSkinNode>();
        using var wad = ReadOnlyWadArchive.Open(champ.BaseWadPath);
        var aliasLower = champ.Alias.ToLowerInvariant();

        var allNamedEntries = wad.ReadEntries(names).Where(e => e.Path is not null).ToList();
        var allAnms = allNamedEntries
            .Where(e => e.Extension == "anm" && e.Path!.Contains($"/{aliasLower}/", StringComparison.OrdinalIgnoreCase))
            .Select(e => e.Path!)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var probedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i <= 99; i++)
            probedPaths.Add($"data/characters/{aliasLower}/skins/skin{i}.bin");

        foreach (var entry in allNamedEntries)
        {
            if (entry.Path!.StartsWith($"data/characters/{aliasLower}/skins/", StringComparison.OrdinalIgnoreCase) &&
                entry.Extension == "bin" &&
                !entry.Path.Contains("/particles/", StringComparison.OrdinalIgnoreCase))
            {
                probedPaths.Add(entry.Path.ToLowerInvariant());
            }
        }

        // Cache dependency StaticMaterials + Animation lists per WAD so skinMaterial overrides resolve cleanly
        var depCache = new Dictionary<string, SkinMetadataSummary>(StringComparer.OrdinalIgnoreCase);
        SkinMetadataSummary? LoadDepMeta(string depPath)
        {
            var norm = depPath.Replace('\\', '/').Trim().ToLowerInvariant();
            if (depCache.TryGetValue(norm, out var cached)) return cached;
            if (!wad.TryGetBytesByPath(norm, out var depBytes)) return null;
            try
            {
                var d = PropertyBinDocument.Parse(depBytes).ExtractSkinMetadata(names);
                depCache[norm] = d;
                return d;
            }
            catch
            {
                return null;
            }
        }

        foreach (var binPath in probedPaths.OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            if (!wad.TryGetBytesByPath(binPath, out var bytes)) continue;
            try
            {
                var doc = PropertyBinDocument.Parse(bytes);
                var meta = doc.ExtractSkinMetadata(names);
                int idx = ParseSkinIndex(binPath);

                string? customName = null;
                localizedSkinNames?.TryGetValue(idx, out customName);
                string label = !string.IsNullOrWhiteSpace(customName)
                    ? $"Skin {idx} · {customName}"
                    : (idx == 0 ? "Skin 0 · 基础外观" : $"Skin {idx}");

                // Merge external StaticMaterialDef & animation paths from dependencies (especially Animations/SkinX.bin & Multi_Skins)
                var mergedMaterials = new Dictionary<uint, StaticMaterialInfo>(meta.StaticMaterials);
                var animSet = new HashSet<string>(meta.AnimationPaths, StringComparer.OrdinalIgnoreCase);

                foreach (var dep in doc.Dependencies)
                {
                    var isAnimDep = dep.Contains("/animations/", StringComparison.OrdinalIgnoreCase);
                    if (!isAnimDep && meta.SubmeshMaterialHashes.Count == 0 && meta.DefaultMaterialHash is null)
                        continue;

                    var depMeta = LoadDepMeta(dep);
                    if (depMeta is null) continue;
                    foreach (var kv in depMeta.StaticMaterials)
                        mergedMaterials.TryAdd(kv.Key, kv.Value);
                    foreach (var ap in depMeta.AnimationPaths)
                        animSet.Add(ap);
                }

                // Fallback animation scan by folder when Animations/SkinX.bin doesn't enumerate strings directly
                if (animSet.Count == 0)
                {
                    var folderToken = idx == 0 ? "/base/" : $"/skin{idx:D2}/";
                    var folderTokenShort = $"/skin{idx}/";
                    foreach (var a in allAnms)
                    {
                        if (a.Contains(folderToken, StringComparison.OrdinalIgnoreCase) ||
                            a.Contains(folderTokenShort, StringComparison.OrdinalIgnoreCase))
                            animSet.Add(a);
                    }
                    if (animSet.Count == 0 && idx != 0)
                    {
                        foreach (var a in allAnms.Where(x => x.Contains("/base/", StringComparison.OrdinalIgnoreCase)))
                            animSet.Add(a);
                    }
                }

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

                var submeshTextures = meta.ResolveSubmeshTextures(mergedMaterials, names);
                foreach (var st in submeshTextures.Values)
                {
                    if (!meta.TexturePaths.Contains(st, StringComparer.OrdinalIgnoreCase))
                        meta.TexturePaths.Add(st);
                }
                if (!string.IsNullOrWhiteSpace(meta.DefaultTexturePath) &&
                    !meta.TexturePaths.Contains(meta.DefaultTexturePath, StringComparer.OrdinalIgnoreCase))
                {
                    meta.TexturePaths.Insert(0, meta.DefaultTexturePath);
                }

                int eventCount = meta.BankUnits.Sum(b => b.Events.Count);
                skins.Add(new ChampionSkinNode(
                    idx,
                    label,
                    binPath,
                    meta.SimpleSkinPath,
                    meta.SkeletonPath,
                    meta.TexturePaths,
                    meta.BankUnits.Count,
                    eventCount,
                    meta.DefaultTexturePath,
                    submeshTextures,
                    meta.InitialHiddenSubmeshes,
                    animSet.OrderBy(a => a, StringComparer.OrdinalIgnoreCase).ToList()));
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
