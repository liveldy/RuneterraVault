using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RuneterraVault.Core.Modular;
using RuneterraVault.Core.Services;
using RuneterraVault.Modules.Media.Services;

namespace RuneterraVault.Modules.Media.ViewModels;

public sealed partial class MediaSourceVm : ObservableObject
{
    public MediaSourceDescriptor Model { get; }
    public MediaSourceVm(MediaSourceDescriptor model) => Model = model;

    public string Id => Model.Id;
    public string Name => Model.Name;
    public string Platform => Model.Platform;
    public string PlatformBadge => Platform switch
    {
        "youtube" => "YouTube",
        "bilibili" => "Bilibili",
        _ => "自定义"
    };
    public bool IsOfficial => Model.IsOfficial;
    public bool IsCustom => !Model.IsOfficial;
    public string SubText => Model.IsOfficial
        ? (Model.Game == "tft" ? "官方云顶频道" : "官方英雄联盟频道")
        : Model.FeedUrl;
}

public sealed partial class MediaVideoCardVm : ObservableObject
{
    public MediaVideoEntry Model { get; }
    public MediaVideoCardVm(MediaVideoEntry model) => Model = model;

    public string Id => Model.Id;
    public string Title => Model.Title;
    public string Author => string.IsNullOrWhiteSpace(Model.Author) ? Model.SourceName : Model.Author;
    public string Platform => Model.Platform;
    public string PlatformBadge => Platform switch
    {
        "youtube" => "YouTube",
        "bilibili" => "Bilibili",
        _ => "视频"
    };
    public string MetaLine => string.Join(" · ", new[] { Author, Model.DurationText, Model.PublishedAt }.Where(s => !string.IsNullOrWhiteSpace(s)));
    public string WatchUrl => Model.WatchUrl;
    public string EmbedUrl => string.IsNullOrWhiteSpace(Model.EmbedUrl) ? Model.WatchUrl : Model.EmbedUrl;

    [ObservableProperty] private BitmapSource? _thumbnail;

    public async Task LoadThumbnailAsync(VaultApiClient api, ConcurrentDictionary<string, BitmapSource> cache, CancellationToken ct)
    {
        if (Thumbnail is not null || string.IsNullOrWhiteSpace(Model.ThumbnailUrl)) return;
        if (cache.TryGetValue(Model.ThumbnailUrl, out var hit))
        {
            Thumbnail = hit;
            return;
        }
        try
        {
            var bytes = await api.FetchEsportsImageBytesAsync(Model.ThumbnailUrl, ct).ConfigureAwait(false);
            if (bytes is null || bytes.Length == 0 || ct.IsCancellationRequested) return;
            var bmp = new BitmapImage();
            using var ms = new MemoryStream(bytes);
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 360;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            if (cache.Count > 400) cache.Clear();
            cache[Model.ThumbnailUrl] = bmp;
            await Application.Current.Dispatcher.InvokeAsync(() => Thumbnail = bmp);
        }
        catch { }
    }
}

public sealed partial class MediaViewModel : ObservableObject
{
    private readonly VaultShellContext _shell;
    private readonly MediaFeedService _feedService;
    private readonly ConcurrentDictionary<string, BitmapSource> _thumbCache = new(StringComparer.Ordinal);
    private CancellationTokenSource? _feedCts;
    private CancellationTokenSource? _playCts;
    private bool _initialized;

    public MediaViewModel(VaultShellContext shell)
    {
        _shell = shell;
        _feedService = new MediaFeedService(shell.ApiClient);
    }

    public MediaFeedService FeedService => _feedService;

    public Action<string, bool>? PlayerNavigateRequested { get; set; }

    public ObservableCollection<MediaSourceVm> Sources { get; } = new();
    public ObservableCollection<MediaVideoCardVm> FilteredVideos { get; } = new();
    private readonly List<MediaVideoCardVm> _allVideos = new();

