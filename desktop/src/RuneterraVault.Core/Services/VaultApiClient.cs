using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RuneterraVault.Core.Services;

public sealed class ServerVersionInfo
{
    [JsonPropertyName("version")] public string Version { get; set; } = "1.0.1";
    [JsonPropertyName("notes")] public string Notes { get; set; } = "";
    [JsonPropertyName("windows")] public string Windows { get; set; } = "";
    [JsonPropertyName("windowsSha256")] public string WindowsSha256 { get; set; } = "";
    [JsonPropertyName("portable")] public string Portable { get; set; } = "";
    [JsonPropertyName("portableSha256")] public string PortableSha256 { get; set; } = "";
    [JsonPropertyName("clientId")] public string ClientId { get; set; } = "";
    [JsonPropertyName("holosOrigin")] public string HolosOrigin { get; set; } = "";
    [JsonPropertyName("maintenance")] public string Maintenance { get; set; } = "";
}

public sealed class RemoteHashFileInfo
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("size")] public long Size { get; set; }
    [JsonPropertyName("sha256")] public string Sha256 { get; set; } = "";
    [JsonPropertyName("updatedAt")] public string UpdatedAt { get; set; } = "";
}

public sealed class RemoteTranscriptRecord
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("champion")] public string Champion { get; set; } = "";
    [JsonPropertyName("skin")] public string Skin { get; set; } = "";
    [JsonPropertyName("locale")] public string Locale { get; set; } = "";
    [JsonPropertyName("eventName")] public string EventName { get; set; } = "";
    [JsonPropertyName("wemId")] public string WemId { get; set; } = "";
    [JsonPropertyName("text")] public string Text { get; set; } = "";
    [JsonPropertyName("language")] public string Language { get; set; } = "";
    [JsonPropertyName("model")] public string Model { get; set; } = "";
    [JsonPropertyName("durationMs")] public long DurationMs { get; set; }
    [JsonPropertyName("shared")] public bool Shared { get; set; }
    [JsonPropertyName("ownerName")] public string OwnerName { get; set; } = "";
    [JsonPropertyName("updatedAt")] public string UpdatedAt { get; set; } = "";
}

public sealed class RemotePresetRecord
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("module")] public string Module { get; set; } = "lol-extractor";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("config")] public JsonElement Config { get; set; }
    [JsonPropertyName("revision")] public ulong Revision { get; set; }
    [JsonPropertyName("updatedAt")] public string UpdatedAt { get; set; } = "";
}

public sealed class RemoteVoiceNoteRecord
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("champion")] public string Champion { get; set; } = "";
    [JsonPropertyName("skin")] public string Skin { get; set; } = "";
    [JsonPropertyName("locale")] public string Locale { get; set; } = "";
    [JsonPropertyName("eventName")] public string EventName { get; set; } = "";
    [JsonPropertyName("wemId")] public string WemId { get; set; } = "";
    [JsonPropertyName("note")] public string Note { get; set; } = "";
    [JsonPropertyName("source")] public string Source { get; set; } = "manual";
    [JsonPropertyName("updatedAt")] public string UpdatedAt { get; set; } = "";
}

public sealed partial class VaultApiClient : IDisposable
{
    public const string CurrentClientVersion = "1.0.1";
    private readonly AppSettingsStore _settings;
    private readonly HttpClient _http;

