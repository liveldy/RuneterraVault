using System.Collections.Concurrent;
using System.IO;
using System.Windows.Media.Imaging;
using RuneterraVault.Core.Services;

namespace RuneterraVault.Modules.Tools.Services;

public sealed class ToolsImageCache
{
    private readonly VaultApiClient _api;
    private readonly ConcurrentDictionary<string, BitmapSource> _mem = new(StringComparer.OrdinalIgnoreCase);

    public ToolsImageCache(VaultApiClient api) => _api = api;

    public async Task<BitmapSource?> GetBitmapAsync(string? url, int decodeWidth = 72, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var key = $"{url}|{decodeWidth}";
        if (_mem.TryGetValue(key, out var cached)) return cached;

        var bytes = await _api.FetchEsportsImageBytesAsync(url, ct).ConfigureAwait(false);
        if (bytes is null || bytes.Length == 0) return null;

        try
        {
            using var ms = new MemoryStream(bytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            if (decodeWidth > 0) bmp.DecodePixelWidth = decodeWidth;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            _mem[key] = bmp;
            return bmp;
        }
        catch
        {
            return null;
        }
    }
}