    [ObservableProperty] private MediaSourceVm? _selectedSource;
    [ObservableProperty] private MediaVideoCardVm? _selectedVideo;
    [ObservableProperty] private string _videoFilterText = "";
    [ObservableProperty] private string _quickPlayUrl = "";
    [ObservableProperty] private string _newSourceName = "";
    [ObservableProperty] private string _newSourceUrl = "";
    [ObservableProperty] private string _newSourcePlatform = "auto";
    [ObservableProperty] private string _statusBanner = "已接入官方 YouTube / Bilibili 双平台频道与内置 Chromium 抗风控引擎";
    [ObservableProperty] private string _activePlayerTitle = "点击下方任意影片或粘贴视频地址开始播放";
    [ObservableProperty] private string _activePlayerSubTitle = "支持纯净影院播放（免广告/直连流）与原站完整页面切换";
    [ObservableProperty] private string _activeWatchUrl = "";
    [ObservableProperty] private bool _useWebPageMode;
    [ObservableProperty] private bool _isBusy;

    public string[] CustomPlatformChoices { get; } = ["auto", "bilibili", "youtube", "custom"];

    partial void OnSelectedSourceChanged(MediaSourceVm? value)
    {
        if (value is not null && _initialized)
            _ = LoadSourceFeedAsync(value, forceRefresh: false);
    }

    partial void OnSelectedVideoChanged(MediaVideoCardVm? value)
    {
        if (value is not null)
            _ = PlayVideoAsync(value);
    }

    partial void OnVideoFilterTextChanged(string value) => ApplyVideoFilter();

    partial void OnUseWebPageModeChanged(bool value)
    {
        if (SelectedVideo is not null)
            _ = PlayVideoAsync(SelectedVideo);
    }

    public Task EnsureInitializedAsync(CancellationToken ct = default) =>
        _initialized ? Task.CompletedTask : InitializeCoreAsync(ct);

    private async Task InitializeCoreAsync(CancellationToken ct)
    {
        IsBusy = true;
        try
        {
            var resp = await _shell.ApiClient.GetMediaSourcesAsync(ct);
            var list = (resp?.Items ?? []).Select(s => new MediaSourceVm(s)).ToList();
            if (list.Count == 0)
            {
                list.Add(new MediaSourceVm(new MediaSourceDescriptor { Id = "yt-lol", Name = "YouTube · 英雄联盟官方", Platform = "youtube", Game = "lol", ChannelId = "UC2t5bjwHdUX4vM2g8TRDq5g", FeedUrl = "https://www.youtube.com/@leagueoflegends", IsOfficial = true }));
                list.Add(new MediaSourceVm(new MediaSourceDescriptor { Id = "yt-tft", Name = "YouTube · 云顶之弈官方", Platform = "youtube", Game = "tft", ChannelId = "UCiVO_mThS9B3tNc_kzpn-3g", FeedUrl = "https://www.youtube.com/@playtft", IsOfficial = true }));
                list.Add(new MediaSourceVm(new MediaSourceDescriptor { Id = "bili-lol", Name = "哔哩哔哩 · 英雄联盟官方", Platform = "bilibili", Game = "lol", Uid = "178778949", FeedUrl = "https://space.bilibili.com/178778949", IsOfficial = true }));
                list.Add(new MediaSourceVm(new MediaSourceDescriptor { Id = "bili-tft", Name = "哔哩哔哩 · 云顶之弈官方", Platform = "bilibili", Game = "tft", Uid = "178778949", Keyword = "云顶之弈", FeedUrl = "https://space.bilibili.com/178778949/search/video?keyword=%E4%BA%91%E9%A1%B6%E4%B9%8B%E5%BC%88", IsOfficial = true }));
            }

            foreach (var c in _shell.Settings.Current.CustomMediaSources)
            {
                list.Add(new MediaSourceVm(new MediaSourceDescriptor
                {
                    Id = c.Id,
                    Name = c.Name,
                    Platform = c.Platform,
                    Game = c.Game,
                    FeedUrl = c.FeedUrl,
                    Keyword = c.Keyword,
                    IsOfficial = false
                }));
            }

            await Application.Current.Dispatcher.InvokeAsync(() =>
            {
                Sources.Clear();
                foreach (var s in list) Sources.Add(s);
                if (SelectedSource is null && Sources.Count > 0)
                    SelectedSource = Sources[0];
            });

            _initialized = true;
            if (SelectedSource is not null)
                await LoadSourceFeedAsync(SelectedSource, forceRefresh: false, ct);
        }
        catch (OperationCanceledException) { }
        finally
        {
            await Application.Current.Dispatcher.InvokeAsync(() => IsBusy = false);
        }
    }

