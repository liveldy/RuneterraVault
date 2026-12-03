using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RuneterraVault.App.Services;
using RuneterraVault.Core.Modular;
using RuneterraVault.Core.Services;
using RuneterraVault.Modules.Lol;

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

    public ShellViewModel()
    {
        _settings = new AppSettingsStore();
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
            ShowToast = (title, msg) => Application.Current.Dispatcher.Invoke(() => ShowToastMessage(title, msg))
        };

        // Register built-in modules (future modules plug in right here)
        _registry.Register(new LolVaultModule());
        foreach (var m in _registry.Modules)
            Modules.Add(new ModuleNavItem(m));

        _shellContext = context;
        if (Modules.Count > 0)
            ActivateModule(Modules[0]);
    }

    private readonly VaultShellContext _shellContext;

    public ObservableCollection<ModuleNavItem> Modules { get; } = new();

    [ObservableProperty] private IVaultModule? _activeModule;
    [ObservableProperty] private object? _activeView;
    [ObservableProperty] private bool _isHubSelected;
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
    [ObservableProperty] private string _profileSubLine = "本地模式 · 点击登录 Holos 账号即可云端跨设备同步语音备注";
    [ObservableProperty] private string _accountInitial = "G";
    [ObservableProperty] private int _localNoteCount;
    [ObservableProperty] private string _noteSyncStatusText = "仅保存于本地";

    public ObservableCollection<RemoteVoiceNoteRecord> AccountNotesPreview { get; } = new();

    [ObservableProperty] private bool _isToastVisible;
    [ObservableProperty] private string _toastTitle = "";
    [ObservableProperty] private string _toastDetail = "";

    public bool IsLightTheme => !IsDarkTheme;
    public string ThemeToggleTooltip => IsDarkTheme ? "切换到浅色主题" : "切换到深色主题";
    public string ServerOrigin => _settings.Current.ServerBaseUrl;
    public string HolosOrigin => _settings.Current.HolosOrigin;

    public async Task InitializeAsync()
    {
        RefreshProfileNotes();
        await CheckVersionAsync(silent: true);
        if (_auth.IsSignedIn)
        {
            await SyncNotesInternalAsync(silent: true);
        }
    }

    [RelayCommand]
    private void ActivateModule(ModuleNavItem? item)
    {
        if (item is null) return;
        IsHubSelected = false;
        foreach (var m in Modules) m.IsSelected = ReferenceEquals(m, item);

        var module = item.Module;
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
    private void OpenModuleHub()
    {
        foreach (var m in Modules) m.IsSelected = false;
        IsHubSelected = true;
        ActiveModule = null;
        ActiveView = null;
    }

    [RelayCommand]
    private void ToggleTheme()
    {
        IsDarkTheme = !IsDarkTheme;
        var name = IsDarkTheme ? "Dark" : "Light";
        _settings.Current.Theme = name;
        _settings.Save();
        ThemeService.Apply(name);
    }

    [RelayCommand]
    private void OpenProfile()
    {
        RefreshProfileNotes();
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
            RefreshProfileNotes();
            NoteSyncStatusText = _auth.IsSignedIn
                ? $"已与 Holos 云端同步 ({total} 条备注 · 上传 {pushed} · 拉取 {pulled})"
                : $"访客本地缓存 ({total} 条备注 · 登录后可跨设备同步)";
            if (!silent)
                ShowToastMessage("备注同步完成", NoteSyncStatusText);
        }
        catch (Exception ex)
        {
            if (!silent) ShowToastMessage("备注同步失败", ex.Message);
        }
    }

    public void RefreshProfileNotes()
    {
        var list = _noteStore.ListOrdered();
        LocalNoteCount = list.Count;
        Application.Current.Dispatcher.Invoke(() =>
        {
            AccountNotesPreview.Clear();
            foreach (var item in list.Take(120))
                AccountNotesPreview.Add(item);
        });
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
            NoteSyncStatusText = "已登录 Holos · 支持云端同步备注";
        }
        else
        {
            AccountLabel = "个人中心";
            ProfileDisplayName = "离线访客 (Guest)";
            ProfileSubLine = "登录 Holos 后，您的所有音频备注将跟随账号安全保存并云端同步";
            AccountInitial = "V";
            NoteSyncStatusText = "当前为访客本地保存模式";
        }
        RefreshProfileNotes();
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

    public void Dispose()
    {
        foreach (var m in _registry.Modules)
            m.Dispose();
        _api.Dispose();
    }
}
