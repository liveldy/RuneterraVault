using LeagueToolkit.IO.WadFile;

namespace RuneterraVault.Core.LoL;

public sealed record WadEntryItem(
    ulong Hash,
    string? Path,
    long UncompressedSize,
    int CompressedSize,
    string StorageType,
    bool IsRedirection)
{
    public bool IsNamed => !string.IsNullOrEmpty(Path);
    public string DisplayName => IsNamed ? System.IO.Path.GetFileName(Path!) : $"{PathHashing.ToHex(Hash)}.bin";

    public string Extension
    {
        get
        {
            if (IsNamed)
            {
                var ext = System.IO.Path.GetExtension(Path!);
                if (ext.Length > 1) return ext[1..].ToLowerInvariant();
            }
            return "";
        }
    }

    public string Category => Extension switch
    {
        "tex" or "dds" or "png" or "jpg" or "jpeg" or "tga" or "svg" => "贴图图像",
        "skn" or "skl" or "anm" or "scb" or "sco" or "mapgeo" or "wgeo" => "3D 模型与动作",
        "bnk" or "wpk" or "wem" or "wav" or "ogg" or "mp3" => "音频语音",
        "bin" => "BIN 属性数据",
        "json" or "txt" or "xml" or "ini" or "cfg" or "lua" or "stringtable" => "文本与配置",
        _ => "其他资源"
    };
}

public sealed record WadSummaryItem(
    string FullPath,
    string RelativePath,
    string FileName,
    long FileSize,
    int EntryCount,
    bool IsClientPlugin)
{
    public string SizeLabel => FormatBytes(FileSize);

    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        if (bytes < 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024.0):F1} MB";
        return $"{bytes / (1024.0 * 1024.0 * 1024.0):F2} GB";
    }
}

/// <summary>Strictly read-only WAD mount wrapper guaranteeing zero mutation of LoL game files.</summary>
public sealed class ReadOnlyWadArchive : IDisposable
{
    private readonly FileStream _stream;
    private readonly Wad _wad;
    private bool _disposed;

    private ReadOnlyWadArchive(string filePath, FileStream stream, Wad wad)
    {
        FilePath = filePath;
        _stream = stream;
        _wad = wad;
    }

    public string FilePath { get; }
    public int EntryCount => _wad.Entries.Count;

    public static ReadOnlyWadArchive Open(string filePath)
    {
        // Strictly FileAccess.Read + FileShare.ReadWrite so game files are never modified or locked.
        var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        try
        {
            var wad = Wad.Mount(fs, false);
            return new ReadOnlyWadArchive(filePath, fs, wad);
        }
        catch
        {
            fs.Dispose();
            throw;
        }
    }

    public IEnumerable<WadEntryItem> ReadEntries(NameTable? names = null)
    {
        names ??= NameTable.Empty;
        foreach (var (hash, entry) in _wad.Entries)
        {
            var path = names.GetWadPath(hash);
            yield return new WadEntryItem(
                hash,
                path,
                entry.UncompressedSize,
                entry.CompressedSize,
                entry.Type.ToString(),
                entry.Type == WadEntryType.FileRedirection);
        }
    }

    public bool TryGetBytes(ulong hash, out byte[] data)
    {
        if (!_wad.Entries.TryGetValue(hash, out var entry))
        {
            data = Array.Empty<byte>();
            return false;
        }
        using var stream = entry.GetDataHandle().GetDecompressedStream();
        using var ms = new MemoryStream((int)Math.Clamp(entry.UncompressedSize, 0, int.MaxValue));
        stream.CopyTo(ms);
        data = ms.ToArray();
        return true;
    }

    public bool TryGetBytesByPath(string logicalPath, out byte[] data) =>
        TryGetBytes(PathHashing.HashWadPath(logicalPath), out data);

    public byte[] ReadBytes(ulong hash)
    {
        if (!TryGetBytes(hash, out var data))
            throw new KeyNotFoundException($"WAD 中不存在哈希 {PathHashing.ToHex(hash)}");
        return data;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _wad.Dispose();
        _stream.Dispose();
    }
}

