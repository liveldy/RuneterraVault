using System.Collections.Concurrent;
using System.IO;
using System.Windows.Media.Imaging;
using RuneterraVault.Core.Services;

namespace RuneterraVault.Modules.Esports.ViewModels;

/// <summary>
/// Bounded thread-safe frozen BitmapSource cache keyed by URL + decode width.
/// </summary>
public sealed class EsportsImageCache
{
    private readonly VaultApiClient _api;
    private readonly ConcurrentDictionary<string, BitmapSource> _bitmaps = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, bool> _misses = new(StringComparer.Ordinal);

    public EsportsImageCache(VaultApiClient api) => _api = api;

    public async Task<BitmapSource?> GetBitmapAsync(string? url, int decodeWidth = 96, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var key = $"{url}|{decodeWidth}";
        if (_bitmaps.TryGetValue(key, out var cached)) return cached;
        if (_misses.ContainsKey(key)) return null;

        var bytes = await _api.FetchEsportsImageBytesAsync(url, ct).ConfigureAwait(false);
        if (bytes is null || bytes.Length == 0)
        {
            _misses[key] = true;
            return null;
        }

        try
        {
            using var ms = new MemoryStream(bytes);
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            if (decodeWidth > 0) bi.DecodePixelWidth = decodeWidth;
            bi.StreamSource = ms;
            bi.EndInit();
            bi.Freeze();

            if (_bitmaps.Count > 500) _bitmaps.Clear();
            _bitmaps[key] = bi;
            return bi;
        }
        catch
        {
            _misses[key] = true;
            return null;
        }
    }
}
