using System.Buffers.Binary;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Text;
using RuneterraVault.Core.Services;

namespace RuneterraVault.Core.LoL;

public sealed class NameTable
{
    public static NameTable Empty { get; } = new(new Dictionary<ulong, string>(), new Dictionary<uint, string>(), new Dictionary<uint, string>(), new Dictionary<uint, string>(), new Dictionary<uint, string>());

    internal readonly Dictionary<ulong, string> _wadPaths;
    internal readonly Dictionary<uint, string> _binEntries;
    internal readonly Dictionary<uint, string> _binFields;
    internal readonly Dictionary<uint, string> _binTypes;
    internal readonly Dictionary<uint, string> _binHashes;

    public NameTable(
        Dictionary<ulong, string> wadPaths,
        Dictionary<uint, string> binEntries,
        Dictionary<uint, string> binFields,
        Dictionary<uint, string> binTypes,
        Dictionary<uint, string> binHashes)
    {
        _wadPaths = wadPaths;
        _binEntries = binEntries;
        _binFields = binFields;
        _binTypes = binTypes;
        _binHashes = binHashes;
    }

    public int WadPathCount => _wadPaths.Count;
    public int BinSymbolCount => _binEntries.Count + _binFields.Count + _binTypes.Count + _binHashes.Count;

    public string? GetWadPath(ulong hash) => _wadPaths.TryGetValue(hash, out var p) ? p : null;
    public string? GetBinEntry(uint hash) => _binEntries.TryGetValue(hash, out var p) ? p : null;
    public string? GetBinField(uint hash) => _binFields.TryGetValue(hash, out var p) ? p : null;
    public string? GetBinType(uint hash) => _binTypes.TryGetValue(hash, out var p) ? p : null;
    public string? GetBinHash(uint hash) => _binHashes.TryGetValue(hash, out var p) ? p : null;

    public string FormatBinField(uint hash) => GetBinField(hash) ?? $"0x{hash:x8}";
    public string FormatBinType(uint hash) => GetBinType(hash) ?? $"0x{hash:x8}";
    public string FormatBinEntry(uint hash) => GetBinEntry(hash) ?? $"0x{hash:x8}";
    public string FormatBinHash(uint hash) => GetBinHash(hash) ?? $"0x{hash:x8}";

    public void MergeWadPaths(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path)) continue;
            var norm = path.Replace('\\', '/').Trim();
            _wadPaths.TryAdd(PathHashing.HashWadPath(norm), norm);
        }
    }

    public void SeedKnownBinSymbols()
    {
        foreach (var sym in new[]
        {
            "SkinCharacterDataProperties", "SkinMeshDataProperties", "SkinMeshDataProperties_MaterialOverride",
            "StaticMaterialDef", "StaticMaterialShaderSamplerDef", "StaticMaterialShaderParamDef",
            "StaticMaterialSwitchDef", "StaticMaterialTechniqueDef", "StaticMaterialPassDef",
            "StaticMaterialChildTechniqueDef", "DynamicMaterialDef", "DynamicMaterialTextureSwapDef",
            "skinMeshProperties", "skeleton", "simpleSkin", "texture", "material", "materialOverride",
            "submesh", "initialSubmeshToHide", "submeshesToHide", "submeshShadows",
            "samplerValues", "textureName", "texturePath", "paramValues", "shaderMacros", "name", "value",
            "techniques", "passes", "shader", "blendEnable", "cullEnable",
            "srcColorBlendFactor", "dstColorBlendFactor", "srcAlphaBlendFactor", "dstAlphaBlendFactor",
            "dynamicMaterial", "addressU", "addressV", "addressW",
            "animationGraphData", "mClipDataMap", "mAnimationResourceData", "mAnimationFilePath",
            "skinAudioProperties", "bankUnits", "category", "bankPath", "events", "voiceOver",
            "loadscreen", "image", "championBanner", "iconCircle", "iconSquare", "championSkinName", "championSkinId"
        })
        {
            var h = PathHashing.HashBinFnv1a(sym);
            _binFields.TryAdd(h, sym);
            _binTypes.TryAdd(h, sym);
        }
    }
}

public sealed class HashTableService
{
    private const uint BinaryMagic = 0x544E5652; // "RVNT"

    private static readonly string[] ExpectedFiles =
    {
        "hashes.game.txt.0", "hashes.game.txt.1", "hashes.game.txt.2",
        "hashes.game.txt.3", "hashes.game.txt.4", "hashes.game.txt.5",
        "hashes.game.txt.6", "hashes.game.txt.7", "hashes.game.txt.8",
        "hashes.lcu.txt",
        "hashes.binentries.txt", "hashes.binfields.txt", "hashes.bintypes.txt", "hashes.binhashes.txt"
    };

