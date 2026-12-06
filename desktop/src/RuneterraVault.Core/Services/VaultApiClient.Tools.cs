using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace RuneterraVault.Core.Services;

public sealed class ToolDescriptorDto
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("englishName")] public string EnglishName { get; set; } = "";
    [JsonPropertyName("subtitle")] public string Subtitle { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("badge")] public string Badge { get; set; } = "";
    [JsonPropertyName("iconKey")] public string IconKey { get; set; } = "";
    [JsonPropertyName("iconUrl")] public string IconUrl { get; set; } = "";
    [JsonPropertyName("desktopOnly")] public bool DesktopOnly { get; set; }
    [JsonPropertyName("tags")] public List<string> Tags { get; set; } = new();
    [JsonPropertyName("safeNotice")] public string SafeNotice { get; set; } = "";
}

public sealed class AuthMeResponse
{
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("sub")] public string Sub { get; set; } = "";
    [JsonPropertyName("username")] public string Username { get; set; } = "";
    [JsonPropertyName("isAdmin")] public bool IsAdmin { get; set; }
    [JsonPropertyName("role")] public string Role { get; set; } = "";
}

public sealed class QuoteChampionDto
{
    [JsonPropertyName("championId")] public string ChampionId { get; set; } = "";
    [JsonPropertyName("alias")] public string Alias { get; set; } = "";
    [JsonPropertyName("nameZh")] public string NameZh { get; set; } = "";
    [JsonPropertyName("iconUrl")] public string IconUrl { get; set; } = "";
    [JsonPropertyName("chooseAudio")] public string ChooseAudio { get; set; } = "";
    [JsonPropertyName("banAudio")] public string BanAudio { get; set; } = "";
}

public sealed class ChampionQuoteDto
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("championId")] public string ChampionId { get; set; } = "";
    [JsonPropertyName("championAlias")] public string ChampionAlias { get; set; } = "";
    [JsonPropertyName("championName")] public string ChampionName { get; set; } = "";
    [JsonPropertyName("category")] public string Category { get; set; } = "选人语音";
    [JsonPropertyName("text")] public string Text { get; set; } = "";
    [JsonPropertyName("iconUrl")] public string IconUrl { get; set; } = "";
    [JsonPropertyName("audioKind")] public string AudioKind { get; set; } = "choose";
    [JsonPropertyName("audioPath")] public string AudioPath { get; set; } = "";
    [JsonPropertyName("updatedBy")] public string UpdatedBy { get; set; } = "";
    [JsonPropertyName("updatedAt")] public string UpdatedAt { get; set; } = "";
}

public sealed class QuotesListResponse
{
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("canEdit")] public bool CanEdit { get; set; }
    [JsonPropertyName("items")] public List<ChampionQuoteDto> Items { get; set; } = new();
    [JsonPropertyName("champions")] public List<QuoteChampionDto> Champions { get; set; } = new();
}

public sealed class QuoteSaveResponse
{
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("message")] public string Message { get; set; } = "";
    [JsonPropertyName("item")] public ChampionQuoteDto? Item { get; set; }
}

public sealed class PetActionDto
{
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("labelZh")] public string LabelZh { get; set; } = "";
    [JsonPropertyName("matchHint")] public string MatchHint { get; set; } = "";
}

public sealed class PetDescriptorDto
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("petId")] public string PetId { get; set; } = "";
    [JsonPropertyName("alias")] public string Alias { get; set; } = "";
    [JsonPropertyName("nameZh")] public string NameZh { get; set; } = "";
    [JsonPropertyName("englishName")] public string EnglishName { get; set; } = "";
    [JsonPropertyName("iconUrl")] public string IconUrl { get; set; } = "";
    [JsonPropertyName("modelUrl")] public string ModelUrl { get; set; } = "";
    [JsonPropertyName("source")] public string Source { get; set; } = "";
    [JsonPropertyName("actions")] public List<PetActionDto> Actions { get; set; } = new();
}

public sealed class PetsCatalogResponse
{
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("pets")] public List<PetDescriptorDto> Pets { get; set; } = new();
}

public sealed class ToolsListResponse
{
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("tools")] public List<ToolDescriptorDto> Tools { get; set; } = new();
}

public sealed class MixerActInfo
{
    [JsonPropertyName("act")] public string Act { get; set; } = "Act1";
    [JsonPropertyName("labelZh")] public string LabelZh { get; set; } = "";
    [JsonPropertyName("bpm")] public int Bpm { get; set; } = 94;
    [JsonPropertyName("key")] public string Key { get; set; } = "A minor";
    [JsonPropertyName("loopSeconds")] public double LoopSeconds { get; set; } = 81.702;
    [JsonPropertyName("loopBars")] public int LoopBars { get; set; } = 32;
}