public static class WadScanner
{
    public static (string GameDataDir, string? ClientPluginsDir) ResolveInstallDirectories(string inputPath)
    {
        var path = inputPath.Trim().TrimEnd('\\', '/');
        if (!Directory.Exists(path))
            throw new DirectoryNotFoundException($"找不到目录: {inputPath}");

        // Check if user passed install root (containing Game\DATA), Game\DATA, or Game\DATA\FINAL
        string gameData = path;
        string? installRoot = null;

        if (Directory.Exists(Path.Combine(path, "Game", "DATA")))
        {
            installRoot = path;
            gameData = Path.Combine(path, "Game", "DATA");
        }
        else if (string.Equals(Path.GetFileName(path), "FINAL", StringComparison.OrdinalIgnoreCase))
        {
            var dataDir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dataDir))
            {
                gameData = dataDir;
                var gameDir = Path.GetDirectoryName(dataDir);
                installRoot = string.IsNullOrEmpty(gameDir) ? null : Path.GetDirectoryName(gameDir);
            }
        }
        else if (string.Equals(Path.GetFileName(path), "DATA", StringComparison.OrdinalIgnoreCase))
        {
            var gameDir = Path.GetDirectoryName(path);
            installRoot = string.IsNullOrEmpty(gameDir) ? null : Path.GetDirectoryName(gameDir);
        }

        string? plugins = null;
        if (!string.IsNullOrEmpty(installRoot))
        {
            var candidate = Path.Combine(installRoot, "LeagueClient", "Plugins");
            if (Directory.Exists(candidate)) plugins = candidate;
        }

        return (gameData, plugins);
    }

    public static IReadOnlyList<WadSummaryItem> ScanWads(string inputPath, bool includeClientPlugins = false)
    {
        var (gameData, clientPlugins) = ResolveInstallDirectories(inputPath);
        var list = new List<WadSummaryItem>();

        foreach (var wadPath in Directory.EnumerateFiles(gameData, "*.wad.client", SearchOption.AllDirectories)
                     .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            list.Add(Summarize(gameData, wadPath, isClient: false));
        }

        if (includeClientPlugins && !string.IsNullOrEmpty(clientPlugins))
        {
            foreach (var wadPath in Directory.EnumerateFiles(clientPlugins, "*.wad", SearchOption.AllDirectories)
                         .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                list.Add(Summarize(clientPlugins, wadPath, isClient: true));
            }
        }

        return list;
    }

    private static WadSummaryItem Summarize(string root, string wadPath, bool isClient)
    {
        var info = new FileInfo(wadPath);
        int count = 0;
        try
        {
            using var archive = ReadOnlyWadArchive.Open(wadPath);
            count = archive.EntryCount;
        }
        catch
        {
            // Keep entry in list even if header read fails
        }
        var rel = Path.GetRelativePath(root, wadPath).Replace('\\', '/');
        if (isClient) rel = "LeagueClient/" + rel;
        return new WadSummaryItem(wadPath, rel, Path.GetFileName(wadPath), info.Length, count, isClient);
    }

    public static string SafeCombineUnderRoot(string rootDir, string relativePath)
    {
        var fullRoot = Path.GetFullPath(rootDir);
        var segments = relativePath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        var safeSegments = segments.Select(SanitizeSegment).Where(s => s.Length > 0).ToArray();
        var combined = safeSegments.Length == 0
            ? fullRoot
            : Path.GetFullPath(Path.Combine(new[] { fullRoot }.Concat(safeSegments).ToArray()));

        if (!combined.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("导出路径越界被拒绝");
        return combined;
    }

    public static string SanitizeSegment(string segment)
    {
        if (segment is "." or "..") return "_";
        var invalid = Path.GetInvalidFileNameChars();
        var chars = segment.Select(c => invalid.Contains(c) ? '_' : c).ToArray();
        return new string(chars).Trim();
    }
}
