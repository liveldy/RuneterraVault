using System.Collections.Concurrent;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RuneterraVault.Core.Services;

namespace RuneterraVault.Modules.Esports.ViewModels;

/// <summary>
/// Bounded thread-safe frozen BitmapSource cache keyed by URL + target frame,
/// including automatic alpha-bounds upper-torso/face centering for pro player portraits.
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

            if (_bitmaps.Count > 800) _bitmaps.Clear();
            _bitmaps[key] = bi;
            return bi;
        }
        catch
        {
            _misses[key] = true;
            return null;
        }
    }

    /// <summary>
    /// Decodes a player portrait and crops symmetrically around the horizontal center of the
    /// upper torso/head region so off-center transparent PNG cutouts or wide photos align cleanly.
    /// </summary>
    public async Task<BitmapSource?> GetPortraitBitmapAsync(string? url, int targetWidth = 96, int targetHeight = 96, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var key = $"p|{url}|{targetWidth}x{targetHeight}";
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
            var decoder = BitmapDecoder.Create(ms, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
            if (decoder.Frames.Count == 0)
            {
                _misses[key] = true;
                return null;
            }

            BitmapSource src = decoder.Frames[0];
            if (src.Format != PixelFormats.Bgra32)
                src = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);

            int w = src.PixelWidth;
            int h = src.PixelHeight;
            if (w <= 0 || h <= 0)
            {
                _misses[key] = true;
                return null;
            }

            int stride = w * 4;
            var pixels = new byte[stride * h];
            src.CopyPixels(pixels, stride, 0);

            // Detect non-transparent bounding box to eliminate asymmetric horizontal padding on cutouts.
            int minX = w, maxX = -1, minY = h, maxY = -1;
            int step = Math.Max(1, Math.Min(w, h) / 220);
            for (int y = 0; y < h; y += step)
            {
                int row = y * stride;
                for (int x = 0; x < w; x += step)
                {
                    if (pixels[row + x * 4 + 3] > 24)
                    {
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
                }
            }

            BitmapSource result;
            if (maxX > minX && maxY > minY)
            {
                // Compute horizontal center of mass specifically within the upper 38% (head + neck area)
                // so extended arms, jerseys, or trophies lower down do not pull the face left or right.
                int oppH = maxY - minY;
                int headEndY = minY + Math.Max(step, (int)(oppH * 0.38));
                long sumX = 0, countX = 0;
                int headMinX = maxX, headMaxX = minX;
                for (int y = minY; y <= headEndY && y < h; y += step)
                {
                    int row = y * stride;
                    for (int x = minX; x <= maxX && x < w; x += step)
                    {
                        if (pixels[row + x * 4 + 3] > 32)
                        {
                            sumX += x;
                            countX++;
                            if (x < headMinX) headMinX = x;
                            if (x > headMaxX) headMaxX = x;
                        }
                    }
                }

                double centerX = countX > 0
                    ? (0.65 * (sumX / (double)countX) + 0.35 * ((headMinX + headMaxX) * 0.5))
                    : (minX + maxX) * 0.5;

                double targetAspect = targetWidth / (double)Math.Max(1, targetHeight);
                int oppW = Math.Max(1, maxX - minX);
                bool hasTransparentMargins = minX > w * 0.04 || (w - 1 - maxX) > w * 0.04 || minY > h * 0.04;

                double cropH = hasTransparentMargins
                    ? Math.Min(h, Math.Max(oppH * 0.88, oppW * 1.15))
                    : h;
                if (!hasTransparentMargins && w / (double)h > targetAspect * 1.15)
                    cropH = h;
                double cropW = cropH * targetAspect;
                if (cropW > w)
                {
                    cropW = w;
                    cropH = Math.Min(h, cropW / targetAspect);
                }

                int cw = Math.Clamp((int)Math.Round(cropW), 8, w);
                int ch = Math.Clamp((int)Math.Round(cropH), 8, h);
                int cx = Math.Clamp((int)Math.Round(centerX - cw * 0.5), 0, w - cw);
                int topPad = Math.Max(2, (int)(oppH * 0.04));
                int cy = Math.Clamp(minY - topPad, 0, h - ch);

                var cropped = new CroppedBitmap(src, new Int32Rect(cx, cy, cw, ch));
                double scaleX = Math.Min(1.0, (targetWidth * 1.5) / cw);
                result = scaleX < 0.92
                    ? new TransformedBitmap(cropped, new ScaleTransform(scaleX, scaleX))
                    : cropped;
            }
            else
            {
                result = src;
            }

            result.Freeze();
            if (_bitmaps.Count > 800) _bitmaps.Clear();
            _bitmaps[key] = result;
            return result;
        }
        catch
        {
            // Fallback gracefully to uncropped decoder
            return await GetBitmapAsync(url, Math.Max(targetWidth, targetHeight), ct).ConfigureAwait(false);
        }
    }

    public void Clear()
    {
        _bitmaps.Clear();
        _misses.Clear();
    }
}