public sealed class MixerBandSummary
{
    [JsonPropertyName("bandKey")] public string BandKey { get; set; } = "";
    [JsonPropertyName("traitNameZh")] public string TraitNameZh { get; set; } = "";
    [JsonPropertyName("traitIconUrl")] public string TraitIconUrl { get; set; } = "";
    [JsonPropertyName("genreZh")] public string GenreZh { get; set; } = "";
    [JsonPropertyName("accentHex")] public string AccentHex { get; set; } = "#22D3EE";
    [JsonPropertyName("tierSteps")] public string TierSteps { get; set; } = "";
}

public sealed class StemVariantDto
{
    [JsonPropertyName("band")] public string Band { get; set; } = "";
    [JsonPropertyName("layer")] public string Layer { get; set; } = "";
    [JsonPropertyName("act")] public string Act { get; set; } = "Act1";
    [JsonPropertyName("phase")] public string Phase { get; set; } = "Battle";
    [JsonPropertyName("tier")] public string Tier { get; set; } = "Bronze";
    [JsonPropertyName("file")] public string File { get; set; } = "";
    [JsonPropertyName("audioPath")] public string AudioPath { get; set; } = "";
    [JsonPropertyName("bpm")] public int Bpm { get; set; } = 94;
    [JsonPropertyName("loopSeconds")] public double LoopSeconds { get; set; } = 81.702;
    [JsonPropertyName("loopBars")] public int LoopBars { get; set; } = 32;
}

public sealed class MixerUnitTrackDto
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("championId")] public string ChampionId { get; set; } = "";
    [JsonPropertyName("championName")] public string ChampionName { get; set; } = "";
    [JsonPropertyName("bandKey")] public string BandKey { get; set; } = "";
    [JsonPropertyName("traitNameZh")] public string TraitNameZh { get; set; } = "";
    [JsonPropertyName("traitIconUrl")] public string TraitIconUrl { get; set; } = "";
    [JsonPropertyName("championIcon")] public string ChampionIcon { get; set; } = "";
    [JsonPropertyName("layerRole")] public string LayerRole { get; set; } = "";
    [JsonPropertyName("layerLabelZh")] public string LayerLabelZh { get; set; } = "";
    [JsonPropertyName("instrumentZh")] public string InstrumentZh { get; set; } = "";
    [JsonPropertyName("defaultTier")] public string DefaultTier { get; set; } = "铜";
    [JsonPropertyName("accentHex")] public string AccentHex { get; set; } = "#38BDF8";
    [JsonPropertyName("defaultActive")] public bool DefaultActive { get; set; }
    [JsonPropertyName("pitchMode")] public string PitchMode { get; set; } = "pentatonic";
    [JsonPropertyName("stems")] public List<StemVariantDto> Stems { get; set; } = new();
}

public sealed class MixerPresetDto
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("subtitle")] public string Subtitle { get; set; } = "";
    [JsonPropertyName("trackIds")] public List<string> TrackIds { get; set; } = new();
    [JsonPropertyName("act")] public string Act { get; set; } = "Act1";
    [JsonPropertyName("phase")] public string Phase { get; set; } = "Battle";
    [JsonPropertyName("tier")] public string Tier { get; set; } = "Bronze";
}

public sealed class MixerCatalogResponse
{
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("season")] public string Season { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("stemBaseUrl")] public string StemBaseUrl { get; set; } = "";
    [JsonPropertyName("actMeta")] public Dictionary<string, MixerActInfo> ActMeta { get; set; } = new();
    [JsonPropertyName("bands")] public List<MixerBandSummary> Bands { get; set; } = new();
    [JsonPropertyName("tracks")] public List<MixerUnitTrackDto> Tracks { get; set; } = new();
    [JsonPropertyName("presets")] public List<MixerPresetDto> Presets { get; set; } = new();
    [JsonPropertyName("totalStems")] public int TotalStems { get; set; }
}

public sealed class ScoutingRulesResponse
{
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("formulaName")] public string FormulaName { get; set; } = "";
    [JsonPropertyName("maxScore")] public double MaxScore { get; set; } = 17.0;
    [JsonPropertyName("safetySpec")] public string SafetySpec { get; set; } = "";
}

public sealed partial class VaultApiClient
{
    public async Task<ToolsListResponse?> GetToolsListAsync(CancellationToken ct = default)
    {
        return await GetJsonWithSessionCacheAsync<ToolsListResponse>(
            "/api/v1/tools/list",
            "tools:list",
            TimeSpan.FromSeconds(15),
            useSessionCache: true,
            ct).ConfigureAwait(false);
    }

