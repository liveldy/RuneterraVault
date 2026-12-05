using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RuneterraVault.Core.Services;

/// <summary>
/// Read-only official LoL Client (LCU) &amp; Live Client Data API connector.
/// Strictly read-only GET queries; never automates queue accept, pick/ban, or memory hooks.
/// </summary>
public sealed partial class LeagueClientLcuService : IDisposable
{
    public sealed record LcuConnectionInfo(
        int Port,
        string Token,
        string? PlatformId,
        string? Region,
        string? InstallDir,
        string LockfilePath);

    private readonly AppSettingsStore _settings;
    private readonly object _lock = new();
    private HttpClient? _lcuHttp;
    private LcuConnectionInfo? _conn;
    private readonly HttpClient _liveClientHttp;

    [GeneratedRegex(@"--app-port=(\d+)")]
    private static partial Regex PortRegex();

    [GeneratedRegex(@"--remoting-auth-token=([A-Za-z0-9_-]+)")]
    private static partial Regex TokenRegex();

    [GeneratedRegex(@"--rso_platform_id=([A-Za-z0-9_]+)")]
    private static partial Regex PlatformRegex();

    [GeneratedRegex(@"--region=([A-Za-z0-9_]+)")]
    private static partial Regex RegionRegex();

    public LeagueClientLcuService(AppSettingsStore settings)
    {
        _settings = settings;
        var liveHandler = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = static (msg, _, _, errors) =>
                errors == SslPolicyErrors.None ||
                (msg?.RequestUri?.IsLoopback == true && msg.RequestUri.Port == 2999)
        };
        _liveClientHttp = new HttpClient(liveHandler)
        {
            Timeout = TimeSpan.FromSeconds(2.5)
        };
    }

    public LcuConnectionInfo? CurrentConnection
    {
        get { lock (_lock) return _conn; }
    }

    public bool IsConnected => CurrentConnection is not null;

    public async Task<LcuConnectionInfo?> TryConnectAsync(CancellationToken ct = default)
    {
        var discovered = await Task.Run(DiscoverConnection, ct).ConfigureAwait(false);
        if (discovered is null)
        {
            ResetConnection();
            return null;
        }

        lock (_lock)
        {
            if (_conn is not null &&
                _conn.Port == discovered.Port &&
                string.Equals(_conn.Token, discovered.Token, StringComparison.Ordinal) &&
                _lcuHttp is not null)
            {
                return _conn;
            }

            _lcuHttp?.Dispose();
            var handler = new HttpClientHandler
            {
                ServerCertificateCustomValidationCallback = (msg, _, _, errors) =>
                    errors == SslPolicyErrors.None ||
                    (msg?.RequestUri?.IsLoopback == true && msg.RequestUri.Port == discovered.Port)
            };
            var client = new HttpClient(handler)
            {
                BaseAddress = new Uri($"https://127.0.0.1:{discovered.Port}"),
                Timeout = TimeSpan.FromSeconds(6)
            };
            var authBytes = Encoding.ASCII.GetBytes($"riot:{discovered.Token}");
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(authBytes));
            client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            _lcuHttp = client;
            _conn = discovered;
        }

        // Verify live responsiveness with a fast read-only phase probe
        var phase = await GetStringRawAsync("/lol-gameflow/v1/gameflow-phase", ct).ConfigureAwait(false);
        if (phase is null)
        {
            var me = await GetJsonAsync("/lol-summoner/v1/current-summoner", ct).ConfigureAwait(false);
            if (me is null)
            {
                ResetConnection();
                return null;
            }
        }
        return CurrentConnection;
    }

    public void ResetConnection()
    {
        lock (_lock)
        {
            _lcuHttp?.Dispose();
            _lcuHttp = null;
            _conn = null;
        }
    }

    public async Task<JsonElement?> GetJsonAsync(string path, CancellationToken ct = default)
    {
        var raw = await GetStringRawAsync(path, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(raw)) return null;
        try
        {
            using var doc = JsonDocument.Parse(raw);
            return doc.RootElement.Clone();
        }
        catch
        {
            return null;
        }
    }

    public async Task<string?> GetStringRawAsync(string path, CancellationToken ct = default)
    {
        HttpClient? http;
        lock (_lock) http = _lcuHttp;
        if (http is null) return null;
        try
        {
            using var resp = await http.GetAsync(path, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            return await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
    }

    public async Task<string?> GetGameflowPhaseAsync(CancellationToken ct = default) =>
        (await GetStringRawAsync("/lol-gameflow/v1/gameflow-phase", ct).ConfigureAwait(false))?.Trim().Trim('"');

    public Task<JsonElement?> GetGameflowSessionAsync(CancellationToken ct = default) =>
        GetJsonAsync("/lol-gameflow/v1/session", ct);

    public Task<JsonElement?> GetChampSelectSessionAsync(CancellationToken ct = default) =>
        GetJsonAsync("/lol-champ-select/v1/session", ct);

    public Task<JsonElement?> GetLobbyAsync(CancellationToken ct = default) =>
        GetJsonAsync("/lol-lobby/v2/lobby", ct);

    public Task<JsonElement?> GetCurrentSummonerAsync(CancellationToken ct = default) =>
        GetJsonAsync("/lol-summoner/v1/current-summoner", ct);

    public Task<JsonElement?> GetSummonerByPuuidAsync(string puuid, CancellationToken ct = default) =>
        GetJsonAsync($"/lol-summoner/v2/summoners/puuid/{Uri.EscapeDataString(puuid)}", ct);

    public Task<JsonElement?> LookupSummonerAsync(string nameOrRiotId, CancellationToken ct = default) =>
        GetJsonAsync($"/lol-summoner/v1/summoners?name={Uri.EscapeDataString(nameOrRiotId.Trim())}", ct);

    public async Task<JsonElement?> ResolveSummonerAliasAsync(string gameName, string tagLine, CancellationToken ct = default)
    {
        var alias = await GetJsonAsync(
            $"/lol-alias/v1/aliases?gameName={Uri.EscapeDataString(gameName)}&tagLine={Uri.EscapeDataString(tagLine)}",
            ct).ConfigureAwait(false);
        if (alias is { ValueKind: JsonValueKind.Array } arr && arr.GetArrayLength() > 0)
        {
            var first = arr[0];
            if (first.TryGetProperty("puuid", out var pEl) && !string.IsNullOrWhiteSpace(pEl.GetString()))
                return await GetSummonerByPuuidAsync(pEl.GetString()!, ct).ConfigureAwait(false);
        }
        return await LookupSummonerAsync($"{gameName}#{tagLine}", ct).ConfigureAwait(false);
    }

    public Task<JsonElement?> GetRankedStatsAsync(string puuid, CancellationToken ct = default) =>
        GetJsonAsync($"/lol-ranked/v1/ranked-stats/{Uri.EscapeDataString(puuid)}", ct);

    public Task<JsonElement?> GetLcuMatchHistoryAsync(string puuid, int begIndex = 0, int endIndex = 19, CancellationToken ct = default) =>
        GetJsonAsync($"/lol-match-history/v1/products/lol/{Uri.EscapeDataString(puuid)}/matches?begIndex={begIndex}&endIndex={endIndex}", ct);

    public Task<JsonElement?> GetLcuGameDetailAsync(long gameId, CancellationToken ct = default) =>
        GetJsonAsync($"/lol-match-history/v1/games/{gameId}", ct);

    public async Task<string?> GetEntitlementsAccessTokenAsync(CancellationToken ct = default)
    {
        var el = await GetJsonAsync("/entitlements/v1/token", ct).ConfigureAwait(false);
        if (el is not { ValueKind: JsonValueKind.Object } obj) return null;
        return obj.TryGetProperty("accessToken", out var t) ? t.GetString() : null;
    }

    public async Task<string?> GetLeagueSessionTokenAsync(CancellationToken ct = default)
    {
        var raw = await GetStringRawAsync("/lol-league-session/v1/league-session-token", ct).ConfigureAwait(false);
        return raw?.Trim().Trim('"');
    }

    public async Task<string?> GetPlatformIdAsync(CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(_conn?.PlatformId))
            return _conn.PlatformId;

        var loginPlatform = await GetStringRawAsync("/lol-platform-config/v1/namespaces/LoginDataPacket/platformId", ct).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(loginPlatform))
            return loginPlatform.Trim().Trim('"');

        var reg = await GetJsonAsync("/riotclient/region-locale", ct).ConfigureAwait(false);
        if (reg is { ValueKind: JsonValueKind.Object } obj && obj.TryGetProperty("region", out var r))
            return r.GetString();

        return null;
    }

    /// <summary>
    /// Official Riot Live Client Data API (port 2999, active only while a match is running in-game).
    /// </summary>
    public async Task<JsonElement?> GetLiveClientAllGameDataAsync(CancellationToken ct = default)
    {
        try
        {
            using var resp = await _liveClientHttp.GetAsync("https://127.0.0.1:2999/liveclientdata/allgamedata", ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            var raw = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(raw);
            return doc.RootElement.Clone();
        }
        catch
        {
            return null;
        }
    }

    private LcuConnectionInfo? DiscoverConnection()
    {
        // 1. Check lockfiles near configured game data path & common Tencent/Riot install folders
        foreach (var candidate in EnumerateLockfilePaths())
        {
            var parsed = TryReadLockfile(candidate);
            if (parsed is not null)
                return parsed;
        }

        // 2. Fallback: inspect LeagueClientUx.exe command line via WMI/PowerShell if lockfile lives in custom folder
        try
        {
            var procs = Process.GetProcessesByName("LeagueClientUx");
            if (procs.Length == 0) return null;

            string? mainModuleDir = null;
            try
            {
                mainModuleDir = Path.GetDirectoryName(procs[0].MainModule?.FileName);
            }
            catch { }

            if (!string.IsNullOrWhiteSpace(mainModuleDir))
            {
                var directLock = TryReadLockfile(Path.Combine(mainModuleDir, "lockfile"));
                if (directLock is not null) return directLock;
                var parentLock = TryReadLockfile(Path.Combine(Directory.GetParent(mainModuleDir)?.FullName ?? mainModuleDir, "lockfile"));
                if (parentLock is not null) return parentLock;
            }

            var cmdLine = QueryUxCommandLineViaPowerShell();
            if (!string.IsNullOrWhiteSpace(cmdLine))
            {
                var portM = PortRegex().Match(cmdLine);
                var tokM = TokenRegex().Match(cmdLine);
                if (portM.Success && tokM.Success && int.TryParse(portM.Groups[1].Value, out var port))
                {
                    var platM = PlatformRegex().Match(cmdLine);
                    var regM = RegionRegex().Match(cmdLine);
                    return new LcuConnectionInfo(
                        port,
                        tokM.Groups[1].Value,
                        platM.Success ? platM.Groups[1].Value : null,
                        regM.Success ? regM.Groups[1].Value : null,
                        mainModuleDir,
                        "");
                }
            }
        }
        catch { }

        return null;
    }

    private IEnumerable<string> EnumerateLockfilePaths()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void AddCandidate(List<string> list, string? p)
        {
            if (string.IsNullOrWhiteSpace(p)) return;
            try
            {
                var full = Path.GetFullPath(p);
                if (seen.Add(full)) list.Add(full);
            }
            catch { }
        }

        var list = new List<string>();
        var gameData = _settings.Current.DefaultGameDataPath;
        if (!string.IsNullOrWhiteSpace(gameData))
        {
            var root = Directory.GetParent(gameData)?.Parent?.FullName ?? gameData;
            AddCandidate(list, Path.Combine(root, "LeagueClient", "lockfile"));
            AddCandidate(list, Path.Combine(root, "lockfile"));
        }

        AddCandidate(list, @"D:\WeGameApps\英雄联盟（含经典模式）\LeagueClient\lockfile");
        AddCandidate(list, @"C:\WeGameApps\英雄联盟（含经典模式）\LeagueClient\lockfile");
        AddCandidate(list, @"D:\WeGameApps\英雄联盟\LeagueClient\lockfile");
        AddCandidate(list, @"C:\WeGameApps\英雄联盟\LeagueClient\lockfile");
        AddCandidate(list, @"C:\Riot Games\League of Legends\lockfile");
        AddCandidate(list, @"D:\Riot Games\League of Legends\lockfile");
        AddCandidate(list, @"D:\Riot Games\League of Legends (PBE)\lockfile");
        return list;
    }

    private static LcuConnectionInfo? TryReadLockfile(string lockfilePath)
    {
        try
        {
            if (!File.Exists(lockfilePath)) return null;
            using var fs = new FileStream(lockfilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var sr = new StreamReader(fs, Encoding.UTF8);
            var line = sr.ReadToEnd().Trim();
            // Format: processName:pid:port:token:protocol
            var parts = line.Split(':');
            if (parts.Length < 5) return null;
            if (!int.TryParse(parts[1], out var pid)) return null;
            if (!int.TryParse(parts[2], out var port)) return null;
            try
            {
                using var proc = Process.GetProcessById(pid);
                if (proc.HasExited) return null;
            }
            catch
            {
                // Stale lockfile from crashed/closed client
                return null;
            }
            return new LcuConnectionInfo(port, parts[3], null, null, Path.GetDirectoryName(lockfilePath), lockfilePath);
        }
        catch
        {
            return null;
        }
    }

    private static string? QueryUxCommandLineViaPowerShell()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "powershell",
                Arguments = "-NoProfile -Command \"(Get-CimInstance Win32_Process -Filter \\\"Name='LeagueClientUx.exe'\\\" | Select-Object -First 1 -ExpandProperty CommandLine)\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            if (p is null) return null;
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(2000);
            return string.IsNullOrWhiteSpace(output) ? null : output.Trim();
        }
        catch
        {
            return null;
        }
    }

    public void Dispose()
    {
        ResetConnection();
        _liveClientHttp.Dispose();
    }
}