    public VaultApiClient(AppSettingsStore settings, HttpClient? http = null)
    {
        _settings = settings;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"RuneterraVault/{CurrentClientVersion}");
    }

    public async Task<ServerVersionInfo?> CheckVersionAsync(CancellationToken ct = default)
    {
        foreach (var baseUrl in CandidateBaseUrls())
        {
            try
            {
                var info = await _http.GetFromJsonAsync<ServerVersionInfo>($"{baseUrl}/api/v1/version", ct).ConfigureAwait(false);
                if (info is not null)
                {
                    if (!string.IsNullOrWhiteSpace(info.ClientId) && string.IsNullOrWhiteSpace(_settings.Current.HolosClientId))
                    {
                        _settings.Current.HolosClientId = info.ClientId;
                        if (!string.IsNullOrWhiteSpace(info.HolosOrigin))
                            _settings.Current.HolosOrigin = info.HolosOrigin;
                        _settings.Save();
                    }
                    ActiveBaseUrl = baseUrl;
                    return info;
                }
            }
            catch
            {
                // Try fallback server endpoint
            }
        }
        return null;
    }

    public string ActiveBaseUrl { get; private set; } = "https://runeterravault.lmliheng.work";

    public static bool IsNewerVersion(string remote, string local)
    {
        if (Version.TryParse(remote.TrimStart('v', 'V'), out var r) &&
            Version.TryParse(local.TrimStart('v', 'V'), out var l))
            return r > l;
        return !string.Equals(remote.Trim(), local.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    public async Task<IReadOnlyList<RemoteHashFileInfo>> GetHashManifestAsync(CancellationToken ct = default)
    {
        foreach (var baseUrl in CandidateBaseUrls())
        {
            try
            {
                using var doc = await _http.GetFromJsonAsync<JsonDocument>($"{baseUrl}/api/v1/lol/hashes/manifest", ct).ConfigureAwait(false);
                if (doc is not null && doc.RootElement.TryGetProperty("files", out var filesEl))
                {
                    var list = JsonSerializer.Deserialize<List<RemoteHashFileInfo>>(filesEl.GetRawText()) ?? new();
                    ActiveBaseUrl = baseUrl;
                    return list;
                }
            }
            catch
            {
                // Try next endpoint
            }
        }
        return Array.Empty<RemoteHashFileInfo>();
    }

    public async Task DownloadHashFileAsync(string name, string targetPath, IProgress<long>? bytesProgress = null, CancellationToken ct = default)
    {
        Exception? lastErr = null;
        foreach (var baseUrl in CandidateBaseUrls())
        {
            try
            {
                using var resp = await _http.GetAsync($"{baseUrl}/api/v1/lol/hashes/{Uri.EscapeDataString(name)}",
                    HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                resp.EnsureSuccessStatusCode();
                var dir = Path.GetDirectoryName(targetPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var tmp = targetPath + ".part";
                await using (var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
                await using (var dst = File.Create(tmp))
                {
                    var buf = new byte[64 * 1024];
                    long done = 0;
                    int read;
                    while ((read = await src.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
                    {
                        await dst.WriteAsync(buf.AsMemory(0, read), ct).ConfigureAwait(false);
                        done += read;
                        bytesProgress?.Report(done);
                    }
                }
                File.Move(tmp, targetPath, overwrite: true);
                ActiveBaseUrl = baseUrl;
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                lastErr = ex;
            }
        }
        throw lastErr ?? new InvalidOperationException("无法下载哈希表文件");
    }

    public async Task<IReadOnlyList<RemoteTranscriptRecord>> SearchPublicTranscriptsAsync(string champion, string locale, string query = "", CancellationToken ct = default)
    {
        foreach (var baseUrl in CandidateBaseUrls())
        {
            try
            {
                var url = $"{baseUrl}/api/v1/transcripts/public?champion={Uri.EscapeDataString(champion)}&locale={Uri.EscapeDataString(locale)}&q={Uri.EscapeDataString(query)}";
                using var doc = await _http.GetFromJsonAsync<JsonDocument>(url, ct).ConfigureAwait(false);
                if (doc is not null && doc.RootElement.TryGetProperty("items", out var items))
                    return JsonSerializer.Deserialize<List<RemoteTranscriptRecord>>(items.GetRawText()) ?? new();
            }
            catch
            {
                // fallback
            }
        }
        return Array.Empty<RemoteTranscriptRecord>();
    }

    public async Task<bool> PutTranscriptAsync(RemoteTranscriptRecord record, CancellationToken ct = default)
    {
        var token = _settings.Current.HolosAccessToken;
        if (string.IsNullOrWhiteSpace(token)) return false;

        foreach (var baseUrl in CandidateBaseUrls())
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Put, $"{baseUrl}/api/v1/transcripts/{Uri.EscapeDataString(record.Id)}");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                req.Content = JsonContent.Create(record);
                using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
                if (resp.IsSuccessStatusCode) return true;
            }
            catch
            {
                // try fallback
            }
        }
        return false;
    }

    public async Task<IReadOnlyList<RemotePresetRecord>> ListPresetsAsync(CancellationToken ct = default)
    {
        var token = _settings.Current.HolosAccessToken;
        if (string.IsNullOrWhiteSpace(token)) return Array.Empty<RemotePresetRecord>();

        foreach (var baseUrl in CandidateBaseUrls())
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/api/v1/presets");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) continue;
                using var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken: ct).ConfigureAwait(false);
                if (doc is not null && doc.RootElement.TryGetProperty("items", out var items))
                    return JsonSerializer.Deserialize<List<RemotePresetRecord>>(items.GetRawText()) ?? new();
            }
            catch
            {
                // fallback
            }
        }
        return Array.Empty<RemotePresetRecord>();
    }

    public async Task<bool> PutPresetAsync(string id, string name, object config, CancellationToken ct = default)
    {
        var token = _settings.Current.HolosAccessToken;
        if (string.IsNullOrWhiteSpace(token)) return false;

        foreach (var baseUrl in CandidateBaseUrls())
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Put, $"{baseUrl}/api/v1/presets/{Uri.EscapeDataString(id)}");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                req.Content = JsonContent.Create(new { name, module = "lol-extractor", config });
                using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
                if (resp.IsSuccessStatusCode) return true;
            }
            catch
            {
                // fallback
            }
        }
        return false;
    }

    public async Task<IReadOnlyList<RemoteVoiceNoteRecord>> ListVoiceNotesAsync(string? champion = null, string? locale = null, CancellationToken ct = default)
    {
        var token = _settings.Current.HolosAccessToken;
        if (string.IsNullOrWhiteSpace(token)) return Array.Empty<RemoteVoiceNoteRecord>();

        var qs = $"champion={Uri.EscapeDataString(champion ?? "")}&locale={Uri.EscapeDataString(locale ?? "")}";
        foreach (var baseUrl in CandidateBaseUrls())
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/api/v1/lol/notes?{qs}");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) continue;
                using var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken: ct).ConfigureAwait(false);
                if (doc is not null && doc.RootElement.TryGetProperty("items", out var items))
                    return JsonSerializer.Deserialize<List<RemoteVoiceNoteRecord>>(items.GetRawText()) ?? new();
            }
            catch
            {
                // try fallback
            }
        }
        return Array.Empty<RemoteVoiceNoteRecord>();
    }

    public async Task<bool> UpsertVoiceNotesAsync(IReadOnlyList<RemoteVoiceNoteRecord> notes, CancellationToken ct = default)
    {
        var token = _settings.Current.HolosAccessToken;
        if (string.IsNullOrWhiteSpace(token) || notes.Count == 0) return false;

        foreach (var baseUrl in CandidateBaseUrls())
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Put, $"{baseUrl}/api/v1/lol/notes");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                req.Content = JsonContent.Create(new { items = notes });
                using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
                if (resp.IsSuccessStatusCode) return true;
            }
            catch
            {
                // try fallback
            }
        }
        return false;
    }

    public async Task<bool> DeleteVoiceNoteAsync(string id, CancellationToken ct = default)
    {
        var token = _settings.Current.HolosAccessToken;
        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(id)) return false;

        foreach (var baseUrl in CandidateBaseUrls())
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Delete, $"{baseUrl}/api/v1/lol/notes/{Uri.EscapeDataString(id)}");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
                if (resp.IsSuccessStatusCode || resp.StatusCode == System.Net.HttpStatusCode.NotFound) return true;
            }
            catch
            {
                // fallback
            }
        }
        return false;
    }

    public string ResolveUrl(string relativeOrAbsolute)
    {
        if (relativeOrAbsolute.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            relativeOrAbsolute.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return relativeOrAbsolute;
        return ActiveBaseUrl.TrimEnd('/') + "/" + relativeOrAbsolute.TrimStart('/');
    }

    private IEnumerable<string> CandidateBaseUrls()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var candidates = new[]
        {
            _settings.Current.ServerBaseUrl?.Trim().TrimEnd('/') ?? "",
            _settings.Current.FallbackServerUrl?.Trim().TrimEnd('/') ?? "",
            AppSettings.DefaultProductionServerUrl,
            "http://127.0.0.1:4015",
            "http://127.0.0.1:4014",
        };
        foreach (var url in candidates)
        {
            if (!string.IsNullOrWhiteSpace(url) && seen.Add(url))
                yield return url;
        }
    }

    public void Dispose() => _http.Dispose();
}