    public async Task HandleNavigationRequestAsync(MediaNavigationRequest req)
    {
        await EnsureInitializedAsync();
        if (!string.IsNullOrWhiteSpace(req.VideoUrl))
        {
            QuickPlayUrl = req.VideoUrl;
            await QuickParseAndPlayAsync();
            return;
        }
        if (!string.IsNullOrWhiteSpace(req.SearchQuery))
        {
            VideoFilterText = req.SearchQuery;
        }
    }

    [RelayCommand]
    private async Task RefreshFeedAsync()
    {
        if (SelectedSource is not null)
            await LoadSourceFeedAsync(SelectedSource, forceRefresh: true);
    }

    [RelayCommand]
    private void TogglePlayerMode(string mode)
    {
        UseWebPageMode = string.Equals(mode, "web", StringComparison.OrdinalIgnoreCase);
    }

    [RelayCommand]
    private async Task QuickParseAndPlayAsync()
    {
        var raw = (QuickPlayUrl ?? "").Trim();
        if (string.IsNullOrWhiteSpace(raw)) return;
        IsBusy = true;
        StatusBanner = "正在多引擎解析目标链接...";
        try
        {
            var entry = await _feedService.ResolveSingleUrlAsync(raw, "快捷直连解析", CancellationToken.None);
            if (entry is not null)
            {
                var card = new MediaVideoCardVm(entry);
                await Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    _allVideos.Insert(0, card);
                    ApplyVideoFilter();
                    SelectedVideo = card;
                });
                _ = card.LoadThumbnailAsync(_shell.ApiClient, _thumbCache, CancellationToken.None);
            }
        }
        catch (Exception ex)
        {
            StatusBanner = $"解析失败：{ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task AddCustomSourceAsync()
    {
        var url = (NewSourceUrl ?? "").Trim();
        var name = (NewSourceName ?? "").Trim();
        if (string.IsNullOrWhiteSpace(url)) return;

        var plat = NewSourcePlatform == "auto" ? MediaFeedService.InferPlatform(url) : NewSourcePlatform;
        if (string.IsNullOrWhiteSpace(name))
            name = plat == "bilibili" ? $"B站自定义 ({url})" : plat == "youtube" ? $"YouTube ({url})" : url;

        var cfg = new CustomMediaSourceConfig
        {
            Id = "custom-" + Guid.NewGuid().ToString("N")[..8],
            Name = name,
            Platform = plat,
            Game = "all",
            FeedUrl = url
        };
        _shell.Settings.Current.CustomMediaSources.Add(cfg);
        _shell.Settings.Save();

        var vm = new MediaSourceVm(new MediaSourceDescriptor
        {
            Id = cfg.Id,
            Name = cfg.Name,
            Platform = cfg.Platform,
            Game = cfg.Game,
            FeedUrl = cfg.FeedUrl,
            IsOfficial = false
        });
        Sources.Add(vm);
        NewSourceName = "";
        NewSourceUrl = "";
        SelectedSource = vm;
        await LoadSourceFeedAsync(vm, forceRefresh: true);
    }

    [RelayCommand]
    private void RemoveCustomSource(MediaSourceVm? vm)
    {
        if (vm is null || vm.IsOfficial) return;
        _shell.Settings.Current.CustomMediaSources.RemoveAll(c => string.Equals(c.Id, vm.Id, StringComparison.OrdinalIgnoreCase));
        _shell.Settings.Save();
        Sources.Remove(vm);
        if (ReferenceEquals(SelectedSource, vm) && Sources.Count > 0)
            SelectedSource = Sources[0];
    }

    [RelayCommand]
    private void OpenInExternalBrowser()
    {
        if (string.IsNullOrWhiteSpace(ActiveWatchUrl)) return;
        try
        {
            Process.Start(new ProcessStartInfo(ActiveWatchUrl) { UseShellExecute = true });
        }
        catch { }
    }

    private async Task LoadSourceFeedAsync(MediaSourceVm src, bool forceRefresh, CancellationToken externalCt = default)
    {
        _feedCts?.Cancel();
        _feedCts = CancellationTokenSource.CreateLinkedTokenSource(externalCt);
        var ct = _feedCts.Token;

        IsBusy = true;
        StatusBanner = $"正在获取 {src.Name} 最新影片列表...";
        try
        {
            var items = await _feedService.FetchFeedAsync(src.Model, forceRefresh, ct);
            if (ct.IsCancellationRequested) return;

            var cards = items.Select(i => new MediaVideoCardVm(i)).ToList();
            await Application.Current.Dispatcher.InvokeAsync(() =>
            {
                _allVideos.Clear();
                _allVideos.AddRange(cards);
                ApplyVideoFilter();
                if (cards.Count > 0 && SelectedVideo is null)
                    SelectedVideo = cards[0];
                StatusBanner = cards.Count > 0
                    ? $"{src.Name} · 已载入 {cards.Count} 条影片"
                    : $"{src.Name} · 当前频道暂无抓取到新条目（可切换网页模式或点击右侧刷新）";
            });

            await Task.WhenAll(cards.Take(20).Select(c => c.LoadThumbnailAsync(_shell.ApiClient, _thumbCache, ct)));
            if (!ct.IsCancellationRequested && cards.Count > 20)
                _ = Task.WhenAll(cards.Skip(20).Select(c => c.LoadThumbnailAsync(_shell.ApiClient, _thumbCache, ct)));
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            StatusBanner = $"载入频道失败：{ex.Message}";
        }
        finally
        {
            if (!ct.IsCancellationRequested)
                await Application.Current.Dispatcher.InvokeAsync(() => IsBusy = false);
        }
    }

    private async Task PlayVideoAsync(MediaVideoCardVm card)
    {
        _playCts?.Cancel();
        _playCts = new CancellationTokenSource();
        var ct = _playCts.Token;

        await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            ActivePlayerTitle = card.Title;
            ActivePlayerSubTitle = $"{card.PlatformBadge} · {card.MetaLine}";
            ActiveWatchUrl = card.WatchUrl;
        });

        if (UseWebPageMode)
        {
            await Application.Current.Dispatcher.InvokeAsync(() => PlayerNavigateRequested?.Invoke(card.WatchUrl, false));
            return;
        }

        // For YouTube videos in Theater mode, prefer crisp HTML5 direct stream via YoutubeExplode (bypasses embed locks & ads)
        if (string.Equals(card.Platform, "youtube", StringComparison.OrdinalIgnoreCase))
        {
            var streamUrl = await _feedService.TryGetDirectYoutubeStreamUrlAsync(card.WatchUrl, ct);
            if (!ct.IsCancellationRequested && !string.IsNullOrWhiteSpace(streamUrl))
            {
                var html = BuildHtmlVideoPlayer(streamUrl, card.Title);
                await Application.Current.Dispatcher.InvokeAsync(() => PlayerNavigateRequested?.Invoke(html, true));
                return;
            }
        }

        if (!ct.IsCancellationRequested)
            await Application.Current.Dispatcher.InvokeAsync(() => PlayerNavigateRequested?.Invoke(card.EmbedUrl, false));
    }

    private static string BuildHtmlVideoPlayer(string streamUrl, string title)
    {
        var safeUrl = System.Net.WebUtility.HtmlEncode(streamUrl);
        var safeTitle = System.Net.WebUtility.HtmlEncode(title);
        return $$"""
        <!DOCTYPE html>
        <html>
        <head>
        <meta charset="utf-8" />
        <title>{{safeTitle}}</title>
        <style>
          html, body { margin:0; padding:0; width:100%; height:100%; background:#070B12; overflow:hidden; display:flex; align-items:center; justify-content:center; }
          video { width:100%; height:100%; object-fit:contain; outline:none; background:#000; }
        </style>
        </head>
        <body>
          <video src="{{safeUrl}}" controls autoplay playsinline></video>
        </body>
        </html>
        """;
    }

    private void ApplyVideoFilter()
    {
        var q = (VideoFilterText ?? "").Trim();
        IEnumerable<MediaVideoCardVm> seq = _allVideos;
        if (!string.IsNullOrWhiteSpace(q))
            seq = seq.Where(v => v.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                                 v.Author.Contains(q, StringComparison.OrdinalIgnoreCase));
        FilteredVideos.Clear();
        foreach (var v in seq) FilteredVideos.Add(v);
    }

    public void ClearSessionMemory()
    {
        _feedCts?.Cancel();
        _playCts?.Cancel();
        _thumbCache.Clear();
    }
}
