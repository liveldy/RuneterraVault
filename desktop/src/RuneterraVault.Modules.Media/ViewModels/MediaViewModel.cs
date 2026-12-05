using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RuneterraVault.Core.Modular;
using RuneterraVault.Core.Services;

namespace RuneterraVault.Modules.Media.ViewModels;

public sealed partial class MediaCategoryVm : ObservableObject
{
    public string Key { get; }
    public string Label { get; }
    [ObservableProperty] private bool _isSelected;

    public MediaCategoryVm(string key, string label, bool isSelected = false)
    {
        Key = key;
        Label = label;
        _isSelected = isSelected;
    }
}

public sealed partial class MediaVideoCardVm : ObservableObject
{
    public MediaVideoDto Model { get; }
    public MediaVideoCardVm(MediaVideoDto model) => Model = model;

    public string Id => Model.Id;
    public string TitleZh => Model.TitleZh;
    public string TitleEn => Model.TitleEn;
    public string Category => Model.Category;
    public string CategoryZh => Model.CategoryZh;
    public string PublishedAt => Model.PublishedAt;
    public string DurationText
    {
        get
        {
            int m = Math.Max(0, Model.DurationSec) / 60;
            int s = Math.Max(0, Model.DurationSec) % 60;
            return $"{m:D2}:{s:D2}";
        }
    }

    [ObservableProperty] private BitmapSource? _coverBitmap;

    public async Task LoadCoverAsync(VaultApiClient api, ConcurrentDictionary<string, BitmapSource> memCache, CancellationToken ct = default)
    {
        if (CoverBitmap is not null) return;
        if (memCache.TryGetValue(Model.Id, out var hit))
        {
            await Application.Current.Dispatcher.InvokeAsync(() => CoverBitmap = hit);
            return;
        }
        var bytes = await api.GetMediaCoverBytesAsync(Model.CoverUrl, ct).ConfigureAwait(false);
        if (bytes is null || bytes.Length < 256 || ct.IsCancellationRequested) return;
        var bmp = await Task.Run(() =>
        {
            try
            {
                using var ms = new MemoryStream(bytes, writable: false);
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.DecodePixelWidth = 480;
                bi.StreamSource = ms;
                bi.EndInit();
                bi.Freeze();
                return bi;
            }
            catch
            {
                return null;
            }
        }, ct).ConfigureAwait(false);
        if (bmp is not null)
        {
            memCache[Model.Id] = bmp;
            await Application.Current.Dispatcher.InvokeAsync(() => CoverBitmap = bmp);
        }
    }
}

public sealed partial class MediaViewModel : ObservableObject, IDisposable
{
    private readonly VaultShellContext _shell;
    private readonly string _clientId = "rv-" + Guid.NewGuid().ToString("N")[..10];
    private readonly ConcurrentDictionary<string, BitmapSource> _coverCache = new();
    private readonly List<MediaVideoCardVm> _allVideos = new();
    private readonly DispatcherTimer _heartbeatTimer;
    private CancellationTokenSource? _prepareCts;
    private bool _initialized;
    private bool _disposed;

    public event Action<string, string>? StreamReadyRequested;
    public event Action? StreamCloseRequested;

