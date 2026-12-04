using System.Text.Json.Serialization;

namespace RuneterraVault.Core.Services;

public sealed class MediaSourceDescriptor
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("platform")] public string Platform { get; set; } = "youtube";
    [JsonPropertyName("game")] public string Game { get; set; } = "all";
    [JsonPropertyName("channel_id")] public string ChannelId { get; set; } = "";
    [JsonPropertyName("uid")] public string Uid { get; set; } = "";
    [JsonPropertyName("keyword")] public string Keyword { get; set; } = "";
    [JsonPropertyName("feed_url")] public string FeedUrl { get; set; } = "";
    [JsonPropertyName("is_official")] public bool IsOfficial { get; set; }
}

public sealed class MediaSourcesResponse
{
    [JsonPropertyName("updated_at")] public string UpdatedAt { get; set; } = "";
    [JsonPropertyName("items")] public List<MediaSourceDescriptor> Items { get; set; } = new();
}

public sealed class MediaVideoEntry
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("platform")] public string Platform { get; set; } = "";
    [JsonPropertyName("source_id")] public string SourceId { get; set; } = "";
    [JsonPropertyName("source_name")] public string SourceName { get; set; } = "";
    [JsonPropertyName("author")] public string Author { get; set; } = "";
    [JsonPropertyName("published_at")] public string PublishedAt { get; set; } = "";
    [JsonPropertyName("duration_text")] public string DurationText { get; set; } = "";
    [JsonPropertyName("view_count")] public string ViewCount { get; set; } = "";
    [JsonPropertyName("thumbnail_url")] public string ThumbnailUrl { get; set; } = "";
    [JsonPropertyName("watch_url")] public string WatchUrl { get; set; } = "";
    [JsonPropertyName("embed_url")] public string EmbedUrl { get; set; } = "";
}

public sealed class MediaFeedResponse
{
    [JsonPropertyName("source")] public MediaSourceDescriptor Source { get; set; } = new();
    [JsonPropertyName("updated_at")] public string UpdatedAt { get; set; } = "";
    [JsonPropertyName("data_source")] public string DataSource { get; set; } = "";
    [JsonPropertyName("requires_client_engine")] public bool RequiresClientEngine { get; set; }
    [JsonPropertyName("notice")] public string Notice { get; set; } = "";
    [JsonPropertyName("items")] public List<MediaVideoEntry> Items { get; set; } = new();
}

public sealed partial class VaultApiClient
{
    public async Task<MediaSourcesResponse?> GetMediaSourcesAsync(CancellationToken ct = default)
    {
        return await GetJsonWithSessionCacheAsync<MediaSourcesResponse>(
            "/api/v1/media/sources",
            "media:sources",
            TimeSpan.FromSeconds(25),
            useSessionCache: true,
            ct).ConfigureAwait(false);
    }

    public async Task<MediaFeedResponse?> GetMediaFeedAsync(
        string? sourceId,
        string? url,
        string? platform,
        string? keyword,
        bool forceRefresh = false,
        CancellationToken ct = default)
    {
        var qs = $"source_id={Uri.EscapeDataString(sourceId ?? "")}" +
                 $"&url={Uri.EscapeDataString(url ?? "")}" +
                 $"&platform={Uri.EscapeDataString(platform ?? "")}" +
                 $"&keyword={Uri.EscapeDataString(keyword ?? "")}";
        var key = $"media:feed:{sourceId}:{platform}:{url}:{keyword}".ToLowerInvariant();
        return await GetJsonWithSessionCacheAsync<MediaFeedResponse>(
            $"/api/v1/media/feed?{qs}",
            key,
            TimeSpan.FromSeconds(30),
            useSessionCache: !forceRefresh,
            ct).ConfigureAwait(false);
    }
}
