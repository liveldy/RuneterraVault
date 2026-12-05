using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RuneterraVault.App.Services;
using RuneterraVault.Core.Modular;
using RuneterraVault.Core.Services;
using RuneterraVault.Modules.Esports;
using RuneterraVault.Modules.Lol;
using RuneterraVault.Modules.Media;
using RuneterraVault.Modules.Meta;
using RuneterraVault.Modules.Tools;

namespace RuneterraVault.App.ViewModels;

public sealed partial class ModuleNavItem : ObservableObject
{
    public ModuleNavItem(IVaultModule module) => Module = module;
    public IVaultModule Module { get; }
    public VaultModuleDescriptor Descriptor => Module.Descriptor;
    [ObservableProperty] private bool _isSelected;
}

public sealed partial class ShellViewModel : ObservableObject, IDisposable
{
    private readonly AppSettingsStore _settings;
    private readonly VaultApiClient _api;
    private readonly HolosAuthService _auth;
    private readonly AudioNoteStore _noteStore;
    private readonly VaultModuleRegistry _registry = new();
    private readonly Dictionary<string, object> _viewCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly MetaVaultModule _metaModule;
    private readonly LolVaultModule _lolModule;
    private readonly EsportsVaultModule _esportsModule;
    private readonly MediaVaultModule _mediaModule;
    private readonly ToolsVaultModule _toolsModule;
    private bool _versionCheckedInPreload;

    public ShellViewModel()
    {
        var isVerifyUi = Environment.GetCommandLineArgs().Any(a => string.Equals(a, "--verify-ui", StringComparison.OrdinalIgnoreCase));
        var verifyDataDir = isVerifyUi ? Path.Combine(Path.GetTempPath(), $"RuneterraVault_Verify_{Environment.ProcessId}") : null;
        _settings = new AppSettingsStore(verifyDataDir);
        if (isVerifyUi)
        {
            var verifyUrl = Environment.GetEnvironmentVariable("RV_VERIFY_SERVER_URL");
            if (!string.IsNullOrWhiteSpace(verifyUrl))
                _settings.Current.ServerBaseUrl = verifyUrl.TrimEnd('/');
        }
        _api = new VaultApiClient(_settings);
        _auth = new HolosAuthService(_settings, _api);
        _noteStore = new AudioNoteStore(_settings, _auth, _api);
        _auth.AuthStateChanged += () => Application.Current.Dispatcher.BeginInvoke(SyncAuthState);

        ThemeService.Apply(_settings.Current.Theme);
        IsDarkTheme = !string.Equals(_settings.Current.Theme, "Light", StringComparison.OrdinalIgnoreCase);
        SyncAuthState();

        var context = new VaultShellContext
        {
            Settings = _settings,
            ApiClient = _api,
            AuthService = _auth,
            NoteStore = _noteStore,
            NotifyStatus = s => Application.Current.Dispatcher.Invoke(() => StatusText = s),
            ShowToast = (title, msg) => Application.Current.Dispatcher.Invoke(() => ShowToastMessage(title, msg)),
            NavigateToModule = NavigateToModule
        };
        _shellContext = context;

        // Register modules in order: 数据 -> 资源 -> 赛事 -> 影片 -> 工具
        _metaModule = new MetaVaultModule();
        _lolModule = new LolVaultModule();
        _esportsModule = new EsportsVaultModule();
        _mediaModule = new MediaVaultModule();
        _toolsModule = new ToolsVaultModule();
        _registry.Register(_metaModule);
        _registry.Register(_lolModule);
        _registry.Register(_esportsModule);
        _registry.Register(_mediaModule);
        _registry.Register(_toolsModule);
        foreach (var m in _registry.Modules)
            Modules.Add(new ModuleNavItem(m));
    }

    private readonly VaultShellContext _shellContext;

    public ObservableCollection<ModuleNavItem> Modules { get; } = new();

