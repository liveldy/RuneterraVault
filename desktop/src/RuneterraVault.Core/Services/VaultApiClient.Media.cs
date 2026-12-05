using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace RuneterraVault.Core.Services;

public sealed class MediaVideoDto
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("youtube_url")] public string YouTubeUrl { get; set; } = "";
    [JsonPropertyName("title_en")] public string TitleEn { get; set; } = "";
    [JsonPropertyName("title_zh")] public string TitleZh { get; set; } = "";
    [JsonPropertyName("category")] public string Category { get; set; } = "";
    [JsonPropertyName("category_zh")] public string CategoryZh { get; set; } = "";
    [JsonPropertyName("duration_sec")] public int DurationSec { get; set; }
    [JsonPropertyName("published_at")] public string PublishedAt { get; set; } = "";
    [JsonPropertyName("cover_url")] public string CoverUrl { get; set; } = "";
    [JsonPropertyName("max_quality")] public string MaxQuality { get; set; } = "";
    [JsonPropertyName("status")] public string Status { get; set; } = "idle";
    [JsonPropertyName("progress")] public double Progress { get; set; }
    [JsonPropertyName("file_size")] public long FileSize { get; set; }
    [JsonPropertyName("error_message")] public string ErrorMessage { get; set; } = "";
}

public sealed class MediaCatalogResponse
{
    [JsonPropertyName("updated_at")] public string UpdatedAt { get; set; } = "";
    [JsonPropertyName("next_sync_at")] public string NextSyncAt { get; set; } = "";
    [JsonPropertyName("total")] public int Total { get; set; }
    [JsonPropertyName("items")] public List<MediaVideoDto> Items { get; set; } = new();
}

public sealed class MediaPrepareResponse
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("status")] public string Status { get; set; } = "idle";
    [JsonPropertyName("progress")] public double Progress { get; set; }
    [JsonPropertyName("quality")] public string Quality { get; set; } = "";
    [JsonPropertyName("stream_url")] public string StreamUrl { get; set; } = "";
    [JsonPropertyName("file_size")] public long FileSize { get; set; }
    [JsonPropertyName("active_viewers")] public int ActiveViewers { get; set; }
    [JsonPropertyName("message")] public string Message { get; set; } = "";
}

public sealed partial class VaultApiClient
{
    public string ResolveMediaAbsoluteUrl(string pathOrUrl)
    {
        if (string.IsNullOrWhiteSpace(pathOrUrl)) return "";
        if (pathOrUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            pathOrUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return pathOrUrl;
        var baseUrl = string.IsNullOrWhiteSpace(ActiveBaseUrl)
            ? (_settings.Current.ServerBaseUrl?.Trim().TrimEnd('/') ?? "")
            : ActiveBaseUrl.TrimEnd('/');
        if (!pathOrUrl.StartsWith('/')) pathOrUrl = "/" + pathOrUrl;
        return baseUrl + pathOrUrl;
    }

    public Task<MediaCatalogResponse?> GetMediaVideosAsync(bool forceRefresh = false, CancellationToken ct = default)
    {
        var path = forceRefresh ? "/api/v1/media/videos?refresh=1" : "/api/v1/media/videos";
        return GetJsonWithSessionCacheAsync<MediaCatalogResponse>(
            path,
            "media:videos",
            TimeSpan.FromMinutes(10),
            useSessionCache: !forceRefresh,
            ct);
    }

    private async Task<HttpResponseMessage?> SendMediaRequestAsync(
        Func<string, HttpRequestMessage> buildRequest,
        CancellationToken ct)
    {
        foreach (var baseUrl in CandidateBaseUrls())
        {
            try
            {
                using var req = buildRequest(baseUrl);
                var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
                if (resp.IsSuccessStatusCode)
                {
                    ActiveBaseUrl = baseUrl;
                    return resp;
                }
                resp.Dispose();
            }
            catch
            {
                // Try fallback server endpoint
            }
        }
        return null;
    }

    public async Task<MediaPrepareResponse?> PrepareMediaVideoAsync(string id, string clientId, CancellationToken ct = default)
    {
        try
        {
            using var resp = await SendMediaRequestAsync(
                baseUrl =>
                {
                    var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/v1/media/videos/{Uri.EscapeDataString(id)}/prepare");
                    req.Content = JsonContent.Create(new { client_id = clientId });
                    return req;
                }, ct).ConfigureAwait(false);
            if (resp is null) return null;
            return await resp.Content.ReadFromJsonAsync<MediaPrepareResponse>(cancellationToken: ct).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
    }

    public async Task<MediaPrepareResponse?> GetMediaVideoStatusAsync(string id, CancellationToken ct = default)
    {
        try
        {
            using var resp = await SendMediaRequestAsync(
                baseUrl => new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/api/v1/media/videos/{Uri.EscapeDataString(id)}/status"),
                ct).ConfigureAwait(false);
            if (resp is null) return null;
            return await resp.Content.ReadFromJsonAsync<MediaPrepareResponse>(cancellationToken: ct).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
    }

    public async Task SendMediaHeartbeatAsync(string id, string clientId, CancellationToken ct = default)
    {
        try
        {
            using var resp = await SendMediaRequestAsync(
                baseUrl =>
                {
                    var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/v1/media/videos/{Uri.EscapeDataString(id)}/heartbeat");
                    req.Content = JsonContent.Create(new { client_id = clientId });
                    return req;
                }, ct).ConfigureAwait(false);
        }
        catch { }
    }

    public async Task CloseMediaVideoAsync(string id, string clientId)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            using var resp = await SendMediaRequestAsync(
                baseUrl =>
                {
                    var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/v1/media/videos/{Uri.EscapeDataString(id)}/close");
                    req.Content = JsonContent.Create(new { client_id = clientId });
                    return req;
                }, cts.Token).ConfigureAwait(false);
        }
        catch { }
    }

    public async Task<byte[]?> GetMediaCoverBytesAsync(string coverPath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(coverPath)) return null;
        var cacheKey = "media:cov:" + coverPath;
        if (SessionCache.TryGetBytes(cacheKey, out var cached)) return cached;
        try
        {
            using var resp = await SendMediaRequestAsync(
                baseUrl =>
                {
                    var full = coverPath.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                        ? coverPath
                        : baseUrl.TrimEnd('/') + "/" + coverPath.TrimStart('/');
                    return new HttpRequestMessage(HttpMethod.Get, full);
                }, ct).ConfigureAwait(false);
            if (resp is null) return null;
            var bytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            if (bytes.Length > 512)
                SessionCache.StoreBytes(cacheKey, bytes);
            return bytes;
        }
        catch
        {
            return null;
        }
    }
}
