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
    IReadOnlyList<string>? AnimationPaths = null,
    string? RawLabel = null,
    string? IconAssetPath = null,
    bool IsChroma = false,
    bool IsMythicChroma = false,
    string? ChromaColors = null,
    IReadOnlySet<string>? VfxHiddenSubmeshes = null,
    string? IconWadPath = null,
    string? FaceTexturePath = null)
{
    public string GetDisplayLabel(bool showChinese) =>
        showChinese ? Label : (!string.IsNullOrWhiteSpace(RawLabel) ? RawLabel! : $"Skin {SkinIndex}");
}

public sealed record ChampionCatalogItem(
    string Alias,
    string BaseWadPath,
    string? ZhCnWadPath,
    string? EnUsWadPath,
    IReadOnlyList<string> AvailableLocales,
    IReadOnlyList<ChampionSkinNode> Skins,
    string? ChineseName = null,
    string? ChineseTitle = null,
    int ChampionId = 0,
    string? SquarePortraitAssetPath = null)
{
    public string DisplayTitle =>
        !string.IsNullOrWhiteSpace(ChineseName) && !string.Equals(ChineseName, Alias, StringComparison.OrdinalIgnoreCase)
            ? $"{ChineseName} · {ChineseTitle ?? Alias} ({Alias})"
            : Alias;

    public string GetDisplayName(bool showChinese) => showChinese ? DisplayTitle : Alias;
    public string LocaleBadge => AvailableLocales.Count > 0 ? string.Join(" / ", AvailableLocales) : "Base";
    public int SkinCount => Skins.Count;
}