    public async Task<MixerCatalogResponse?> GetMixerCatalogAsync(bool forceRefresh = false, CancellationToken ct = default)
    {
        return await GetJsonWithSessionCacheAsync<MixerCatalogResponse>(
            "/api/v1/tools/mixer/catalog",
            "tools:mixer:catalog",
            TimeSpan.FromSeconds(30),
            useSessionCache: !forceRefresh,
            ct).ConfigureAwait(false);
    }

    public async Task<ScoutingRulesResponse?> GetScoutingRulesAsync(CancellationToken ct = default)
    {
        return await GetJsonWithSessionCacheAsync<ScoutingRulesResponse>(
            "/api/v1/tools/scouting/rules",
            "tools:scouting:rules",
            TimeSpan.FromSeconds(15),
            useSessionCache: true,
            ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Downloads an S19 .ogg stem cleanly into the ephemeral session cache directory (auto-cleared on app exit).
    /// Falls back directly to stemBaseUrl if the API proxy is temporarily unreachable.
    /// </summary>
    public async Task<string?> EnsureMixerStemCachedAsync(string audioPath, string fileName, string? fallbackCdnBase = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return null;
        var stemDir = Path.Combine(SessionCache.RootDirectory, "stems");
        Directory.CreateDirectory(stemDir);
        var targetPath = Path.Combine(stemDir, Path.GetFileName(fileName));
        if (File.Exists(targetPath) && new FileInfo(targetPath).Length > 1024)
            return targetPath;

        var urls = new List<string>();
        if (!string.IsNullOrWhiteSpace(audioPath))
        {
            foreach (var b in CandidateBaseUrls())
                urls.Add(b.TrimEnd('/') + "/" + audioPath.TrimStart('/'));
        }
        if (!string.IsNullOrWhiteSpace(fallbackCdnBase))
            urls.Add(fallbackCdnBase.TrimEnd('/') + "/low/" + fileName);

        foreach (var url in urls)
        {
            try
            {
                using var resp = await _http.GetAsync(url, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) continue;
                var bytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
                if (bytes.Length < 512) continue;
                var tmp = targetPath + ".tmp";
                await File.WriteAllBytesAsync(tmp, bytes, ct).ConfigureAwait(false);
                File.Move(tmp, targetPath, overwrite: true);
                return targetPath;
            }
            catch
            {
                // try next candidate
            }
        }
        return null;
    }

    public async Task<AuthMeResponse?> GetHolosAuthMeAsync(string accessToken, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(accessToken)) return null;
        foreach (var baseUrl in CandidateBaseUrls())
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/api/v1/auth/me");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
                using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) continue;
                var me = await resp.Content.ReadFromJsonAsync<AuthMeResponse>(cancellationToken: ct).ConfigureAwait(false);
                if (me is not null)
                {
                    ActiveBaseUrl = baseUrl;
                    return me;
                }
            }
            catch
            {
                // Try fallback
            }
        }
        return null;
    }

    public async Task<QuotesListResponse?> GetQuotesAsync(string? category = null, string? champion = null, string? q = null, CancellationToken ct = default)
    {
        var qs = new List<string>();
        if (!string.IsNullOrWhiteSpace(category)) qs.Add("category=" + Uri.EscapeDataString(category));
        if (!string.IsNullOrWhiteSpace(champion)) qs.Add("champion=" + Uri.EscapeDataString(champion));
        if (!string.IsNullOrWhiteSpace(q)) qs.Add("q=" + Uri.EscapeDataString(q));
        var suffix = qs.Count > 0 ? "?" + string.Join("&", qs) : "";
        var token = _settings.Current.HolosAccessToken;

        foreach (var baseUrl in CandidateBaseUrls())
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/api/v1/tools/quotes{suffix}");
                if (!string.IsNullOrWhiteSpace(token))
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) continue;
                var payload = await resp.Content.ReadFromJsonAsync<QuotesListResponse>(cancellationToken: ct).ConfigureAwait(false);
                if (payload is not null)
                {
                    ActiveBaseUrl = baseUrl;
                    return payload;
                }
            }
            catch
            {
                // Try fallback
            }
        }
        return null;
    }

    public async Task<QuoteSaveResponse?> SaveQuoteAsync(ChampionQuoteDto item, bool isNew, CancellationToken ct = default)
    {
        var token = _settings.Current.HolosAccessToken;
        if (string.IsNullOrWhiteSpace(token))
            return new QuoteSaveResponse { Ok = false, Message = "请先以 Holos 管理员身份登录" };

        var path = isNew ? "/api/v1/tools/quotes" : $"/api/v1/tools/quotes/{Uri.EscapeDataString(item.Id)}";
        var method = isNew ? HttpMethod.Post : HttpMethod.Put;
        foreach (var baseUrl in CandidateBaseUrls())
        {
            try
            {
                using var req = new HttpRequestMessage(method, baseUrl + path)
                {
                    Content = JsonContent.Create(item)
                };
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
                var payload = await resp.Content.ReadFromJsonAsync<QuoteSaveResponse>(cancellationToken: ct).ConfigureAwait(false);
                if (payload is not null)
                {
                    ActiveBaseUrl = baseUrl;
                    return payload;
                }
                if (!resp.IsSuccessStatusCode)
                    return new QuoteSaveResponse { Ok = false, Message = $"保存失败 ({(int)resp.StatusCode})" };
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Try next
            }
        }
        return new QuoteSaveResponse { Ok = false, Message = "无法连接服务器保存语录" };
    }

    public async Task<(bool Ok, string Message)> DeleteQuoteAsync(string id, CancellationToken ct = default)
    {
        var token = _settings.Current.HolosAccessToken;
        if (string.IsNullOrWhiteSpace(token))
            return (false, "请先以 Holos 管理员身份登录");

        foreach (var baseUrl in CandidateBaseUrls())
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Delete, $"{baseUrl}/api/v1/tools/quotes/{Uri.EscapeDataString(id)}");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
                if (resp.IsSuccessStatusCode)
                {
                    ActiveBaseUrl = baseUrl;
                    return (true, "已删除语录");
                }
                var payload = await resp.Content.ReadFromJsonAsync<QuoteSaveResponse>(cancellationToken: ct).ConfigureAwait(false);
                return (false, payload?.Message ?? $"删除失败 ({(int)resp.StatusCode})");
            }
            catch
            {
                // Try next
            }
        }
        return (false, "无法连接服务器");
    }

    public async Task<string?> EnsureQuoteAudioCachedAsync(string audioPath, string cacheKey, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(audioPath)) return null;
        var dir = Path.Combine(SessionCache.RootDirectory, "quotes");
        Directory.CreateDirectory(dir);
        var safe = string.Concat(cacheKey.Select(c => char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_'));
        var target = Path.Combine(dir, safe + ".ogg");
        if (File.Exists(target) && new FileInfo(target).Length > 256)
            return target;

        foreach (var baseUrl in CandidateBaseUrls())
        {
            try
            {
                var url = audioPath.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                    ? audioPath
                    : baseUrl.TrimEnd('/') + "/" + audioPath.TrimStart('/');
                using var resp = await _http.GetAsync(url, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) continue;
                var bytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
                if (bytes.Length < 256) continue;
                var tmp = target + ".tmp";
                await File.WriteAllBytesAsync(tmp, bytes, ct).ConfigureAwait(false);
                File.Move(tmp, target, overwrite: true);
                return target;
            }
            catch
            {
                // Try next
            }
        }
        return null;
    }

    public async Task<PetsCatalogResponse?> GetPetsCatalogAsync(CancellationToken ct = default)
    {
        return await GetJsonWithSessionCacheAsync<PetsCatalogResponse>(
            "/api/v1/tools/pets/catalog",
            "tools:pets:catalog",
            TimeSpan.FromHours(1),
            useSessionCache: true,
            ct).ConfigureAwait(false);
    }

    public async Task<string?> EnsureBinaryAssetCachedAsync(string relativeOrUrl, string subDir, string fileName, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(relativeOrUrl)) return null;
        var dir = Path.Combine(_settings.ToolsDirectory, subDir);
        Directory.CreateDirectory(dir);
        var target = Path.Combine(dir, Path.GetFileName(fileName));
        if (File.Exists(target) && new FileInfo(target).Length > 1024)
            return target;

        foreach (var baseUrl in CandidateBaseUrls())
        {
            try
            {
                var url = relativeOrUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                    ? relativeOrUrl
                    : baseUrl.TrimEnd('/') + "/" + relativeOrUrl.TrimStart('/');
                using var resp = await _http.GetAsync(url, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) continue;
                var bytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
                if (bytes.Length < 512) continue;
                var tmp = target + ".tmp";
                await File.WriteAllBytesAsync(tmp, bytes, ct).ConfigureAwait(false);
                File.Move(tmp, target, overwrite: true);
                return target;
            }
            catch
            {
                // Try next
            }
        }
        return null;
    }
}