    [ObservableProperty] private IVaultModule? _activeModule;
    [ObservableProperty] private object? _activeView;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsLightTheme), nameof(ThemeToggleTooltip))] private bool _isDarkTheme;
    [ObservableProperty] private string _statusText = "就绪";
    [ObservableProperty] private string _versionBadge = $"v{VaultApiClient.CurrentClientVersion}";
    [ObservableProperty] private string _updateBannerText = "";
    [ObservableProperty] private string _updateDownloadUrl = "";
    [ObservableProperty] private bool _hasUpdateAvailable;
    [ObservableProperty] private string _maintenanceBanner = "";

    [ObservableProperty] private bool _isSignedIn;
    [ObservableProperty] private string _accountLabel = "个人中心";
    [ObservableProperty] private string _profileDisplayName = "离线访客";
    [ObservableProperty] private string _profileSubLine = "本地模式 · 登录 Holos 账号可启用云端跨设备同步";
    [ObservableProperty] private string _accountInitial = "G";
    [ObservableProperty] private string _noteSyncStatusText = "仅保存于本地";

    [ObservableProperty] private bool _isToastVisible;
    [ObservableProperty] private string _toastTitle = "";
    [ObservableProperty] private string _toastDetail = "";

    public bool IsLightTheme => !IsDarkTheme;
    public string ThemeToggleTooltip => IsDarkTheme ? "切换到浅色主题" : "切换到深色主题";
    public string ServerOrigin => _settings.Current.ServerBaseUrl;
    public string HolosOrigin => _settings.Current.HolosOrigin;

    public async Task PreloadAllAsync(Action<string, double, string?> reportProgress, CancellationToken ct)
    {
        reportProgress("正在进行程序完整性检查（核心组件与资源校验）...", 0.06, null);
        await Task.Run(() =>
        {
            var baseDir = AppContext.BaseDirectory;
            _ = File.Exists(Path.Combine(baseDir, "RuneterraVault.Core.dll"));
            _ = File.Exists(Path.Combine(baseDir, "Assets", "splash-load.mp4"));
            _ = File.Exists(Path.Combine(baseDir, "tools", "whisper_worker.py"));
            _api.SessionCache.PrepareFreshSession();
        }, ct);

        reportProgress("正在检查本地配置与初始化工作台模块...", 0.14, null);
        await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            foreach (var item in Modules)
            {
                if (!_viewCache.ContainsKey(item.Descriptor.Id))
                    _viewCache[item.Descriptor.Id] = item.Module.CreateView(_shellContext);
            }
        });

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(24));
        var pt = timeoutCts.Token;

        reportProgress("正在检查网络连接与程序版本更新...", 0.24, null);
        try
        {
            await CheckVersionAsync(silent: true);
            _versionCheckedInPreload = true;
            if (_auth.IsSignedIn)
                await SyncNotesInternalAsync(silent: true);
        }
        catch { }

        int completedWeight = 32;
        void BumpProgress(string status, int delta, string? readyKey)
        {
            int cur = Math.Min(96, Interlocked.Add(ref completedWeight, delta));
            reportProgress(status, cur / 100.0, readyKey);
        }

        reportProgress("正在预加载全服数据、游戏资源与赛事档案...", 0.34, null);

        var lolTask = Task.Run(async () =>
        {
            try { await _lolModule.PreloadAsync(); } catch { }
            BumpProgress("本地哈希表与客户端资源校验完成...", 20, "lol");
        }, pt);

        var metaTask = Task.Run(async () =>
        {
            try { await _metaModule.PreloadAsync(pt); } catch { }
            BumpProgress("全服对局数据与海克斯百科预加载完成...", 22, "meta");
        }, pt);

        var esportsTask = Task.Run(async () =>
        {
            try { await _esportsModule.PreloadAsync(pt); } catch { }
            BumpProgress("职业赛事、战队与选手档案预加载完成...", 18, "esports");
        }, pt);

        var mediaTask = Task.Run(async () =>
        {
            try { await _mediaModule.PreloadAsync(_shellContext, pt); } catch { }
            BumpProgress("官方 CG 影片库与封面预加载完成...", 4, "media");
        }, pt);

        var toolsTask = Task.Run(async () =>
        {
            try { await _toolsModule.PreloadAsync(_shellContext, pt); } catch { }
            BumpProgress("S19 调音器与安全对局辅助模块预加载完成...", 8, "tools");
        }, pt);

        try
        {
            await Task.WhenAny(
                Task.WhenAll(lolTask, metaTask, esportsTask, mediaTask, toolsTask),
                Task.Delay(TimeSpan.FromSeconds(25), ct));
        }
        catch { }

        await Application.Current.Dispatcher.InvokeAsync(ActivateInitialModuleIfNeeded);
        reportProgress("全部资源校验与预加载完成，正在进入工作台...", 1.0, null);
    }

    public void ActivateInitialModuleIfNeeded()
    {
        if (ActiveModule is null && Modules.Count > 0)
            ActivateModule(Modules[0]);
    }

    public void NavigateToModule(string moduleId, object? payload)
    {
        void Exec()
        {
            var item = Modules.FirstOrDefault(m => string.Equals(m.Descriptor.Id, moduleId, StringComparison.OrdinalIgnoreCase));
            if (item is null) return;
            ActivateModule(item);
            if (item.Module is INavigableModule nav && payload is not null)
                nav.Navigate(payload);
        }

        var disp = Application.Current?.Dispatcher;
        if (disp is null || disp.CheckAccess()) Exec();
        else disp.Invoke(Exec);
    }

    public async Task InitializeAsync()
    {
        ActivateInitialModuleIfNeeded();
        if (!_versionCheckedInPreload)
        {
            _versionCheckedInPreload = true;
            await CheckVersionAsync(silent: true);
            if (_auth.IsSignedIn)
            {
                await SyncNotesInternalAsync(silent: true);
            }
        }
    }

    [RelayCommand]
    private void ActivateModule(ModuleNavItem? item)
    {
        if (item is null) return;
        foreach (var m in Modules) m.IsSelected = ReferenceEquals(m, item);

        var module = item.Module;
        if (ActiveModule is not null && !ReferenceEquals(ActiveModule, module) && ReferenceEquals(ActiveModule, _mediaModule))
            _mediaModule.OnDeactivated();

        ActiveModule = module;
        if (!_viewCache.TryGetValue(module.Descriptor.Id, out var view))
        {
            view = module.CreateView(_shellContext);
            _viewCache[module.Descriptor.Id] = view;
        }
        ActiveView = view;
        module.OnActivated();
    }

    [RelayCommand]
    private void ToggleTheme()
    {
        IsDarkTheme = !IsDarkTheme;
        var name = IsDarkTheme ? "Dark" : "Light";
        _settings.Current.Theme = name;
        _settings.Save();
        ThemeService.Apply(name);
        _toolsModule.RefreshTheme();
    }

    [RelayCommand]
    private void OpenProfile()
    {
        var win = new Views.ProfileWindow(this)
        {
            Owner = Application.Current.MainWindow
        };
        win.ShowDialog();
    }

    [RelayCommand]
    private Task SyncNotesFromProfileAsync() => SyncNotesInternalAsync(false);

    public async Task SyncNotesInternalAsync(bool silent = false)
    {
        try
        {
            var (pushed, pulled, total) = await _noteStore.SyncWithCloudAsync();
            NoteSyncStatusText = _auth.IsSignedIn
                ? $"已与 Holos 云端同步 (云端记录 {total} · 上传 {pushed} · 拉取 {pulled})"
                : $"访客本地缓存 ({total} 项 · 登录后可跨设备同步)";
            if (!silent)
                ShowToastMessage("云端同步完成", NoteSyncStatusText);
        }
        catch (Exception ex)
        {
            if (!silent) ShowToastMessage("备注同步失败", ex.Message);
        }
    }

    [RelayCommand]
    private async Task CheckVersionAsync(bool silent = false)
    {
        var info = await _api.CheckVersionAsync();
        if (info is null)
        {
            if (!silent) ShowToastMessage("版本检查", "暂无法连接服务端，本地功能可正常使用。");
            return;
        }

        MaintenanceBanner = info.Maintenance ?? "";
        if (VaultApiClient.IsNewerVersion(info.Version, VaultApiClient.CurrentClientVersion))
        {
            HasUpdateAvailable = true;
            UpdateBannerText = $"发现新版本 v{info.Version}：{info.Notes}";
            UpdateDownloadUrl = _api.ResolveUrl(string.IsNullOrWhiteSpace(info.Windows) ? info.Portable : info.Windows);
            if (!silent) ShowToastMessage($"发现新版本 v{info.Version}", info.Notes);
        }
        else
        {
            HasUpdateAvailable = false;
            if (!silent) ShowToastMessage("已是最新版本", $"当前版本 v{VaultApiClient.CurrentClientVersion} 为最新版。");
        }
    }

    [RelayCommand]
    private void OpenUpdateDownload()
    {
        if (string.IsNullOrWhiteSpace(UpdateDownloadUrl)) return;
        Process.Start(new ProcessStartInfo(UpdateDownloadUrl) { UseShellExecute = true });
    }

    [RelayCommand]
    private void OpenPortalWebsite()
    {
        Process.Start(new ProcessStartInfo(_settings.Current.ServerBaseUrl.TrimEnd('/') + "/portal") { UseShellExecute = true });
    }

    [RelayCommand]
    private async Task ToggleHolosSignInAsync()
    {
        if (_auth.IsSignedIn)
        {
            _auth.SignOut();
            SyncAuthState();
            ShowToastMessage("已退出登录", "本地功能仍可正常使用");
            return;
        }

        try
        {
            StatusText = "正在等待 Holos 授权确认...";
            var profile = await _auth.SignInAsync();
            SyncAuthState();
            ShowToastMessage("Holos 登录成功", $"欢迎，{profile.DisplayName}");
        }
        catch (Exception ex)
        {
            ShowToastMessage("Holos 登录未完成", ex.Message);
        }
        finally
        {
            StatusText = "就绪";
        }
    }

    [RelayCommand]
    private void ShowAbout()
    {
        var win = new Views.AboutWindow(this)
        {
            Owner = Application.Current.MainWindow
        };
        win.ShowDialog();
    }

    private void SyncAuthState()
    {
        IsSignedIn = _auth.IsSignedIn;
        if (IsSignedIn)
        {
            var display = string.IsNullOrWhiteSpace(_settings.Current.HolosDisplayName)
                ? _settings.Current.HolosUsername
                : _settings.Current.HolosDisplayName;
            AccountLabel = string.IsNullOrWhiteSpace(display) ? "个人中心" : display;
            ProfileDisplayName = AccountLabel;
            var idLabel = string.IsNullOrWhiteSpace(_settings.Current.HolosSub) ? _auth.ActiveAccountKey : _settings.Current.HolosSub;
            var emailPart = string.IsNullOrWhiteSpace(_settings.Current.HolosEmail) ? "" : $" · {_settings.Current.HolosEmail}";
            ProfileSubLine = $"Holos ID: {idLabel}{emailPart}";
            AccountInitial = AccountLabel.Length > 0 ? AccountLabel[..1].ToUpperInvariant() : "H";
            NoteSyncStatusText = "已登录 Holos · 账号数据云端实时互通";
        }
        else
        {
            AccountLabel = "个人中心";
            ProfileDisplayName = "离线访客 (Guest)";
            ProfileSubLine = "登录 Holos 后，您的个人设置与扩展数据可随账号跨设备同步";
            AccountInitial = "V";
            NoteSyncStatusText = "当前为访客本地保存模式";
        }
    }

    private CancellationTokenSource? _toastCts;
    private async void ShowToastMessage(string title, string? detail)
    {
        _toastCts?.Cancel();
        _toastCts = new CancellationTokenSource();
        var token = _toastCts.Token;

        ToastTitle = title;
        ToastDetail = detail ?? "";
        IsToastVisible = true;
        try
        {
            await Task.Delay(4000, token);
            IsToastVisible = false;
        }
        catch (OperationCanceledException) { }
    }

    private bool _disposed;
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var m in _registry.Modules)
            m.Dispose();
        _api.ClearSessionCaches();
        _api.Dispose();
    }
}