/// <summary>
/// Discovers champions from Game\DATA\FINAL\Champions WADs and optionally enriches
/// Chinese names/titles/skin labels/avatars/chromas from LeagueClient\Plugins\rcp-be-lol-game-data.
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
            // Ignore dummy/TFT placeholders (e.g. TFTChampion)
            if (alias.StartsWith("TFT", StringComparison.OrdinalIgnoreCase) ||
                alias.Equals("ChampionSplashes", StringComparison.OrdinalIgnoreCase))
                continue;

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
            try
            {
                if (new FileInfo(baseWad).Length < 4096) continue;
            }
            catch
            {
                continue;
            }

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
            items.Add(new ChampionCatalogItem(
                alias,
                baseWad,
                zhWad,
                enWad,
                locales,
                Array.Empty<ChampionSkinNode>(),
                locInfo?.Name,
                locInfo?.Title,
                locInfo?.ChampionId ?? 0,
                locInfo?.SquarePortraitPath));
        }
        return items;
    }

    public static IReadOnlyList<ChampionSkinNode> LoadChampionSkins(
        ChampionCatalogItem champ,
        NameTable? names = null,
        IReadOnlyDictionary<int, string>? localizedSkinNames = null) =>
        LoadChampionSkins(champ, names, localizedSkinNames, richSkins: null);

    public static IReadOnlyList<ChampionSkinNode> LoadChampionSkins(
        ChampionCatalogItem champ,
        NameTable? names,
        IReadOnlyDictionary<int, string>? localizedSkinNames,
        IReadOnlyList<ClientSkinMeta>? richSkins)
    {
        using var wad = ReadOnlyWadArchive.Open(champ.BaseWadPath);
        var aliasLower = champ.Alias.ToLowerInvariant();
        var allNamedEntries = wad.ReadEntries(names).Where(e => e.Path is not null).ToList();
        var allAnms = allNamedEntries
            .Where(e => e.Extension == "anm" && e.Path!.Contains($"/{aliasLower}/", StringComparison.OrdinalIgnoreCase))
            .Select(e => e.Path!)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var probedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i <= 119; i++)
            probedPaths.Add($"data/characters/{aliasLower}/skins/skin{i}.bin");

        foreach (var entry in allNamedEntries)
        {
            if (entry.Path!.StartsWith($"data/characters/{aliasLower}/skins/", StringComparison.OrdinalIgnoreCase) &&
                entry.Extension == "bin" &&
                !entry.Path.EndsWith("/root.bin", StringComparison.OrdinalIgnoreCase) &&
                !entry.Path.Contains("/particles/", StringComparison.OrdinalIgnoreCase))
            {
                probedPaths.Add(entry.Path.ToLowerInvariant());
            }
        }

        // Build lookup for skin icon & chroma/mythic-chroma badges from Client JSON metadata
        var skinMetaByIdx = new Dictionary<int, (string Name, string? TilePath, bool IsChroma, bool IsMythicChroma, string? Colors)>();
        if (richSkins is not null)
        {
            foreach (var sk in richSkins)
            {
                var tile = !string.IsNullOrWhiteSpace(sk.TilePath) ? sk.TilePath : sk.LoadScreenPath;
                skinMetaByIdx[sk.SkinIndex] = (sk.Name, tile, false, sk.IsMythicOrSpecial, null);
                foreach (var ch in sk.Chromas)
                {
                    skinMetaByIdx[ch.SkinIndex] = (
                        ch.Name,
                        tile, // Inherit parent skin tile portrait for chromas per design spec
                        true,
                        ch.IsMythicChroma,
                        ch.Colors.Count > 0 ? string.Join(",", ch.Colors) : null);
                }
                foreach (var tier in sk.QuestTiers)
                {
                    var tTile = !string.IsNullOrWhiteSpace(tier.TilePath) ? tier.TilePath : tile;
                    skinMetaByIdx.TryAdd(tier.SkinIndex, (tier.Name, tTile, false, true, null));
                }
            }
        }

        var skins = new List<ChampionSkinNode>();
        var depCache = new Dictionary<string, (PropertyBinDocument Doc, SkinMetadataSummary Meta)>(StringComparer.OrdinalIgnoreCase);

        foreach (var binPath in probedPaths.OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            if (!wad.TryGetBytesByPath(binPath, out var bytes)) continue;
            try
            {
                int idx = ParseSkinIndex(binPath);
                skinMetaByIdx.TryGetValue(idx, out var extra);

                string? customName = extra.Name;
                if (string.IsNullOrWhiteSpace(customName) && localizedSkinNames is not null)
                    localizedSkinNames.TryGetValue(idx, out customName);

                var node = BuildSkinNodeFromBin(
                    binPath,
                    bytes,
                    idx,
                    customName,
                    wad,
                    names,
                    allAnms,
                    depCache,
                    extra.TilePath,
                    extra.IsChroma,
                    extra.IsMythicChroma,
                    extra.Colors);
                if (node is not null)
                    skins.Add(node);
            }
            catch
            {
                // Skip non-skin bin if present
            }
        }

        return skins.OrderBy(s => s.SkinIndex).ToList();
    }

    /// <summary>
    /// Shared BIN -> 3D skin scene node resolver reused across Champions and Little Legends.
    /// Supports 2-hop recursive StaticMaterialDef dependency resolution and WAD hash textures.
    /// </summary>
    public static ChampionSkinNode? BuildSkinNodeFromBin(
        string binPath,
        byte[] binBytes,
        int skinIndex,
        string? localizedName,
        ReadOnlyWadArchive wad,
        NameTable? names,
        IReadOnlyList<string> allAnms,
        Dictionary<string, (PropertyBinDocument Doc, SkinMetadataSummary Meta)> depCache,
        string? iconAssetPath = null,
        bool isChroma = false,
        bool isMythicChroma = false,
        string? chromaColors = null,
        string? defaultBaseLabel = null)
    {
        var doc = PropertyBinDocument.Parse(binBytes);
        var meta = doc.ExtractSkinMetadata(names);

        (PropertyBinDocument Doc, SkinMetadataSummary Meta)? LoadDep(string depPath)
        {
            var norm = depPath.Replace('\\', '/').Trim().ToLowerInvariant();
            if (depCache.TryGetValue(norm, out var cached)) return cached;
            if (!wad.TryGetBytesByPath(norm, out var depBytes)) return null;
            try
            {
                var d = PropertyBinDocument.Parse(depBytes);
                var m = d.ExtractSkinMetadata(names);
                var tuple = (d, m);
                depCache[norm] = tuple;
                return tuple;
            }
            catch
            {
                return null;
            }
        }

        var mergedMaterials = new Dictionary<uint, StaticMaterialInfo>(meta.StaticMaterials);
        var animSet = new HashSet<string>(meta.AnimationPaths, StringComparer.OrdinalIgnoreCase);

        void CollectDeps(PropertyBinDocument curDoc, int depth)
        {
            if (depth > 2) return;
            foreach (var dep in curDoc.Dependencies)
            {
                var loaded = LoadDep(dep);
                if (loaded is null) continue;
                foreach (var kv in loaded.Value.Meta.StaticMaterials)
                    mergedMaterials.TryAdd(kv.Key, kv.Value);
                if (depth == 0 || dep.Contains("/animations/", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var ap in loaded.Value.Meta.AnimationPaths)
                        animSet.Add(ap);
                }

                // Follow depth-2 dependency if materials or animation graph still have unresolved links
                bool needsSecondHop = depth == 0 && (
                    (meta.DefaultMaterialHash is uint dm && !mergedMaterials.ContainsKey(dm)) ||
                    meta.SubmeshMaterialHashes.Values.Any(h => !mergedMaterials.ContainsKey(h)));
                if (needsSecondHop && !dep.Contains("/animations/", StringComparison.OrdinalIgnoreCase))
                    CollectDeps(loaded.Value.Doc, depth + 1);
            }
        }

        CollectDeps(doc, 0);

        if (animSet.Count == 0 && allAnms.Count > 0)
        {
            var folderToken = skinIndex == 0 ? "/base/" : $"/skin{skinIndex:D2}/";
            var folderTokenShort = $"/skin{skinIndex}/";
            foreach (var a in allAnms)
            {
                if (a.Contains(folderToken, StringComparison.OrdinalIgnoreCase) ||
                    a.Contains(folderTokenShort, StringComparison.OrdinalIgnoreCase))
                    animSet.Add(a);
            }
            if (animSet.Count == 0 && skinIndex != 0)
            {
                foreach (var a in allAnms.Where(x => x.Contains("/base/", StringComparison.OrdinalIgnoreCase)))
                    animSet.Add(a);
            }
        }

        foreach (var th in meta.TextureHashes)
        {
            var resolved = names?.GetWadPath(th) ?? (wad.TryGetBytes(th, out _) ? $"wadhash://{th:x16}" : null);
            if (!string.IsNullOrEmpty(resolved) &&
                (resolved.StartsWith("wadhash://", StringComparison.Ordinal) ||
                 resolved.EndsWith(".tex", StringComparison.OrdinalIgnoreCase) ||
                 resolved.EndsWith(".dds", StringComparison.OrdinalIgnoreCase)) &&
                !PropertyBinDocument.IsUiPortraitTexture(resolved) &&
                !meta.TexturePaths.Contains(resolved, StringComparer.OrdinalIgnoreCase))
            {
                meta.TexturePaths.Add(resolved);
            }
        }

        bool needsWadFallback = StaticMaterialInfo.IsWeakDefaultTexture(meta.DefaultTexturePath) ||
                                (string.IsNullOrWhiteSpace(meta.FaceTexturePath) &&
                                 binPath.Contains("/pet", StringComparison.OrdinalIgnoreCase));
        var submeshTextures = meta.ResolveSubmeshTextures(mergedMaterials, names);

        // WAD same-theme folder fallback when .bin references blank/placeholder/missing body or variant face decals
        if ((StaticMaterialInfo.IsWeakDefaultTexture(meta.DefaultTexturePath) ||
             (needsWadFallback && string.IsNullOrWhiteSpace(meta.FaceTexturePath))) &&
            !string.IsNullOrWhiteSpace(meta.SimpleSkinPath))
        {
            var sknDir = meta.SimpleSkinPath.Replace('\\', '/');
            int slash = sknDir.LastIndexOf('/');
            if (slash > 0)
            {
                sknDir = sknDir[..(slash + 1)];
                bool sknInThemes = sknDir.Contains("/themes/", StringComparison.OrdinalIgnoreCase);
                bool sknInSkins = sknDir.Contains("/skins/", StringComparison.OrdinalIgnoreCase);
                var sameThemeTexs = wad.ReadEntries(names)
                    .Where(e => e.Path is not null &&
                                (e.Extension == "tex" || e.Extension == "dds") &&
                                e.Path.StartsWith(sknDir, StringComparison.OrdinalIgnoreCase) &&
                                (sknInThemes || !e.Path.Contains("/themes/", StringComparison.OrdinalIgnoreCase)) &&
                                (sknInSkins || !e.Path.Contains("/skins/", StringComparison.OrdinalIgnoreCase)) &&
                                !e.Path.Contains("/particles/", StringComparison.OrdinalIgnoreCase) &&
                                !PropertyBinDocument.IsUiPortraitTexture(e.Path) &&
                                !StaticMaterialInfo.IsUtilityOrMaskPath(e.Path))
                    .Select(e => e.Path!)
                    .ToList();

                if (StaticMaterialInfo.IsWeakDefaultTexture(meta.DefaultTexturePath))
                {
                    var wadBest = sameThemeTexs
                        .Where(p => !StaticMaterialInfo.IsWeakDefaultTexture(p))
                        .OrderByDescending(p =>
                        {
                            var l = p.ToLowerInvariant();
                            int s = 0;
                            if (l.Contains("_body", StringComparison.Ordinal)) s += 50;
                            if (l.Contains("_base", StringComparison.Ordinal)) s += 20;
                            if (l.Contains("_tx_cm", StringComparison.Ordinal)) s += 30;
                            return s;
                        })
                        .ThenBy(p => p, StringComparer.OrdinalIgnoreCase)
                        .FirstOrDefault();

                    if (!string.IsNullOrWhiteSpace(wadBest))
                        meta.DefaultTexturePath = wadBest;
                }

                if (string.IsNullOrWhiteSpace(meta.FaceTexturePath))
                {
                    string variantStem = "";
                    if (!string.IsNullOrWhiteSpace(meta.DefaultTexturePath))
                    {
                        var df = Path.GetFileNameWithoutExtension(meta.DefaultTexturePath).ToLowerInvariant();
                        foreach (var suf in new[] { "_body_tx_cm", "_tx_cm", "_body" })
                        {
                            if (df.EndsWith(suf, StringComparison.Ordinal))
                            {
                                variantStem = df[..^suf.Length];
                                break;
                            }
                        }
                    }

                    var faceBest = sameThemeTexs
                        .Where(StaticMaterialInfo.IsFaceDecalTexture)
                        .OrderByDescending(p =>
                        {
                            var f = Path.GetFileNameWithoutExtension(p).ToLowerInvariant();
                            int s = 0;
                            if (!string.IsNullOrEmpty(variantStem) && f.StartsWith(variantStem + "_", StringComparison.Ordinal)) s += 100;
                            if (f.EndsWith("_face_tx_cm", StringComparison.Ordinal) || f.EndsWith("_face", StringComparison.Ordinal)) s += 50;
                            if (f.Contains("face1", StringComparison.Ordinal)) s -= 20;
                            if (f.Contains("finisher", StringComparison.Ordinal)) s -= 40;
                            return s;
                        })
                        .ThenBy(p => p, StringComparer.OrdinalIgnoreCase)
                        .FirstOrDefault();

                    if (!string.IsNullOrWhiteSpace(faceBest))
                        meta.FaceTexturePath = faceBest;
                }
            }
        }

        foreach (var st in submeshTextures.Values)
        {
            if (!meta.TexturePaths.Contains(st, StringComparer.OrdinalIgnoreCase))
                meta.TexturePaths.Add(st);
        }
        if (!string.IsNullOrWhiteSpace(meta.FaceTexturePath) &&
            !meta.TexturePaths.Contains(meta.FaceTexturePath, StringComparer.OrdinalIgnoreCase))
        {
            meta.TexturePaths.Insert(0, meta.FaceTexturePath);
        }
        if (!string.IsNullOrWhiteSpace(meta.DefaultTexturePath) &&
            !meta.TexturePaths.Contains(meta.DefaultTexturePath, StringComparer.OrdinalIgnoreCase))
        {
            meta.TexturePaths.Insert(0, meta.DefaultTexturePath);
        }

        string label = !string.IsNullOrWhiteSpace(localizedName)
            ? $"Skin {skinIndex} · {localizedName}"
            : (!string.IsNullOrWhiteSpace(defaultBaseLabel)
                ? defaultBaseLabel!
                : (skinIndex == 0 ? "Skin 0 · 基础外观" : $"Skin {skinIndex}"));

        string rawLabel = !string.IsNullOrWhiteSpace(meta.ChampionSkinName)
            ? $"Skin {skinIndex} · {meta.ChampionSkinName}"
            : (skinIndex == 0 ? "Skin 0 · Base" : $"Skin {skinIndex}");

        int eventCount = meta.BankUnits.Sum(b => b.Events.Count);
        return new ChampionSkinNode(
            skinIndex,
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
            animSet.OrderBy(a => a, StringComparer.OrdinalIgnoreCase).ToList(),
            rawLabel,
            iconAssetPath,
            isChroma,
            isMythicChroma,
            chromaColors,
            meta.VfxAutoHideSubmeshes,
            meta.IconCirclePath ?? meta.LoadscreenPath,
            meta.FaceTexturePath);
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