    public MediaViewModel(VaultShellContext shell)
    {
        _shell = shell;
        Categories =
        [
            new("all", "全部 CG", true),
            new("season", "赛季 CG"),
            new("hero", "英雄 CG"),
            new("lore", "符文之地"),
            new("music", "音乐动画"),
            new("arcane", "双城之战")
        ];
        SelectedCategory = Categories[0];

        _heartbeatTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(45) };
        _heartbeatTimer.Tick += async (_, _) =>
        {
            var id = ActiveVideo?.Id;
            if (!string.IsNullOrWhiteSpace(id) && IsPlayerOpen)
                await _shell.ApiClient.SendMediaHeartbeatAsync(id, _clientId).ConfigureAwait(false);
        };
    }

    public IReadOnlyList<MediaCategoryVm> Categories { get; }
    public ObservableCollection<MediaVideoCardVm> FilteredVideos { get; } = new();

    [ObservableProperty] private MediaCategoryVm _selectedCategory;
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private string _countBadge = "0 部";
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isPlayerOpen;
    [ObservableProperty] private MediaVideoCardVm? _activeVideo;
    [ObservableProperty] private bool _isPreparing;
    [ObservableProperty] private bool _isStreamReady;
    [ObservableProperty] private double _prepareProgress;
    [ObservableProperty] private string _prepareStatusText = "";
    [ObservableProperty] private string _activeQualityBadge = "";
    [ObservableProperty] private string _prepareErrorText = "";

    [RelayCommand]
    private void SelectCategory(MediaCategoryVm? category)
    {
        if (category is null) return;
        foreach (var c in Categories) c.IsSelected = ReferenceEquals(c, category);
        SelectedCategory = category;
    }

    partial void OnSelectedCategoryChanged(MediaCategoryVm value) => ApplyFilter();
    partial void OnSearchTextChanged(string value) => ApplyFilter();

    public Task EnsureInitializedAsync(CancellationToken ct = default) =>
        _initialized ? Task.CompletedTask : PreloadAsync(ct);

    public async Task PreloadAsync(CancellationToken ct = default)
    {
        if (_initialized) return;
        await LoadCatalogInternalAsync(false, ct).ConfigureAwait(false);
    }

    [RelayCommand]
    private Task RefreshCatalogAsync() => LoadCatalogInternalAsync(true, CancellationToken.None);

    private async Task LoadCatalogInternalAsync(bool forceRefresh, CancellationToken ct)
    {
        await Application.Current.Dispatcher.InvokeAsync(() => IsLoading = true);
        try
        {
            var cat = await _shell.ApiClient.GetMediaVideosAsync(forceRefresh, ct).ConfigureAwait(false);
            if (cat?.Items is null) return;
            var cards = cat.Items.Select(x => new MediaVideoCardVm(x)).ToList();

            await Application.Current.Dispatcher.InvokeAsync(() =>
            {
                _allVideos.Clear();
                _allVideos.AddRange(cards);
                ApplyFilter();
                _initialized = true;
            });

            // Warm initial viewport cover thumbnails from server resident cache
            var firstBatch = cards.Take(18).Select(c => c.LoadCoverAsync(_shell.ApiClient, _coverCache, ct));
            await Task.WhenAll(firstBatch).ConfigureAwait(false);
            _ = Task.Run(async () =>
            {
                using var sem = new SemaphoreSlim(6, 6);
                await Task.WhenAll(cards.Skip(18).Select(async c =>
                {
                    await sem.WaitAsync(ct).ConfigureAwait(false);
                    try { await c.LoadCoverAsync(_shell.ApiClient, _coverCache, ct).ConfigureAwait(false); }
                    finally { sem.Release(); }
                })).ConfigureAwait(false);
            }, ct);
        }
        finally
        {
            await Application.Current.Dispatcher.InvokeAsync(() => IsLoading = false);
        }
    }

    private void ApplyFilter()
    {
        var key = SelectedCategory?.Key ?? "all";
        var q = (SearchText ?? "").Trim();
        var filtered = _allVideos.Where(v =>
            (key == "all" || string.Equals(v.Category, key, StringComparison.OrdinalIgnoreCase)) &&
            (string.IsNullOrEmpty(q) ||
             v.TitleZh.Contains(q, StringComparison.OrdinalIgnoreCase) ||
             v.TitleEn.Contains(q, StringComparison.OrdinalIgnoreCase))).ToList();

        FilteredVideos.Clear();
        foreach (var item in filtered) FilteredVideos.Add(item);
        CountBadge = $"{filtered.Count} 部";

        foreach (var item in filtered.Take(24))
        {
            if (item.CoverBitmap is null)
                _ = item.LoadCoverAsync(_shell.ApiClient, _coverCache);
        }
    }

    [RelayCommand]
    private async Task OpenVideoAsync(MediaVideoCardVm? card)
    {
        if (card is null) return;
        await ClosePlayerInternalAsync(notifyPrevious: true).ConfigureAwait(false);

        _prepareCts?.Cancel();
        _prepareCts = new CancellationTokenSource();
        var ct = _prepareCts.Token;

        await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            ActiveVideo = card;
            IsPlayerOpen = true;
            IsPreparing = true;
            IsStreamReady = false;
            PrepareProgress = 2;
            ActiveQualityBadge = "";
            PrepareErrorText = "";
            PrepareStatusText = "正在向服务器请求最高清晰度片源...";
        });

        _heartbeatTimer.Start();

        try
        {
            var resp = await _shell.ApiClient.PrepareMediaVideoAsync(card.Id, _clientId, ct).ConfigureAwait(false);
            if (ct.IsCancellationRequested) return;
            if (resp is null)
            {
                await Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    IsPreparing = false;
                    PrepareErrorText = "无法连接服务器拉取视频流";
                });
                return;
            }

            while (!ct.IsCancellationRequested && resp.Status is "downloading" or "muxing")
            {
                var pct = Math.Clamp(resp.Progress, 1, 99);
                var statusMsg = resp.Status == "muxing"
                    ? $"正在封装最高清晰度音视频流 ({pct:F0}%)..."
                    : $"服务器正在缓存最高画质视频 ({pct:F0}%)...";
                await Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    PrepareProgress = pct;
                    PrepareStatusText = statusMsg;
                });

                await Task.Delay(900, ct).ConfigureAwait(false);
                resp = await _shell.ApiClient.GetMediaVideoStatusAsync(card.Id, ct).ConfigureAwait(false);
                if (resp is null)
                {
                    await Application.Current.Dispatcher.InvokeAsync(() =>
                    {
                        IsPreparing = false;
                        PrepareErrorText = "轮询视频缓存进度失败";
                    });
                    return;
                }
            }

            if (ct.IsCancellationRequested) return;

            if (resp.Status == "error")
            {
                await Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    IsPreparing = false;
                    PrepareErrorText = string.IsNullOrWhiteSpace(resp.Message) ? "视频拉取失败" : resp.Message;
                });
                return;
            }

            if (resp.Status == "ready" && !string.IsNullOrWhiteSpace(resp.StreamUrl))
            {
                var fullUrl = _shell.ApiClient.ResolveMediaAbsoluteUrl(resp.StreamUrl);
                var sep = fullUrl.Contains('?') ? "&" : "?";
                fullUrl += $"{sep}client_id={Uri.EscapeDataString(_clientId)}";

                await Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    PrepareProgress = 100;
                    IsPreparing = false;
                    IsStreamReady = true;
                    ActiveQualityBadge = string.IsNullOrWhiteSpace(resp.Quality) ? "最高画质" : resp.Quality;
                    StreamReadyRequested?.Invoke(fullUrl, card.TitleZh);
                });
            }
        }
        catch (OperationCanceledException) { }
    }

    [RelayCommand]
    private Task ClosePlayerAsync() => ClosePlayerInternalAsync(notifyPrevious: true);

    public void NotifyDeactivatedOrClosing()
    {
        if (IsPlayerOpen || ActiveVideo is not null)
            _ = ClosePlayerInternalAsync(notifyPrevious: true);
    }

    private async Task ClosePlayerInternalAsync(bool notifyPrevious)
    {
        _heartbeatTimer.Stop();
        try { _prepareCts?.Cancel(); } catch { }

        string? prevId = ActiveVideo?.Id;
        await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            StreamCloseRequested?.Invoke();
            IsPlayerOpen = false;
            IsPreparing = false;
            IsStreamReady = false;
            PrepareProgress = 0;
            PrepareErrorText = "";
            ActiveVideo = null;
        });

        if (notifyPrevious && !string.IsNullOrWhiteSpace(prevId))
            await _shell.ApiClient.CloseMediaVideoAsync(prevId, _clientId).ConfigureAwait(false);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _heartbeatTimer.Stop();
        try { _prepareCts?.Cancel(); } catch { }
        if (ActiveVideo is not null)
            _ = _shell.ApiClient.CloseMediaVideoAsync(ActiveVideo.Id, _clientId);
    }
}
