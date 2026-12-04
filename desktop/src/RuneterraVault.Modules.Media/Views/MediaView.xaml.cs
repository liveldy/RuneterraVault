using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using RuneterraVault.Core.Services;
using RuneterraVault.Modules.Media.Services;
using RuneterraVault.Modules.Media.ViewModels;

namespace RuneterraVault.Modules.Media.Views;

public partial class MediaView : UserControl
{
    private readonly MediaViewModel _vm;
    private readonly AppSettingsStore _settings;
    private readonly SemaphoreSlim _extractGate = new(1, 1);
    private bool _theaterReady;
    private bool _extractorReady;
    private string? _pendingTarget;
    private bool _pendingIsHtml;

    public MediaView(MediaViewModel vm, AppSettingsStore settings)
    {
        InitializeComponent();
        _vm = vm;
        _settings = settings;
        DataContext = vm;

        _vm.PlayerNavigateRequested = NavigatePlayer;
        _vm.FeedService.ChromiumBilibiliExtractor = ExtractBilibiliWithChromiumAsync;
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var userData = Path.Combine(_settings.CacheDirectory, "WebView2Media");
            Directory.CreateDirectory(userData);
            var env = await CoreWebView2Environment.CreateAsync(null, userData);

            await TheaterWebView.EnsureCoreWebView2Async(env);
            TheaterWebView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = true;
            TheaterWebView.CoreWebView2.Settings.IsStatusBarEnabled = false;
            TheaterWebView.CoreWebView2.Settings.UserAgent =
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";
            _theaterReady = true;

            if (!string.IsNullOrWhiteSpace(_pendingTarget))
                NavigatePlayer(_pendingTarget!, _pendingIsHtml);

            await HiddenExtractorWebView.EnsureCoreWebView2Async(env);
            HiddenExtractorWebView.CoreWebView2.IsMuted = true;
            HiddenExtractorWebView.CoreWebView2.Settings.UserAgent =
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";
            _extractorReady = true;
        }
        catch
        {
            // Headless / WebView2-unavailable environment: card browsing & external playback remain fully functional
        }
    }

    private void NavigatePlayer(string target, bool isHtml)
    {
        if (!_theaterReady || TheaterWebView.CoreWebView2 is null)
        {
            _pendingTarget = target;
            _pendingIsHtml = isHtml;
            return;
        }
        try
        {
            if (isHtml)
                TheaterWebView.NavigateToString(target);
            else if (Uri.TryCreate(target, UriKind.Absolute, out _))
                TheaterWebView.CoreWebView2.Navigate(target);
        }
        catch { }
    }

    private async Task<List<MediaVideoEntry>> ExtractBilibiliWithChromiumAsync(string targetUrl, string keyword, CancellationToken ct)
    {
        if (!_extractorReady || HiddenExtractorWebView.CoreWebView2 is null)
            return [];

        await _extractGate.WaitAsync(ct);
        try
        {
            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            await Application.Current.Dispatcher.InvokeAsync(() =>
            {
                void Done(object? _, CoreWebView2NavigationCompletedEventArgs args)
                {
                    HiddenExtractorWebView.NavigationCompleted -= Done;
                    tcs.TrySetResult(args.IsSuccess);
                }
                HiddenExtractorWebView.NavigationCompleted += Done;
                HiddenExtractorWebView.CoreWebView2.Navigate(targetUrl);
            });

            using var reg = ct.Register(() => tcs.TrySetCanceled(ct));
            await Task.WhenAny(tcs.Task, Task.Delay(9000, ct));
            await Task.Delay(1400, ct); // Let Bilibili client JS hydrate cards

            const string jsScript = """
                (() => {
                  const res = [];
                  const seen = new Set();
                  const cards = document.querySelectorAll('.bili-video-card, .small-item, li.list-item, .video-card');
                  for (const c of cards) {
                    const a = c.querySelector('a[href*="/video/BV"]');
                    if (!a) continue;
                    const m = a.getAttribute('href').match(/(BV[0-9A-Za-z]{10})/);
                    if (!m) continue;
                    const bvid = m[1];
                    if (seen.has(bvid)) continue;
                    seen.add(bvid);
                    const titleEl = c.querySelector('.bili-video-card__info--tit, .title, a[title]') || a;
                    const title = (titleEl.getAttribute('title') || titleEl.textContent || '').trim();
                    const img = c.querySelector('img');
                    let pic = img ? (img.getAttribute('data-src') || img.getAttribute('src') || '') : '';
                    const durEl = c.querySelector('.bili-video-card__stats__duration, .length');
                    const dateEl = c.querySelector('.bili-video-card__info--date, .time');
                    const authorEl = c.querySelector('.bili-video-card__info--author, #h-name');
                    res.push({
                      bvid,
                      title,
                      pic,
                      duration: durEl ? durEl.textContent.trim() : '',
                      pubdate: dateEl ? dateEl.textContent.trim() : '',
                      author: authorEl ? authorEl.textContent.trim() : '官方账号'
                    });
                    if (res.length >= 28) break;
                  }
                  if (res.length === 0) {
                    for (const a of document.querySelectorAll('a[href*="/video/BV"]')) {
                      const m = a.getAttribute('href').match(/(BV[0-9A-Za-z]{10})/);
                      if (!m || seen.has(m[1])) continue;
                      const t = (a.getAttribute('title') || a.textContent || '').trim();
                      if (t.length < 4) continue;
                      seen.add(m[1]);
                      res.push({ bvid: m[1], title: t, pic: '', duration: '', pubdate: '', author: '' });
                      if (res.length >= 24) break;
                    }
                  }
                  return JSON.stringify(res);
                })();
            """;

            string rawJson = "[]";
            var op = Application.Current.Dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    var resStr = await HiddenExtractorWebView.CoreWebView2.ExecuteScriptAsync(jsScript);
                    rawJson = System.Text.Json.JsonSerializer.Deserialize<string>(resStr) ?? "[]";
                }
                catch { }
            });
            await await op;

            var parsed = MediaFeedService.ParseBilibiliExtractedJson(rawJson);
            if (!string.IsNullOrWhiteSpace(keyword))
                parsed = parsed.Where(v => v.Title.Contains(keyword, StringComparison.OrdinalIgnoreCase)).ToList();
            return parsed;
        }
        finally
        {
            _extractGate.Release();
        }
    }
}
