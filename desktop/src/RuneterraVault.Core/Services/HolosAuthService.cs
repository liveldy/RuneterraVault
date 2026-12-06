using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace RuneterraVault.Core.Services;

public sealed class HolosProfile
{
    [JsonPropertyName("sub")] public string Sub { get; set; } = "";
    [JsonPropertyName("username")] public string Username { get; set; } = "";
    [JsonPropertyName("display_name")] public string DisplayName { get; set; } = "";
    [JsonPropertyName("avatar_url")] public string AvatarUrl { get; set; } = "";
    [JsonPropertyName("email")] public string Email { get; set; } = "";
}

public sealed class HolosAuthService
{
    private readonly AppSettingsStore _settings;
    private readonly VaultApiClient _api;

    public HolosAuthService(AppSettingsStore settings, VaultApiClient api)
    {
        _settings = settings;
        _api = api;
    }

    public bool IsSignedIn => !string.IsNullOrWhiteSpace(_settings.Current.HolosAccessToken);
    public bool IsAdmin => IsSignedIn && _settings.Current.HolosIsAdmin;
    public string AccessToken => _settings.Current.HolosAccessToken;

    public string ActiveAccountKey =>
        IsSignedIn
            ? (!string.IsNullOrWhiteSpace(_settings.Current.HolosSub)
                ? _settings.Current.HolosSub
                : _settings.Current.HolosUsername)
            : "guest";

    public event Action? AuthStateChanged;