    private readonly AppSettingsStore _settings;
    private readonly VaultApiClient _api;

    public HashTableService(AppSettingsStore settings, VaultApiClient api)
    {
        _settings = settings;
        _api = api;
    }

    public string ResolveActiveDirectory()
    {
        var primary = _settings.HashDirectory;
        if (HasAnyTextTables(primary)) return primary;

        // Reuse existing CommunityDragon hash tables if present from earlier tools on this machine.
        var legacy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DawnResourceExtractionTool", "hashtable");
        if (HasAnyTextTables(legacy)) return legacy;

        return primary;
    }

    public static bool HasAnyTextTables(string dir) =>
        Directory.Exists(dir) && Directory.EnumerateFiles(dir, "hashes.*", SearchOption.AllDirectories).Any();

    public NameTable LoadBestAvailable(Action<string>? log = null)
    {
        var dir = ResolveActiveDirectory();
        var cachePath = Path.Combine(_settings.HashDirectory, "rv-names.idx");
        if (File.Exists(cachePath))
        {
            try
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var loaded = ReadBinaryIndex(cachePath);
                loaded.SeedKnownBinSymbols();
                log?.Invoke($"已加载本地二进制哈希索引 ({loaded.WadPathCount:N0} 条路径，{loaded.BinSymbolCount:N0} 条 BIN 符号，耗时 {sw.ElapsedMilliseconds} ms)");
                return loaded;
            }
            catch
            {
                // Rebuild from text tables
            }
        }

        if (!Directory.Exists(dir))
            return NameTable.Empty;

