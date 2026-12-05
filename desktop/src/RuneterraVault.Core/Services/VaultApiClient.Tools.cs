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
    [JsonPropertyName("tags")] public List<string> Tags { get; set; } = new();
    [JsonPropertyName("safeNotice")] public string SafeNotice { get; set; } = "";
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
}