    public async Task<HolosProfile> SignInAsync(CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_settings.Current.HolosClientId))
        {
            await _api.CheckVersionAsync(ct).ConfigureAwait(false);
        }
        var clientId = _settings.Current.HolosClientId;
        var origin = _settings.Current.HolosOrigin.TrimEnd('/');
        if (string.IsNullOrWhiteSpace(clientId))
            throw new InvalidOperationException("服务端尚未分发 Holos Client ID，请先确认服务端状态。");

        int port = FindFreePort();
        var redirectUri = $"http://127.0.0.1:{port}/callback";
        var verifierBytes = RandomNumberGenerator.GetBytes(32);
        var verifier = Base64Url(verifierBytes);
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var state = "rv_" + Base64Url(RandomNumberGenerator.GetBytes(12));

        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();

        var query = string.Join("&", new[]
        {
            "response_type=code",
            $"client_id={Uri.EscapeDataString(clientId)}",
            $"redirect_uri={Uri.EscapeDataString(redirectUri)}",
            $"scope={Uri.EscapeDataString("openid profile email")}",
            $"state={Uri.EscapeDataString(state)}",
            $"code_challenge={Uri.EscapeDataString(challenge)}",
            "code_challenge_method=S256"
        });

        var launchUrl = IsHolosDesktopInstalled()
            ? $"holos://authorize?{query}"
            : $"{origin}/oauth2/authorize?{query}";

        Process.Start(new ProcessStartInfo(launchUrl) { UseShellExecute = true });

        string? code = null;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromMinutes(3));

        while (!cts.IsCancellationRequested)
        {
            var ctxTask = listener.GetContextAsync();
            var completed = await Task.WhenAny(ctxTask, Task.Delay(Timeout.Infinite, cts.Token)).ConfigureAwait(false);
            if (completed != ctxTask)
                throw new OperationCanceledException("等待 Holos 登录超时或已取消");

            var httpCtx = await ctxTask.ConfigureAwait(false);
            if (httpCtx.Request.Url?.AbsolutePath != "/callback")
            {
                httpCtx.Response.StatusCode = 404;
                httpCtx.Response.Close();
                continue;
            }

            var reqState = httpCtx.Request.QueryString["state"];
            var reqErr = httpCtx.Request.QueryString["error"];
            code = httpCtx.Request.QueryString["code"];

            var html = !string.IsNullOrEmpty(reqErr)
                ? "<!doctype html><meta charset='utf-8'><body style='font-family:sans-serif;padding:40px'>授权已取消，可关闭此页面返回 RuneterraVault。</body>"
                : "<!doctype html><meta charset='utf-8'><body style='font-family:sans-serif;padding:40px'>Holos 登录完成，可关闭此页面返回 RuneterraVault。</body>";
            var bytes = Encoding.UTF8.GetBytes(html);
            httpCtx.Response.ContentType = "text/html; charset=utf-8";
            httpCtx.Response.ContentLength64 = bytes.Length;
            await httpCtx.Response.OutputStream.WriteAsync(bytes, cts.Token).ConfigureAwait(false);
            httpCtx.Response.Close();

            if (!string.Equals(reqState, state, StringComparison.Ordinal))
                throw new InvalidOperationException("OAuth state 校验失败");
            if (!string.IsNullOrEmpty(reqErr) || string.IsNullOrEmpty(code))
                throw new InvalidOperationException($"授权未完成: {reqErr ?? "missing code"}");
            break;
        }

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        using var tokenResp = await http.PostAsJsonAsync($"{origin}/oauth2/token", new
        {
            grant_type = "authorization_code",
            client_id = clientId,
            code,
            redirect_uri = redirectUri,
            code_verifier = verifier
        }, ct).ConfigureAwait(false);
        tokenResp.EnsureSuccessStatusCode();
        var tok = await tokenResp.Content.ReadFromJsonAsync<TokenResponse>(cancellationToken: ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Holos 未返回有效令牌");

        using var userReq = new HttpRequestMessage(HttpMethod.Get, $"{origin}/oauth2/userinfo");
        userReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tok.AccessToken);
        using var userResp = await http.SendAsync(userReq, ct).ConfigureAwait(false);
        userResp.EnsureSuccessStatusCode();
        var profile = await userResp.Content.ReadFromJsonAsync<HolosProfile>(cancellationToken: ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException("读取 Holos 用户信息失败");

        _settings.Current.HolosAccessToken = tok.AccessToken;
        _settings.Current.HolosRefreshToken = tok.RefreshToken ?? "";
        _settings.Current.HolosSub = profile.Sub;
        _settings.Current.HolosUsername = profile.Username;
        _settings.Current.HolosDisplayName = string.IsNullOrWhiteSpace(profile.DisplayName) ? profile.Username : profile.DisplayName;
        _settings.Current.HolosAvatarUrl = profile.AvatarUrl;
        _settings.Current.HolosEmail = profile.Email;
        _settings.Current.HolosIsAdmin = false;
        _settings.Current.HolosRole = "";
        _settings.Save();
        await RefreshAdminRoleAsync(ct).ConfigureAwait(false);
        AuthStateChanged?.Invoke();
        return profile;
    }

    public async Task<bool> RefreshAdminRoleAsync(CancellationToken ct = default)
    {
        if (!IsSignedIn)
        {
            if (_settings.Current.HolosIsAdmin || !string.IsNullOrEmpty(_settings.Current.HolosRole))
            {
                _settings.Current.HolosIsAdmin = false;
                _settings.Current.HolosRole = "";
                _settings.Save();
                AuthStateChanged?.Invoke();
            }
            return false;
        }
        try
        {
            var me = await _api.GetHolosAuthMeAsync(_settings.Current.HolosAccessToken, ct).ConfigureAwait(false);
            if (me is not null)
            {
                bool changed = _settings.Current.HolosIsAdmin != me.IsAdmin ||
                               !string.Equals(_settings.Current.HolosRole, me.Role, StringComparison.Ordinal);
                _settings.Current.HolosIsAdmin = me.IsAdmin;
                _settings.Current.HolosRole = me.Role ?? "";
                if (changed)
                {
                    _settings.Save();
                    AuthStateChanged?.Invoke();
                }
                return me.IsAdmin;
            }
        }
        catch
        {
            // Keep existing cached role status if offline
        }
        return _settings.Current.HolosIsAdmin;
    }

    public void SignOut()
    {
        _settings.Current.HolosAccessToken = "";
        _settings.Current.HolosRefreshToken = "";
        _settings.Current.HolosSub = "";
        _settings.Current.HolosUsername = "";
        _settings.Current.HolosDisplayName = "";
        _settings.Current.HolosAvatarUrl = "";
        _settings.Current.HolosEmail = "";
        _settings.Current.HolosIsAdmin = false;
        _settings.Current.HolosRole = "";
        _settings.Save();
        AuthStateChanged?.Invoke();
    }

    private static bool IsHolosDesktopInstalled()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Classes\holos");
                return key is not null;
            }
        }
        catch
        {
            // Ignore registry check error
        }
        return false;
    }

    private static int FindFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static string Base64Url(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed class TokenResponse
    {
        [JsonPropertyName("access_token")] public string AccessToken { get; set; } = "";
        [JsonPropertyName("refresh_token")] public string? RefreshToken { get; set; }
    }
}