        var table = BuildFromTextDirectory(dir, log);
        table.SeedKnownBinSymbols();
        if (table.WadPathCount > 0)
        {
            try
            {
                WriteBinaryIndex(cachePath, table);
            }
            catch
            {
                // Cache write failure is non-fatal
            }
        }
        return table;
    }

    public async Task<NameTable> SyncFromServerOrGitHubAsync(IProgress<string>? progress = null, CancellationToken ct = default)
    {
        Directory.CreateDirectory(_settings.HashDirectory);
        var manifest = await _api.GetHashManifestAsync(ct).ConfigureAwait(false);
        var targets = manifest.Count > 0
            ? manifest.Select(m => m.Name).ToArray()
            : ExpectedFiles;

        int index = 0;
        foreach (var fileName in targets)
        {
            ct.ThrowIfCancellationRequested();
            index++;
            var dest = Path.Combine(_settings.HashDirectory, fileName);
            var existingLen = File.Exists(dest) ? new FileInfo(dest).Length : 0L;
            var remoteMeta = manifest.FirstOrDefault(m => m.Name == fileName);
            if (remoteMeta is not null && remoteMeta.Size > 0 && existingLen == remoteMeta.Size)
            {
                progress?.Report($"[{index}/{targets.Length}] 已是最新: {fileName}");
                continue;
            }

            progress?.Report($"[{index}/{targets.Length}] 正在同步 {fileName}...");
            try
            {
                await _api.DownloadHashFileAsync(fileName, dest, null, ct).ConfigureAwait(false);
            }
            catch
            {
                // Fallback direct download from CommunityDragon/GitHub raw
                await DownloadDirectFallbackAsync(fileName, dest, ct).ConfigureAwait(false);
            }
        }

        progress?.Report("正在构建高速二进制哈希索引...");
        var table = BuildFromTextDirectory(_settings.HashDirectory, msg => progress?.Report(msg));
        WriteBinaryIndex(Path.Combine(_settings.HashDirectory, "rv-names.idx"), table);
        progress?.Report($"哈希索引就绪：{table.WadPathCount:N0} 条路径，{table.BinSymbolCount:N0} 条 BIN 符号");
        return table;
    }

    private static async Task DownloadDirectFallbackAsync(string fileName, string dest, CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("RuneterraVault", "1.0.0"));
        var urls = new[]
        {
            $"https://raw.communitydragon.org/data/hashes/lol/{fileName}",
            $"https://raw.githubusercontent.com/CommunityDragon/Data/master/hashes/lol/{fileName}"
        };
        Exception? last = null;
        foreach (var u in urls)
        {
            try
            {
                using var resp = await http.GetAsync(u, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                resp.EnsureSuccessStatusCode();
                var tmp = dest + ".part";
                await using (var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
                await using (var dst = File.Create(tmp))
                    await src.CopyToAsync(dst, ct).ConfigureAwait(false);
                File.Move(tmp, dest, overwrite: true);
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                last = ex;
            }
        }
        throw last ?? new InvalidOperationException($"无法下载 {fileName}");
    }

    public static NameTable BuildFromTextDirectory(string dir, Action<string>? log = null)
    {
        var wadPaths = new Dictionary<ulong, string>(1_200_000);
        var binEntries = new Dictionary<uint, string>(64_000);
        var binFields = new Dictionary<uint, string>(64_000);
        var binTypes = new Dictionary<uint, string>(16_000);
        var binHashes = new Dictionary<uint, string>(64_000);

        foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
        {
            var name = Path.GetFileName(file).ToLowerInvariant();
            if (name.StartsWith("hashes.game.txt", StringComparison.Ordinal) || name == "hashes.lcu.txt")
            {
                ParseHex64Table(file, wadPaths);
            }
            else if (name == "hashes.binentries.txt")
            {
                ParseHex32Table(file, binEntries);
            }
            else if (name == "hashes.binfields.txt")
            {
                ParseHex32Table(file, binFields);
            }
            else if (name == "hashes.bintypes.txt")
            {
                ParseHex32Table(file, binTypes);
            }
            else if (name == "hashes.binhashes.txt")
            {
                ParseHex32Table(file, binHashes);
            }
        }

        log?.Invoke($"文本哈希表解析完成：{wadPaths.Count:N0} WAD 路径");
        return new NameTable(wadPaths, binEntries, binFields, binTypes, binHashes);
    }

    private static void ParseHex64Table(string filePath, Dictionary<ulong, string> target)
    {
        foreach (var line in File.ReadLines(filePath))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var space = line.IndexOf(' ');
            if (space <= 0 || space >= line.Length - 1) continue;
            if (PathHashing.TryParseHex(line[..space], out var hash))
            {
                var path = line[(space + 1)..].Trim();
                if (path.Length > 0) target.TryAdd(hash, path);
            }
        }
    }

    private static void ParseHex32Table(string filePath, Dictionary<uint, string> target)
    {
        foreach (var line in File.ReadLines(filePath))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var space = line.IndexOf(' ');
            if (space <= 0 || space >= line.Length - 1) continue;
            if (uint.TryParse(line.AsSpan(0, space), System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out var hash))
            {
                var symbol = line[(space + 1)..].Trim();
                if (symbol.Length > 0) target.TryAdd(hash, symbol);
            }
        }
    }

    private static void WriteBinaryIndex(string path, NameTable table)
    {
        // Only persist WAD path hashes into compressed index for ultra-fast load (<150 ms)
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = path + ".tmp";
        using (var fs = File.Create(tmp))
        using (var gz = new GZipStream(fs, CompressionLevel.Fastest))
        using (var bw = new BinaryWriter(gz, Encoding.UTF8))
        {
            bw.Write(BinaryMagic);
            bw.Write(2); // version
            WriteMap64(bw, table._wadPaths);
            WriteMap32(bw, table._binEntries);
            WriteMap32(bw, table._binFields);
            WriteMap32(bw, table._binTypes);
            WriteMap32(bw, table._binHashes);
        }
        File.Move(tmp, path, overwrite: true);
    }

    private static NameTable ReadBinaryIndex(string path)
    {
        using var fs = File.OpenRead(path);
        using var gz = new GZipStream(fs, CompressionMode.Decompress);
        using var br = new BinaryReader(gz, Encoding.UTF8);
        if (br.ReadUInt32() != BinaryMagic || br.ReadInt32() != 2)
            throw new InvalidDataException("Invalid RuneterraVault hash index");

        var wadPaths = ReadMap64(br);
        var binEntries = ReadMap32(br);
        var binFields = ReadMap32(br);
        var binTypes = ReadMap32(br);
        var binHashes = ReadMap32(br);
        return new NameTable(wadPaths, binEntries, binFields, binTypes, binHashes);
    }

    private static void WriteMap64(BinaryWriter bw, Dictionary<ulong, string> map)
    {
        bw.Write(map.Count);
        foreach (var (k, v) in map)
        {
            bw.Write(k);
            bw.Write(v);
        }
    }

    private static Dictionary<ulong, string> ReadMap64(BinaryReader br)
    {
        int count = br.ReadInt32();
        var map = new Dictionary<ulong, string>(count);
        for (int i = 0; i < count; i++)
            map[br.ReadUInt64()] = br.ReadString();
        return map;
    }

    private static void WriteMap32(BinaryWriter bw, Dictionary<uint, string> map)
    {
        bw.Write(map.Count);
        foreach (var (k, v) in map)
        {
            bw.Write(k);
            bw.Write(v);
        }
    }

    private static Dictionary<uint, string> ReadMap32(BinaryReader br)
    {
        int count = br.ReadInt32();
        var map = new Dictionary<uint, string>(count);
        for (int i = 0; i < count; i++)
            map[br.ReadUInt32()] = br.ReadString();
        return map;
    }
}
