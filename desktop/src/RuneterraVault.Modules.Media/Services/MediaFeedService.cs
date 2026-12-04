using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using RuneterraVault.Core.Services;
using YoutubeExplode;
using YoutubeExplode.Common;
using YoutubeExplode.Videos;
using YoutubeExplode.Videos.Streams;

namespace RuneterraVault.Modules.Media.Services;

public sealed class MediaFeedService
{
    private readonly VaultApiClient _api;
    private readonly YoutubeClient _ytClient;

    private static readonly Regex YtIdRegex = new(@"(?:v=|youtu\.be/|shorts/|embed/)([A-Za-z0-9_-]{11})", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex BvRegex = new(@"(BV[0-9A-Za-z]{10})", RegexOptions.Compiled);
    private static readonly Regex BiliUidRegex = new(@"space\.bilibili\.com/(\d+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public MediaFeedService(VaultApiClient api)
    {
        _api = api;
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = System.Net.DecompressionMethods.All
        };
        var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(18) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/130.0.0.0 Safari/537.36");
        _ytClient = new YoutubeClient(http);
    }

    public Func<string, string, CancellationToken, Task<List<MediaVideoEntry>>>? ChromiumBilibiliExtractor { get; set; }

    public static string InferPlatform(string urlOrInput)
    {
        var low = (urlOrInput ?? "").Trim().ToLowerInvariant();
        if (low.Contains("youtube.com") || low.Contains("youtu.be") || low.StartsWith('@'))
            return "youtube";
        if (low.Contains("bilibili.com") || low.Contains("b23.tv") || Regex.IsMatch(low, @"^(bv[0-9a-z]{10}|\d{5,})$"))
            return "bilibili";
        return "custom";
    }

    public async Task<List<MediaVideoEntry>> FetchFeedAsync(MediaSourceDescriptor src, bool forceRefresh, CancellationToken ct)
    {
        var plat = string.IsNullOrWhiteSpace(src.Platform) ? InferPlatform(src.FeedUrl) : src.Platform.ToLowerInvariant();
        if (plat == "bilibili")
            return await FetchBilibiliFeedAsync(src, forceRefresh, ct).ConfigureAwait(false);
        if (plat == "youtube")
            return await FetchYouTubeFeedAsync(src, forceRefresh, ct).ConfigureAwait(false);

        // Custom third-party or direct video link
        if (!string.IsNullOrWhiteSpace(src.FeedUrl))
        {
            var single = await ResolveSingleUrlAsync(src.FeedUrl, src.Name, ct).ConfigureAwait(false);
            if (single is not null) return [single];
        }
        return [];
    }

    private async Task<List<MediaVideoEntry>> FetchYouTubeFeedAsync(MediaSourceDescriptor src, bool forceRefresh, CancellationToken ct)
    {
        // 1. Server Atom RSS feed (ultra fast, unblocked on server, cached 30m)
        var serverFeed = await _api.GetMediaFeedAsync(src.Id, src.FeedUrl, "youtube", src.Keyword, forceRefresh, ct).ConfigureAwait(false);
        if (serverFeed is not null && serverFeed.Items.Count > 0)
            return serverFeed.Items;

        // 2. Fallback: Desktop YoutubeExplode direct handle/channel resolution
        var items = new List<MediaVideoEntry>();
        try
        {
            var target = src.FeedUrl.Trim();
            if (target.StartsWith('@'))
                target = "https://www.youtube.com/" + target;

            if (YtIdRegex.IsMatch(target) && !target.Contains("/@") && !target.Contains("/channel/"))
            {
                var vid = await _ytClient.Videos.GetAsync(target, ct).ConfigureAwait(false);
                items.Add(new MediaVideoEntry
                {
                    Id = vid.Id.Value,
                    Title = vid.Title,
                    Description = vid.Description,
                    Platform = "youtube",
                    SourceId = src.Id,
                    SourceName = src.Name,
                    Author = vid.Author.ChannelTitle,
                    PublishedAt = vid.UploadDate.ToString("yyyy-MM-dd"),
                    DurationText = vid.Duration?.ToString(@"mm\:ss") ?? "",
                    ThumbnailUrl = vid.Thumbnails.GetWithHighestResolution()?.Url ?? $"https://i.ytimg.com/vi/{vid.Id.Value}/hqdefault.jpg",
                    WatchUrl = vid.Url,
                    EmbedUrl = $"https://www.youtube-nocookie.com/embed/{vid.Id.Value}?autoplay=1&rel=0"
                });
                return items;
            }

            YoutubeExplode.Channels.Channel channel;
            if (!string.IsNullOrWhiteSpace(src.ChannelId))
                channel = await _ytClient.Channels.GetAsync(src.ChannelId, ct).ConfigureAwait(false);
            else if (target.Contains("/@"))
            {
                var handle = target.Split("/@", 2)[1].Split('/', '?')[0];
                channel = await _ytClient.Channels.GetByHandleAsync("@" + handle, ct).ConfigureAwait(false);
            }
            else
            {
                return items;
            }

            await foreach (var v in _ytClient.Channels.GetUploadsAsync(channel.Id, ct).ConfigureAwait(false))
            {
                if (!string.IsNullOrWhiteSpace(src.Keyword) &&
                    !v.Title.Contains(src.Keyword, StringComparison.OrdinalIgnoreCase))
                    continue;
                items.Add(new MediaVideoEntry
                {
                    Id = v.Id.Value,
                    Title = v.Title,
                    Platform = "youtube",
                    SourceId = src.Id,
                    SourceName = src.Name,
                    Author = v.Author.ChannelTitle,
                    DurationText = v.Duration?.ToString(@"mm\:ss") ?? "",
                    ThumbnailUrl = v.Thumbnails.GetWithHighestResolution()?.Url ?? $"https://i.ytimg.com/vi/{v.Id.Value}/hqdefault.jpg",
                    WatchUrl = v.Url,
                    EmbedUrl = $"https://www.youtube-nocookie.com/embed/{v.Id.Value}?autoplay=1&rel=0"
                });
                if (items.Count >= 24) break;
            }
        }
        catch
        {
            // Swallow gracefully when firewalled
        }
        return items;
    }

    private async Task<List<MediaVideoEntry>> FetchBilibiliFeedAsync(MediaSourceDescriptor src, bool forceRefresh, CancellationToken ct)
    {
        var list = new List<MediaVideoEntry>();

        // 1. Desktop real Chromium WebView2 session (anti-bot immune on user's residential IP)
        if (ChromiumBilibiliExtractor is not null)
        {
            try
            {
                var uid = src.Uid;
                if (string.IsNullOrWhiteSpace(uid))
                {
                    var m = BiliUidRegex.Match(src.FeedUrl);
                    uid = m.Success ? m.Groups[1].Value : (Regex.IsMatch(src.FeedUrl.Trim(), @"^\d{4,}$") ? src.FeedUrl.Trim() : "");
                }
                if (!string.IsNullOrWhiteSpace(uid))
                {
                    var targetPage = string.IsNullOrWhiteSpace(src.Keyword)
                        ? $"https://space.bilibili.com/{uid}/upload/video"
                        : $"https://space.bilibili.com/{uid}/search/video?keyword={Uri.EscapeDataString(src.Keyword)}";
                    var extracted = await ChromiumBilibiliExtractor(targetPage, src.Keyword ?? "", ct).ConfigureAwait(false);
                    foreach (var v in extracted)
                    {
                        v.SourceId = src.Id;
                        v.SourceName = src.Name;
                        list.Add(v);
                    }
                    if (list.Count > 0)
                        return list;
                }
            }
            catch
            {
                // Fall back to Go server index cleanly
            }
        }

        // 2. Fallback to Go server Bilibili index
        var serverFeed = await _api.GetMediaFeedAsync(src.Id, src.FeedUrl, "bilibili", src.Keyword, forceRefresh, ct).ConfigureAwait(false);
        if (serverFeed is not null && serverFeed.Items.Count > 0)
            return serverFeed.Items;

        return list;
    }

    public async Task<MediaVideoEntry?> ResolveSingleUrlAsync(string rawInput, string sourceLabel, CancellationToken ct)
    {
        var input = (rawInput ?? "").Trim();
        if (string.IsNullOrWhiteSpace(input)) return null;

        if (!input.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            if (BvRegex.IsMatch(input))
                input = "https://www.bilibili.com/video/" + BvRegex.Match(input).Groups[1].Value;
            else if (Regex.IsMatch(input, @"^\d{5,}$"))
                input = "https://space.bilibili.com/" + input;
            else if (input.StartsWith('@'))
                input = "https://www.youtube.com/" + input;
            else
                input = "https://" + input;
        }

        var plat = InferPlatform(input);
        if (plat == "bilibili" && BvRegex.Match(input) is { Success: true } bm)
        {
            var bvid = bm.Groups[1].Value;
            return new MediaVideoEntry
            {
                Id = bvid,
                Title = $"哔哩哔哩视频 · {bvid}",
                Platform = "bilibili",
                SourceId = "quick",
                SourceName = string.IsNullOrWhiteSpace(sourceLabel) ? "直连解析" : sourceLabel,
                Author = "Bilibili",
                WatchUrl = $"https://www.bilibili.com/video/{bvid}",
                EmbedUrl = $"https://player.bilibili.com/player.html?bvid={bvid}&autoplay=1&high_quality=1&danmaku=0"
            };
        }

        if (plat == "youtube" && YtIdRegex.Match(input) is { Success: true } ym)
        {
            var vidId = ym.Groups[1].Value;
            try
            {
                var info = await _ytClient.Videos.GetAsync(vidId, ct).ConfigureAwait(false);
                return new MediaVideoEntry
                {
                    Id = vidId,
                    Title = info.Title,
                    Description = info.Description,
                    Platform = "youtube",
                    SourceId = "quick",
                    SourceName = string.IsNullOrWhiteSpace(sourceLabel) ? "YouTube 直连解析" : sourceLabel,
                    Author = info.Author.ChannelTitle,
                    PublishedAt = info.UploadDate.ToString("yyyy-MM-dd"),
                    DurationText = info.Duration?.ToString(@"mm\:ss") ?? "",
                    ThumbnailUrl = info.Thumbnails.GetWithHighestResolution()?.Url ?? $"https://i.ytimg.com/vi/{vidId}/hqdefault.jpg",
                    WatchUrl = info.Url,
                    EmbedUrl = $"https://www.youtube-nocookie.com/embed/{vidId}?autoplay=1&rel=0"
                };
            }
            catch
            {
                return new MediaVideoEntry
                {
                    Id = vidId,
                    Title = $"YouTube 视频 · {vidId}",
                    Platform = "youtube",
                    SourceId = "quick",
                    SourceName = "YouTube",
                    ThumbnailUrl = $"https://i.ytimg.com/vi/{vidId}/hqdefault.jpg",
                    WatchUrl = $"https://www.youtube.com/watch?v={vidId}",
                    EmbedUrl = $"https://www.youtube-nocookie.com/embed/{vidId}?autoplay=1&rel=0"
                };
            }
        }

        return new MediaVideoEntry
        {
            Id = Guid.NewGuid().ToString("N")[..10],
            Title = string.IsNullOrWhiteSpace(sourceLabel) ? input : sourceLabel,
            Platform = plat,
            SourceId = "custom",
            SourceName = string.IsNullOrWhiteSpace(sourceLabel) ? "自定义媒体页" : sourceLabel,
            WatchUrl = input,
            EmbedUrl = input
        };
    }

    public async Task<string?> TryGetDirectYoutubeStreamUrlAsync(string watchOrId, CancellationToken ct)
    {
        try
        {
            var manifest = await _ytClient.Videos.Streams.GetManifestAsync(watchOrId, ct).ConfigureAwait(false);
            var muxed = manifest.GetMuxedStreams().Where(s => s.Container == Container.Mp4).GetWithHighestVideoQuality()
                        ?? manifest.GetMuxedStreams().TryGetWithHighestVideoQuality();
            return muxed?.Url;
        }
        catch
        {
            return null;
        }
    }

    public static List<MediaVideoEntry> ParseBilibiliExtractedJson(string json)
    {
        var outList = new List<MediaVideoEntry>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return outList;
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                var bvid = el.TryGetProperty("bvid", out var bProp) ? bProp.GetString() ?? "" : "";
                var title = el.TryGetProperty("title", out var tProp) ? tProp.GetString() ?? "" : "";
                if (string.IsNullOrWhiteSpace(bvid) || string.IsNullOrWhiteSpace(title)) continue;
                var pic = el.TryGetProperty("pic", out var pProp) ? pProp.GetString() ?? "" : "";
                if (pic.StartsWith("//")) pic = "https:" + pic;
                var dur = el.TryGetProperty("duration", out var dProp) ? dProp.GetString() ?? "" : "";
                var pub = el.TryGetProperty("pubdate", out var pbProp) ? pbProp.GetString() ?? "" : "";
                var author = el.TryGetProperty("author", out var aProp) ? aProp.GetString() ?? "" : "";

                outList.Add(new MediaVideoEntry
                {
                    Id = bvid,
                    Title = title.Trim(),
                    Platform = "bilibili",
                    Author = author,
                    DurationText = dur,
                    PublishedAt = pub,
                    ThumbnailUrl = string.IsNullOrWhiteSpace(pic) ? "" : $"/api/v1/media/img?u={Uri.EscapeDataString(pic)}",
                    WatchUrl = $"https://www.bilibili.com/video/{bvid}",
                    EmbedUrl = $"https://player.bilibili.com/player.html?bvid={bvid}&autoplay=1&high_quality=1&danmaku=0"
                });
            }
        }
        catch { }
        return outList;
    }
}
