using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RuneterraVault.Core.Modular;
using RuneterraVault.Core.Services;
using RuneterraVault.Modules.Tools.Services;

namespace RuneterraVault.Modules.Tools.ViewModels;

public sealed partial class ScoutAlertChipVm : ObservableObject
{
    public ScoutAlertTag Model { get; }
    public ScoutAlertChipVm(ScoutAlertTag tag) => Model = tag;
    public string Label => Model.Label;

    public Brush BackgroundBrush => Model.Severity switch
    {
        "Bot" => new SolidColorBrush(Color.FromArgb(65, 232, 64, 87)),
        "HighRisk" => new SolidColorBrush(Color.FromArgb(50, 232, 64, 87)),
        "Carry" => new SolidColorBrush(Color.FromArgb(45, 10, 200, 185)),
        "Tilt" => new SolidColorBrush(Color.FromArgb(48, 249, 115, 22)),
        "Premade" => new SolidColorBrush(Color.FromArgb(48, 56, 189, 248)),
        _ => new SolidColorBrush(Color.FromArgb(36, 148, 163, 184))
    };

    public Brush ForegroundBrush => Model.Severity switch
    {
        "Bot" => new SolidColorBrush(Color.FromRgb(255, 179, 190)),
        "HighRisk" => new SolidColorBrush(Color.FromRgb(251, 113, 133)),
        "Carry" => new SolidColorBrush(Color.FromRgb(56, 226, 212)),
        "Tilt" => new SolidColorBrush(Color.FromRgb(251, 146, 60)),
        "Premade" => new SolidColorBrush(Color.FromRgb(125, 211, 252)),
        _ => new SolidColorBrush(Color.FromRgb(203, 213, 225))
    };
}

public sealed partial class ScoutItemSlotVm : ObservableObject
{
    public LiveItemInfo Model { get; }
    public ScoutItemSlotVm(LiveItemInfo model) => Model = model;
    public string Name => Model.Name;
    public int Count => Model.Count;
    public bool ShowCount => Model.Count > 1;
    public string TooltipText => Model.GoldValue > 0 ? $"{Model.Name} ({Model.GoldValue}G)" : Model.Name;

    [ObservableProperty] private BitmapSource? _icon;

    public async Task LoadIconAsync(ToolsImageCache cache)
    {
        if (string.IsNullOrWhiteSpace(Model.IconUrl)) return;
        var bmp = await cache.GetBitmapAsync(Model.IconUrl, 48).ConfigureAwait(false);
        if (bmp is not null)
            await Application.Current.Dispatcher.InvokeAsync(() => Icon = bmp);
    }
}

public sealed partial class ScoutAugmentChipVm : ObservableObject
{
    public LiveAugmentInfo Model { get; }
    public ScoutAugmentChipVm(LiveAugmentInfo model) => Model = model;
    public string NameZh => Model.NameZh;
    public string TierLabel => Model.TierLabel;
    public bool IsPicked => Model.IsPicked;
    public string StatusBadgeText => Model.IsPicked ? "已选" : "优选";
    public double ChipOpacity => Model.IsPicked ? 1.0 : 0.92;
    public string TierWinText => Model.WinRate > 1.0
        ? $"{(string.IsNullOrWhiteSpace(Model.TierLabel) ? "强化" : Model.TierLabel)} {Model.WinRate:F1}%"
        : (Model.TierLabel ?? "");
    public string TooltipText => Model.IsPicked
        ? (Model.WinRate > 1.0 ? $"[局内已选] {Model.NameZh} ({Model.TierLabel} · 胜率 {Model.WinRate:F1}%)" : $"[局内已选] {Model.NameZh}")
        : (Model.WinRate > 1.0 ? $"[关键推荐] {Model.NameZh} ({Model.TierLabel} · 胜率 {Model.WinRate:F1}%)" : $"[关键推荐] {Model.NameZh}");

    public Brush TierBorderBrush => Model.IsPicked
        ? new SolidColorBrush(Color.FromRgb(10, 200, 185))
        : (Model.TierLabel ?? "").Contains("棱彩")
            ? new SolidColorBrush(Color.FromRgb(192, 132, 252))
            : (Model.TierLabel ?? "").Contains("黄金")
                ? new SolidColorBrush(Color.FromRgb(56, 189, 248))
                : new SolidColorBrush(Color.FromRgb(148, 163, 184));

    public Brush StatusBackgroundBrush => Model.IsPicked
        ? new SolidColorBrush(Color.FromArgb(52, 10, 200, 185))
        : new SolidColorBrush(Color.FromArgb(32, 56, 189, 248));

    public Brush StatusForegroundBrush => Model.IsPicked
        ? new SolidColorBrush(Color.FromRgb(45, 226, 210))
        : new SolidColorBrush(Color.FromRgb(125, 211, 252));

    [ObservableProperty] private BitmapSource? _icon;

    public async Task LoadIconAsync(ToolsImageCache cache)
    {
        if (string.IsNullOrWhiteSpace(Model.IconUrl)) return;
        var bmp = await cache.GetBitmapAsync(Model.IconUrl, 36).ConfigureAwait(false);
        if (bmp is not null)
            await Application.Current.Dispatcher.InvokeAsync(() => Icon = bmp);
    }
}

public sealed partial class ScoutPlayerCardVm : ObservableObject
{
    public ScoutPlayerSummary Model { get; }
    public List<ScoutAlertChipVm> Alerts { get; }
    public List<ScoutItemSlotVm> LiveItems { get; }
    public List<ScoutAugmentChipVm> Augments { get; }

    public ScoutPlayerCardVm(ScoutPlayerSummary model)
    {
        Model = model;
        Alerts = model.Alerts.Select(a => new ScoutAlertChipVm(a)).ToList();
        LiveItems = model.Live.Items.Select(x => new ScoutItemSlotVm(x)).ToList();
        Augments = model.Live.Augments.Select(x => new ScoutAugmentChipVm(x)).ToList();
        TopChampLine = model.TopChampions.Count > 0
            ? string.Join(" · ", model.TopChampions.Select(c => $"{c.NameZh} {c.WinRate:F0}%"))
            : "暂无近场英雄统计";
        StreakText = model.CurrentStreak switch
        {
            >= 2 => $"{model.CurrentStreak}连胜",
            <= -2 => $"{Math.Abs(model.CurrentStreak)}连败",
            _ => "均势"
        };
    }

    public string RiotId => Model.RiotId;
    public string RankLabel => Model.RankLabel;
    public string ChampName => string.IsNullOrWhiteSpace(Model.AssignedChampionName)
        ? "待锁定"
        : Model.AssignedChampionMetaWinRate > 1.0 && !string.IsNullOrWhiteSpace(Model.AssignedChampionTier)
            ? $"{Model.AssignedChampionName} ({Model.AssignedChampionTier}·{Model.AssignedChampionMetaWinRate:F1}%)"
            : Model.AssignedChampionMetaWinRate > 1.0
                ? $"{Model.AssignedChampionName} ({Model.AssignedChampionMetaWinRate:F1}%)"
                : Model.AssignedChampionName;
    public string EloText => $"{Model.EloScore:F0}";
    public string EloGrade => Model.EloGrade;
    public string MmrSubText => string.IsNullOrWhiteSpace(Model.MmrTierHint) ? $"{Model.EloGrade}级" : $"{Model.EloGrade}·{Model.MmrTierHint}";
    public string StatsLine => Model.RecentGames > 0
        ? $"{Model.RankLabel} · 近{Model.RecentGames}场 {Model.RecentWins}W{Model.RecentLosses}L ({Model.RecentWinRate:F0}%) · {StreakText}"
        : $"{Model.RankLabel} · {StreakText}";
    public string DetailMetricsLine => $"KDA {Model.AvgKda:F2} · Akari {Model.AvgAkariScore:F1} · 参团 {Model.AvgKp:F0}% · 伤占 {Model.AvgDamageShare:F0}% · CS/m {Model.AvgCsPerMin:F1} · 视野 {Model.AvgVision:F0} · MVP {Model.MvpCount}";
    public string TopChampLine { get; }
    public string StreakText { get; }
    public bool IsLocalPlayer => Model.IsLocalPlayer;
    public Brush CardBorderBrush => Model.IsLocalPlayer
        ? new SolidColorBrush(Color.FromRgb(10, 200, 185))
        : new SolidColorBrush(Color.FromArgb(42, 148, 163, 184));
    public Thickness CardBorderThickness => Model.IsLocalPlayer ? new Thickness(1.6) : new Thickness(1);

    public bool HasLiveStats => Model.Live.HasLiveData;
    public bool HasLiveItems => LiveItems.Count > 0;
    public bool HasAugments => Augments.Count > 0;
    public bool IsDead => Model.Live.HasLiveData && Model.Live.IsDead && Model.Live.RespawnTimer > 0.5;
    public string LevelBadge => Model.Live.HasLiveData && Model.Live.Level > 0 ? $"Lv.{Model.Live.Level}" : "";
    public string RespawnText => IsDead ? $"{Model.Live.RespawnTimer:F0}s" : "";
    public string SpentGoldText => Model.Live.SpentGold >= 1000
        ? $"{Model.Live.SpentGold / 1000.0:F1}k"
        : $"{Model.Live.SpentGold}";

    public string CompactTelemetryLine
    {
        get
        {
            if (Model.Live.HasLiveData)
            {
                string formPart = Model.RecentGames > 0 ? $" | 近{Model.RecentWinRate:F0}%胜率 KDA {Model.AvgKda:F1}" : "";
                return $"局内 {Model.Live.Kills}/{Model.Live.Deaths}/{Model.Live.Assists} · {Model.Live.CreepScore}刀 · 装备 {SpentGoldText}{formPart}";
            }
            return Model.RecentGames > 0
                ? $"KDA {Model.AvgKda:F2} · Akari {Model.AvgAkariScore:F1} · 近{Model.RecentGames}场{Model.RecentWinRate:F0}% · 常用: {TopChampLine}"
                : $"近场无排位记录 · {Model.RankLabel}";
        }
    }

    public Brush EloBadgeBrush => Model.IsBotSuspected
        ? new SolidColorBrush(Color.FromRgb(232, 64, 87))
        : Model.EloScore switch
        {
            >= 2100 => new SolidColorBrush(Color.FromRgb(232, 64, 87)),
            >= 1800 => new SolidColorBrush(Color.FromRgb(10, 200, 185)),
            >= 1520 => new SolidColorBrush(Color.FromRgb(56, 189, 248)),
            >= 1280 => new SolidColorBrush(Color.FromRgb(71, 85, 105)),
            _ => new SolidColorBrush(Color.FromRgb(249, 115, 22))
        };

    [ObservableProperty] private BitmapSource? _championIcon;

    public async Task LoadIconsAsync(ToolsImageCache cache)
    {
        var tasks = new List<Task>();
        var url = !string.IsNullOrWhiteSpace(Model.AssignedChampionIconUrl)
            ? Model.AssignedChampionIconUrl
            : Model.TopChampions.FirstOrDefault()?.IconUrl;
        if (string.IsNullOrWhiteSpace(url))
            url = Model.FallbackAvatarUrl;
        if (!string.IsNullOrWhiteSpace(url))
        {
            tasks.Add(Task.Run(async () =>
            {
                var bmp = await cache.GetBitmapAsync(url, 84).ConfigureAwait(false);
                if (bmp is not null)
                    await Application.Current.Dispatcher.InvokeAsync(() => ChampionIcon = bmp);
            }));
        }

        foreach (var item in LiveItems)
            tasks.Add(item.LoadIconAsync(cache));
        foreach (var aug in Augments)
            tasks.Add(aug.LoadIconAsync(cache));

        if (tasks.Count > 0)
            await Task.WhenAll(tasks).ConfigureAwait(false);
    }
}

public sealed partial class MatchScoutViewModel : ObservableObject, IDisposable
{
    private readonly VaultShellContext _shell;
    private readonly ToolsImageCache _imgCache;
    private readonly LeagueClientLcuService _lcu;
    private readonly SgpMatchClient _sgp;
    private readonly DispatcherTimer _pollTimer;
    private readonly SemaphoreSlim _scanLock = new(1, 1);
    private readonly Dictionary<string, Dictionary<int, (double WinRate, string Tier)>> _modeMetaCache = new(StringComparer.OrdinalIgnoreCase);

    private List<MetaChampionCatalogEntry> _championCatalog = new();
    private Dictionary<int, (string NameZh, string TierLabel, string IconUrl, double WinRate)> _augmentLookup = new();
    private readonly Dictionary<int, List<LiveAugmentInfo>> _mayhemChampAugCache = new();
    private string _patch = "16.23.1";
    private string _cachedRosterKey = "";
    private List<ScoutPlayerSummary> _cachedRosterEvaluations = new();
    private string _localPuuid = "";
    private string _localRiotId = "";
    private bool _viewActive;
    private bool _disposed;

    public MatchScoutViewModel(VaultShellContext shell, ToolsImageCache imgCache)
    {
        _shell = shell;
        _imgCache = imgCache;
        _lcu = new LeagueClientLcuService(shell.Settings);
        _sgp = new SgpMatchClient(_lcu);
        _pollTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(4.5)
        };
        _pollTimer.Tick += async (_, _) =>
        {
            if (IsAutoMonitorEnabled && _viewActive)
                await ScanNowInternalAsync(silentIfOffline: true).ConfigureAwait(false);
        };
    }

    public ObservableCollection<ScoutPlayerCardVm> BluePlayers { get; } = new();
    public ObservableCollection<ScoutPlayerCardVm> RedPlayers { get; } = new();
    public ObservableCollection<ScoutAugmentChipVm> MayhemAdvisorItems { get; } = new();

    [ObservableProperty] private bool _isAutoMonitorEnabled = true;
    [ObservableProperty] private bool _hasMayhemAdvisor;
    [ObservableProperty] private string _mayhemAdvisorHeader = "";
    [ObservableProperty] private bool _isScanning;
    [ObservableProperty] private string _phaseBadge = "未接入客户端";
    [ObservableProperty] private string _queueLine = "等待检测英雄联盟对局 · 官方只读 LCU / SGP / 2999";
    [ObservableProperty] private string _eloSummaryBanner = "开启自动监测或点击「检测对局」，实时追踪局内战绩、装备、经济、海克斯并动态刷新胜率。";
    [ObservableProperty] private string _blueAverageEloText = "--";
    [ObservableProperty] private string _redAverageEloText = "--";
    [ObservableProperty] private string _blueTotalGoldText = "";
    [ObservableProperty] private string _redTotalGoldText = "";
    [ObservableProperty] private string _blueLiveObjText = "";
    [ObservableProperty] private string _redLiveObjText = "";
    [ObservableProperty] private string _matchClockText = "";
    [ObservableProperty] private bool _hasLiveTelemetry;
    [ObservableProperty] private string _blueWinProbText = "";
    [ObservableProperty] private string _redWinProbText = "";
    [ObservableProperty] private GridLength _blueProbWidth = new(50, GridUnitType.Star);
    [ObservableProperty] private GridLength _redProbWidth = new(50, GridUnitType.Star);
    [ObservableProperty] private bool _hasWinProbability;
    [ObservableProperty] private string _predictionDetailText = "";
    [ObservableProperty] private bool _hasActiveBoard;
    [ObservableProperty] private ScoutPlayerCardVm? _selectedPlayerDetail;
    public bool IsDetailModalOpen => SelectedPlayerDetail is not null;

    partial void OnSelectedPlayerDetailChanged(ScoutPlayerCardVm? value) => OnPropertyChanged(nameof(IsDetailModalOpen));

    partial void OnIsAutoMonitorEnabledChanged(bool value)
    {
        if (value && _viewActive)
        {
            _pollTimer.Start();
            _ = ScanNowInternalAsync(silentIfOffline: true);
        }
        else if (!value)
        {
            _pollTimer.Stop();
        }
    }

    public void SetViewActive(bool active)
    {
        _viewActive = active;
        if (active && IsAutoMonitorEnabled)
        {
            _pollTimer.Start();
            _ = ScanNowInternalAsync(silentIfOffline: true);
        }
        else
        {
            _pollTimer.Stop();
        }
    }

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        try
        {
            var boot = await _shell.ApiClient.GetMetaBootstrapAsync(false, ct).ConfigureAwait(false);
            if (boot is not null)
            {
                _championCatalog = boot.Champions;
                _patch = string.IsNullOrWhiteSpace(boot.Patch) ? _patch : boot.Patch;
            }
        }
        catch { }

        await ScanNowInternalAsync(silentIfOffline: true, ct: ct).ConfigureAwait(false);
    }

    [RelayCommand]
    private Task ScanNowAsync() => ScanNowInternalAsync(silentIfOffline: false);

    [RelayCommand]
    private async Task LoadDemoMatchAsync()
    {
        var demo = MatchEloAdvisor.BuildDemoScoutingSession(_patch);
        await ApplySnapshotAsync(demo).ConfigureAwait(false);
    }

    [RelayCommand]
    private void OpenPlayerDetail(ScoutPlayerCardVm? card) => SelectedPlayerDetail = card;

    [RelayCommand]
    private void ClosePlayerDetail() => SelectedPlayerDetail = null;

    [RelayCommand]
    private void OpenPlayerInMeta(ScoutPlayerCardVm? card)
    {
        if (card is null || string.IsNullOrWhiteSpace(card.RiotId)) return;
        SelectedPlayerDetail = null;
        _shell.NavigateToModule?.Invoke("data-meta", new MetaNavigationRequest(
            SummonerRiotId: card.RiotId,
            Region: "cn",
            SubTabIndex: 3));
    }

    private async Task EnsureAugmentCatalogAsync(CancellationToken ct)
    {
        if (_augmentLookup.Count > 0) return;
        try
        {
            var cat = await _shell.ApiClient.GetMetaAugmentsAsync(false, ct).ConfigureAwait(false);
            if (cat?.Items is { Count: > 0 })
            {
                var map = new Dictionary<int, (string, string, string, double)>();
                foreach (var a in cat.Items)
                {
                    if (a.Id > 0 && !map.ContainsKey(a.Id))
                        map[a.Id] = (a.Name, a.RarityLabel, a.IconUrl, a.EstWinRate);
                }
                _augmentLookup = map;
            }
        }
        catch { }
    }

    private async Task<List<LiveAugmentInfo>> EnrichMayhemAugmentHintsAsync(IEnumerable<ScoutPlayerSummary> players, string gameModeKey, CancellationToken ct)
    {
        if (!string.Equals(gameModeKey, "mayhem", StringComparison.OrdinalIgnoreCase))
            return new();

        var allPlayers = players.ToList();
        var advisor = new List<LiveAugmentInfo>();

        foreach (var p in allPlayers)
        {
            var picked = p.Live.Augments.Where(a => a.IsPicked).ToList();
            List<LiveAugmentInfo> pool = new();

            if (p.AssignedChampionId > 0)
            {
                if (!_mayhemChampAugCache.TryGetValue(p.AssignedChampionId, out pool!))
                {
                    try
                    {
                        var detail = await _shell.ApiClient.GetMetaChampionDetailAsync(
                            p.AssignedChampionId.ToString(), "global", "mayhem", "all", "all", ct).ConfigureAwait(false);
                        pool = detail?.Augments
                            .OrderByDescending(a => a.WinRate)
                            .Take(8)
                            .Select(a => new LiveAugmentInfo(a.Id, a.Name, a.RarityLabel, a.IconUrl, a.WinRate, false))
                            .ToList() ?? new();
                        if (pool.Count > 0)
                            _mayhemChampAugCache[p.AssignedChampionId] = pool;
                    }
                    catch { pool = new(); }
                }
            }

            var remaining = pool
                .Where(h => !picked.Any(x => (x.AugmentId > 0 && x.AugmentId == h.AugmentId) ||
                                             string.Equals(x.NameZh, h.NameZh, StringComparison.OrdinalIgnoreCase)))
                .ToList();

            var mergedCard = new List<LiveAugmentInfo>(picked.Take(3));
            foreach (var rec in remaining)
            {
                if (mergedCard.Count >= 3) break;
                mergedCard.Add(rec);
            }

            if (mergedCard.Count > 0)
            {
                p.Live = new LiveMatchPlayerTelemetry
                {
                    HasLiveData = p.Live.HasLiveData,
                    Level = p.Live.Level,
                    Kills = p.Live.Kills,
                    Deaths = p.Live.Deaths,
                    Assists = p.Live.Assists,
                    CreepScore = p.Live.CreepScore,
                    WardScore = p.Live.WardScore,
                    SpentGold = p.Live.SpentGold,
                    IsDead = p.Live.IsDead,
                    RespawnTimer = p.Live.RespawnTimer,
                    Items = p.Live.Items,
                    Augments = mergedCard,
                    AugmentBadgeLabel = picked.Count > 0 ? "局内已选 / 关键推荐" : "关键海克斯推荐"
                };
            }

            if (p.IsLocalPlayer && advisor.Count == 0)
            {
                advisor.AddRange(picked);
                foreach (var rec in remaining)
                {
                    if (advisor.Count >= 6) break;
                    advisor.Add(rec);
                }
            }
        }

        if (advisor.Count == 0)
        {
            var focus = allPlayers.FirstOrDefault(x => x.Live.Augments.Count > 0);
            if (focus is not null)
                advisor.AddRange(focus.Live.Augments.Take(6));
        }
        return advisor;
    }

    private async Task ScanNowInternalAsync(bool silentIfOffline, CancellationToken ct = default)
    {
        if (!await _scanLock.WaitAsync(0, ct).ConfigureAwait(false)) return;
        await Application.Current.Dispatcher.InvokeAsync(() => IsScanning = true);
        try
        {
            var connected = await _lcu.TryConnectAnyAsync(ct).ConfigureAwait(false);
            bool needElev = _lcu.IsLeagueUxElevationRequired && !_lcu.IsLcuConnected;

            // Also probe Port 2999 directly even if LCU isn't found (e.g., WeGame mid-match)
            JsonElement? liveGame = await _lcu.GetLiveClientAllGameDataAsync(ct).ConfigureAwait(false);
            bool hasLive2999 = liveGame is { ValueKind: JsonValueKind.Object } lgCheck &&
                               lgCheck.TryGetProperty("allPlayers", out var lgArr) &&
                               lgArr.ValueKind == JsonValueKind.Array &&
                               lgArr.GetArrayLength() > 0;

            if (!connected && !hasLive2999)
            {
                _pollTimer.Interval = TimeSpan.FromSeconds(5.0);
                if (!silentIfOffline || !HasActiveBoard)
                {
                    await Application.Current.Dispatcher.InvokeAsync(() =>
                    {
                        PhaseBadge = "未检测到游戏客户端";
                        QueueLine = "本地无运行中的英雄联盟客户端或 Riot Client";
                        EloSummaryBanner = "开启客户端或进入对局后将自动拉取双方战绩与 2999 实时数据；亦可点击「演示对局」预览全屏单页布局。";
                    });
                }
                return;
            }

            var platformId = connected ? await _lcu.GetPlatformIdAsync(ct).ConfigureAwait(false) : "HN1";
            var srv = SgpMatchClient.ResolveServer(platformId);
            var champById = _championCatalog
                .GroupBy(c => c.ChampionId)
                .ToDictionary(g => g.Key, g => g.First());
            var champByKey = _championCatalog
                .Where(c => !string.IsNullOrWhiteSpace(c.Key))
                .GroupBy(c => c.Key, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            var roster = new List<(string Puuid, string RiotId, string Team, int ChampId, bool IsBot)>();
            string phase = hasLive2999 ? "InProgress" : "None";
            string queueName = $"国服 · {srv.NameZh}";
            string gameModeKey = "ranked";
            bool enforceIdentityBotCheck = false;

            if (_lcu.IsRiotClientConnected && string.IsNullOrWhiteSpace(_localPuuid))
            {
                var meRc = await _lcu.GetRiotClientAuthSummaryAsync(ct).ConfigureAwait(false);
                if (meRc is not null)
                {
                    _localPuuid = meRc.Puuid ?? "";
                    _localRiotId = !string.IsNullOrWhiteSpace(meRc.TagLine) ? $"{meRc.GameName}#{meRc.TagLine}" : meRc.GameName;
                }
            }
            else if (_lcu.IsLcuConnected && string.IsNullOrWhiteSpace(_localPuuid))
            {
                var meLcu = await _lcu.GetCurrentSummonerAsync(ct).ConfigureAwait(false);
                if (meLcu is { ValueKind: JsonValueKind.Object } meObj)
                {
                    _localPuuid = meObj.TryGetProperty("puuid", out var pel) ? pel.GetString() ?? "" : "";
                    var gn = meObj.TryGetProperty("gameName", out var gnel) ? gnel.GetString() ?? "" : "";
                    var tl = meObj.TryGetProperty("tagLine", out var tlel) ? tlel.GetString() ?? "" : "";
                    var dn = meObj.TryGetProperty("displayName", out var dnel) ? dnel.GetString() ?? "" : "";
                    _localRiotId = !string.IsNullOrWhiteSpace(gn) ? $"{gn}#{tl}".Trim('#') : dn;
                }
            }

            // Tier 1: Full LCU when accessible
            if (_lcu.IsLcuConnected)
            {
                var lcuPhase = (await _lcu.GetGameflowPhaseAsync(ct).ConfigureAwait(false)) ?? "None";
                if (!hasLive2999 || lcuPhase is "InProgress" or "WaitingForStats" or "GameStart")
                    phase = lcuPhase;

                var session = phase is "InProgress" or "WaitingForStats" or "GameStart" or "ChampSelect"
                    ? await _lcu.GetGameflowSessionAsync(ct).ConfigureAwait(false)
                    : null;
                if (session is { ValueKind: JsonValueKind.Object } sessQ &&
                    sessQ.TryGetProperty("gameData", out var qGd) &&
                    qGd.TryGetProperty("queue", out var qObj))
                {
                    if (qObj.TryGetProperty("description", out var qDesc) && !string.IsNullOrWhiteSpace(qDesc.GetString()))
                        queueName = qDesc.GetString()!;
                    if (qObj.TryGetProperty("id", out var qidEl) && qidEl.TryGetInt32(out var qid))
                        gameModeKey = MapQueueToModeKey(qid, qObj.TryGetProperty("gameMode", out var gm) ? gm.GetString() : null);
                }

                if (phase is "InProgress" or "WaitingForStats" or "GameStart")
                {
                    enforceIdentityBotCheck = true;
                    if (session is { ValueKind: JsonValueKind.Object } sessObj &&
                        sessObj.TryGetProperty("gameData", out var gd))
                    {
                        CollectSessionTeam(gd, "teamOne", "BLUE", roster);
                        CollectSessionTeam(gd, "teamTwo", "RED", roster);
                    }
                }
                else if (phase == "ChampSelect")
                {
                    enforceIdentityBotCheck = true;
                    var cs = await _lcu.GetChampSelectSessionAsync(ct).ConfigureAwait(false);
                    if (cs is { ValueKind: JsonValueKind.Object } csObj)
                    {
                        CollectChampSelectTeam(csObj, "myTeam", "BLUE", roster);
                        CollectChampSelectTeam(csObj, "theirTeam", "RED", roster);
                    }
                }
                else if (phase is "Lobby" or "Matchmaking" or "ReadyCheck")
                {
                    var lobby = await _lcu.GetLobbyAsync(ct).ConfigureAwait(false);
                    if (lobby is { ValueKind: JsonValueKind.Object } lobObj &&
                        lobObj.TryGetProperty("members", out var members) &&
                        members.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var m in members.EnumerateArray())
                        {
                            var puuid = m.TryGetProperty("puuid", out var p) ? p.GetString() ?? "" : "";
                            var name = m.TryGetProperty("summonerName", out var s) ? s.GetString() ?? "" : "";
                            if (!string.IsNullOrWhiteSpace(puuid))
                                roster.Add((puuid, name, "BLUE", 0, false));
                        }
                    }
                }
            }

            // Tier 2A: Fallback roster from 2999 Live Client Data if LCU roster is empty (non-admin WeGame)
            if (roster.Count == 0 && hasLive2999 && liveGame is { ValueKind: JsonValueKind.Object } lgObj)
            {
                phase = "InProgress";
                enforceIdentityBotCheck = true;
                if (lgObj.TryGetProperty("gameData", out var gdLive) &&
                    gdLive.TryGetProperty("gameMode", out var gmLive))
                {
                    var gmStr = gmLive.GetString();
                    gameModeKey = MapQueueToModeKey(0, gmStr);
                    queueName = gmStr switch
                    {
                        "ARAM" => "极地大乱斗",
                        "KIWI" => "海克斯大乱斗",
                        "CHERRY" => "斗魂竞技场",
                        "URF" => "无限火力",
                        _ => "召唤师峡谷"
                    };
                }
                if (lgObj.TryGetProperty("allPlayers", out var playersArr))
                {
                    foreach (var pl in playersArr.EnumerateArray())
                    {
                        var gn = pl.TryGetProperty("riotIdGameName", out var g) ? g.GetString() ?? "" : "";
                        var tl = pl.TryGetProperty("riotIdTagLine", out var t) ? t.GetString() ?? "" : "";
                        var rid = !string.IsNullOrWhiteSpace(gn) ? $"{gn}#{tl}".Trim('#') : (pl.TryGetProperty("summonerName", out var sn) ? sn.GetString() ?? "" : "");
                        var team = pl.TryGetProperty("team", out var tm) && string.Equals(tm.GetString(), "CHAOS", StringComparison.OrdinalIgnoreCase) ? "RED" : "BLUE";
                        bool isBot = pl.TryGetProperty("isBot", out var botEl) && botEl.ValueKind == JsonValueKind.True;
                        var rawChamp = pl.TryGetProperty("rawChampionName", out var rc) ? rc.GetString() ?? "" : "";
                        var key = rawChamp.StartsWith("game_character_displayname_", StringComparison.OrdinalIgnoreCase)
                            ? rawChamp["game_character_displayname_".Length..]
                            : "";
                        int cid = !string.IsNullOrWhiteSpace(key) && champByKey.TryGetValue(key, out var ci) ? ci.ChampionId : 0;

                        string puuid = "";
                        if (!isBot && _lcu.IsRiotClientConnected && !string.IsNullOrWhiteSpace(gn) && !string.IsNullOrWhiteSpace(tl))
                            puuid = await _lcu.LookupPuuidByRiotIdViaRiotClientAsync(gn, tl, ct).ConfigureAwait(false) ?? "";

                        roster.Add((puuid, rid, team, cid, isBot));
                    }
                }
            }

            // Tier 2B: Lobby/Idle single summoner fallback
            if (roster.Count == 0 && _lcu.IsRiotClientConnected)
            {
                var me = await _lcu.GetRiotClientAuthSummaryAsync(ct).ConfigureAwait(false);
                var presences = await _lcu.GetRiotClientPresencesAsync(ct).ConfigureAwait(false);
                string? myGameStatus = null;
                if (presences is { ValueKind: JsonValueKind.Object } prRoot &&
                    prRoot.TryGetProperty("presences", out var prArr) &&
                    prArr.ValueKind == JsonValueKind.Array && me is not null)
                {
                    foreach (var p in prArr.EnumerateArray())
                    {
                        var pid = p.TryGetProperty("puuid", out var pe) ? pe.GetString() ?? "" : "";
                        if (string.IsNullOrWhiteSpace(pid) && p.TryGetProperty("pid", out var pidEl))
                            pid = (pidEl.GetString() ?? "").Split('@')[0];
                        if (!string.Equals(pid, me.Puuid, StringComparison.OrdinalIgnoreCase)) continue;
                        if (p.TryGetProperty("private", out var privEl) && !string.IsNullOrWhiteSpace(privEl.GetString()))
                        {
                            try
                            {
                                using var privDoc = JsonDocument.Parse(privEl.GetString()!);
                                if (privDoc.RootElement.TryGetProperty("gameStatus", out var gs))
                                    myGameStatus = gs.GetString();
                            }
                            catch { }
                        }
                        break;
                    }
                }
                phase = myGameStatus switch
                {
                    "inGame" => "InProgress",
                    "championSelect" => "ChampSelect",
                    "inQueue" => "Matchmaking",
                    var s when s is not null && s.StartsWith("hosting", StringComparison.OrdinalIgnoreCase) => "Lobby",
                    _ => "Connected"
                };
                if (me is not null)
                {
                    var rid = !string.IsNullOrWhiteSpace(me.TagLine) ? $"{me.GameName}#{me.TagLine}" : me.GameName;
                    roster.Add((me.Puuid, rid, "BLUE", 0, false));
                }
            }

            if (roster.Count == 0 && _lcu.IsLcuConnected)
            {
                var me = await _lcu.GetCurrentSummonerAsync(ct).ConfigureAwait(false);
                if (me is { ValueKind: JsonValueKind.Object } meObj)
                {
                    var p = meObj.TryGetProperty("puuid", out var pel) ? pel.GetString() ?? "" : "";
                    var gn = meObj.TryGetProperty("gameName", out var gnel) ? gnel.GetString() ?? "" : "";
                    var tl = meObj.TryGetProperty("tagLine", out var tlel) ? tlel.GetString() ?? "" : "";
                    var dn = meObj.TryGetProperty("displayName", out var dnel) ? dnel.GetString() ?? "" : "";
                    var rid = !string.IsNullOrWhiteSpace(gn) ? $"{gn}#{tl}".Trim('#') : dn;
                    if (!string.IsNullOrWhiteSpace(p))
                        roster.Add((p, rid, "BLUE", 0, false));
                }
            }

            // Cache historical SGP evaluation by roster signature so 2.5s live 2999 polling never hammers SGP!
            string rosterSig = $"{phase}|{gameModeKey}|{string.Join(",", roster.Select(r => $"{r.Puuid}:{r.RiotId}:{r.ChampId}:{r.Team}"))}";
            List<ScoutPlayerSummary> evaluated;
            if (string.Equals(_cachedRosterKey, rosterSig, StringComparison.Ordinal) && _cachedRosterEvaluations.Count > 0)
            {
                evaluated = _cachedRosterEvaluations;
            }
            else
            {
                var summaryMapTask = _sgp.FetchSgpSummonerSummariesAsync(roster.Select(r => r.Puuid), srv, ct);
                var modeHeroStatsTask = GetModeHeroMetaAsync(gameModeKey, ct);
                await Task.WhenAll(summaryMapTask, modeHeroStatsTask).ConfigureAwait(false);
                var summaryMap = summaryMapTask.Result;
                var modeHeroStats = modeHeroStatsTask.Result;

                using var gate = new SemaphoreSlim(4, 4);
                var tasks = roster.Select(async slot =>
                {
                    await gate.WaitAsync(ct).ConfigureAwait(false);
                    try
                    {
                        string rid = slot.RiotId;
                        if (string.IsNullOrWhiteSpace(rid) && !string.IsNullOrWhiteSpace(slot.Puuid) && _lcu.IsLcuConnected)
                        {
                            var sum = await _lcu.GetSummonerByPuuidAsync(slot.Puuid, ct).ConfigureAwait(false);
                            if (sum is { ValueKind: JsonValueKind.Object } so)
                            {
                                var gn = so.TryGetProperty("gameName", out var gnel) ? gnel.GetString() ?? "" : "";
                                var tl = so.TryGetProperty("tagLine", out var tlel) ? tlel.GetString() ?? "" : "";
                                var dn = so.TryGetProperty("displayName", out var dnel) ? dnel.GetString() ?? "" : "";
                                rid = !string.IsNullOrWhiteSpace(gn) ? $"{gn}#{tl}".Trim('#') : dn;
                            }
                        }
                        if (string.IsNullOrWhiteSpace(rid)) rid = "召唤师";

                        bool skipSgp = slot.IsBot || string.IsNullOrWhiteSpace(slot.Puuid) || slot.Puuid.StartsWith("00000000");
                        var ranksTask = !skipSgp
                            ? _sgp.FetchRanksAsync(slot.Puuid, srv, ct)
                            : Task.FromResult(new List<MetaSummonerRankEntry>());
                        var matchesTask = !skipSgp
                            ? _sgp.FetchMatchEntriesAsync(slot.Puuid, srv, _championCatalog, _patch, 12, ct)
                            : Task.FromResult(new List<MetaSummonerMatchEntry>());

                        await Task.WhenAll(ranksTask, matchesTask).ConfigureAwait(false);
                        var ranks = ranksTask.Result;
                        var matches = matchesTask.Result;

                        int sumLevel = 0;
                        string fallbackAvatar = "";
                        if (!string.IsNullOrWhiteSpace(slot.Puuid) && summaryMap.TryGetValue(slot.Puuid, out var sumJson))
                        {
                            if (sumJson.TryGetProperty("level", out var lvlEl) && lvlEl.TryGetInt32(out var lv)) sumLevel = lv;
                            if (sumLevel <= 0 && sumJson.TryGetProperty("summonerLevel", out var slEl) && slEl.TryGetInt32(out var sl)) sumLevel = sl;
                            if (sumJson.TryGetProperty("profileIconId", out var pidEl) && pidEl.TryGetInt32(out var pid) && pid > 0)
                                fallbackAvatar = $"https://ddragon.leagueoflegends.com/cdn/{NormalizeVer(_patch)}/img/profileicon/{pid}.png";
                        }

                        champById.TryGetValue(slot.ChampId, out var cInfo);
                        var cKey = cInfo?.Key ?? "";
                        var cZh = cInfo?.NameZh ?? "";
                        var cIcon = !string.IsNullOrWhiteSpace(cKey)
                            ? $"https://ddragon.leagueoflegends.com/cdn/{NormalizeVer(_patch)}/img/champion/{cKey}.png"
                            : "";
                        modeHeroStats.TryGetValue(slot.ChampId, out var heroMeta);

                        return MatchEloAdvisor.EvaluatePlayer(
                            slot.Puuid, rid, slot.Team, slot.ChampId, cKey, cZh, cIcon,
                            ranks, matches, fallbackAvatar,
                            slot.IsBot, sumLevel, heroMeta.WinRate, heroMeta.Tier, enforceIdentityBotCheck);
                    }
                    finally
                    {
                        gate.Release();
                    }
                });

                evaluated = (await Task.WhenAll(tasks).ConfigureAwait(false)).ToList();
                _cachedRosterKey = rosterSig;
                _cachedRosterEvaluations = evaluated;
            }

            // Fuse 2999 Live Client Data + Mayhem/Arena Augment Lookup regardless of Tier 1/2!
            LiveMatchParseResult? parsedLive = null;
            if (hasLive2999 && liveGame is { ValueKind: JsonValueKind.Object } lgFinal)
            {
                _pollTimer.Interval = TimeSpan.FromSeconds(2.5);
                if (gameModeKey is "mayhem" or "arena")
                    await EnsureAugmentCatalogAsync(ct).ConfigureAwait(false);
                parsedLive = MatchEloAdvisor.ParseLiveClientData(lgFinal, _patch, _augmentLookup);
            }
            else
            {
                _pollTimer.Interval = TimeSpan.FromSeconds(4.5);
            }

            var blue = evaluated.Where(p => p.TeamKey == "BLUE").ToList();
            var red = evaluated.Where(p => p.TeamKey == "RED").ToList();
            var snap = MatchEloAdvisor.FinalizeSnapshot(phase, TranslatePhase(phase, needElev), queueName, $"国服 · {srv.NameZh}", false, blue, red, gameModeKey, parsedLive);

            foreach (var p in evaluated)
            {
                if (!p.IsLocalPlayer &&
                    ((!string.IsNullOrWhiteSpace(_localPuuid) && string.Equals(p.Puuid, _localPuuid, StringComparison.OrdinalIgnoreCase)) ||
                     (!string.IsNullOrWhiteSpace(_localRiotId) && string.Equals(p.RiotId, _localRiotId, StringComparison.OrdinalIgnoreCase))))
                {
                    p.IsLocalPlayer = true;
                }
            }

            var mayhemAdvisor = gameModeKey == "mayhem"
                ? await EnrichMayhemAugmentHintsAsync(evaluated, gameModeKey, ct).ConfigureAwait(false)
                : new List<LiveAugmentInfo>();

            await ApplySnapshotAsync(snap, mayhemAdvisor).ConfigureAwait(false);
        }
        finally
        {
            _scanLock.Release();
            await Application.Current.Dispatcher.InvokeAsync(() => IsScanning = false);
        }
    }

    private async Task ApplySnapshotAsync(ScoutSessionSnapshot snap, IReadOnlyList<LiveAugmentInfo>? mayhemAdvisor = null)
    {
        var blueVms = snap.BlueTeam.Select(p => new ScoutPlayerCardVm(p)).ToList();
        var redVms = snap.RedTeam.Select(p => new ScoutPlayerCardVm(p)).ToList();
        var advisorVms = (mayhemAdvisor ?? Array.Empty<LiveAugmentInfo>()).Select(a => new ScoutAugmentChipVm(a)).ToList();
        var localHero = snap.BlueTeam.Concat(snap.RedTeam).FirstOrDefault(p => p.IsLocalPlayer)
            ?? snap.BlueTeam.FirstOrDefault();

        string FmtGold(int g) => g >= 1000 ? $"{g / 1000.0:F1}k" : $"{g}";
        int min = (int)(snap.GameTimeSeconds / 60);
        int sec = (int)(snap.GameTimeSeconds % 60);

        await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            PhaseBadge = snap.PhaseZh;
            MatchClockText = snap.HasLiveTelemetry && snap.GameTimeSeconds > 0 ? $"{min:D2}:{sec:D2}" : "";
            QueueLine = string.IsNullOrEmpty(MatchClockText)
                ? $"{snap.QueueNameZh} · {snap.ServerNameZh} · {snap.UpdatedAt:HH:mm:ss}"
                : $"{snap.QueueNameZh} · {snap.ServerNameZh} · 局内 {MatchClockText} · 实时同步 {snap.UpdatedAt:HH:mm:ss}";
            EloSummaryBanner = snap.EloDiffSummary;
            BlueAverageEloText = snap.BlueAverageElo > 0 ? $"{snap.BlueAverageElo:F0}" : "--";
            RedAverageEloText = snap.RedAverageElo > 0 ? $"{snap.RedAverageElo:F0}" : "--";
            HasLiveTelemetry = snap.HasLiveTelemetry;
            BlueTotalGoldText = snap.HasLiveTelemetry ? $"总经济 {FmtGold(snap.BlueLive.TotalSpentGold)}" : "";
            RedTotalGoldText = snap.HasLiveTelemetry ? $"总经济 {FmtGold(snap.RedLive.TotalSpentGold)}" : "";
            BlueLiveObjText = snap.HasLiveTelemetry
                ? $"{snap.BlueLive.TotalKills}杀 · {snap.BlueLive.TowersDestroyed}塔 · {snap.BlueLive.DragonsSlain + snap.BlueLive.BaronsSlain}龙"
                : "";
            RedLiveObjText = snap.HasLiveTelemetry
                ? $"{snap.RedLive.TotalKills}杀 · {snap.RedLive.TowersDestroyed}塔 · {snap.RedLive.DragonsSlain + snap.RedLive.BaronsSlain}龙"
                : "";

            HasWinProbability = blueVms.Count > 0 && redVms.Count > 0;
            BlueWinProbText = HasWinProbability ? $"{snap.BlueWinProbability:F1}%" : "";
            RedWinProbText = HasWinProbability ? $"{snap.RedWinProbability:F1}%" : "";
            BlueProbWidth = new GridLength(Math.Max(5, snap.BlueWinProbability), GridUnitType.Star);
            RedProbWidth = new GridLength(Math.Max(5, snap.RedWinProbability), GridUnitType.Star);
            PredictionDetailText = snap.PredictionDetail;

            BluePlayers.Clear();
            foreach (var p in blueVms) BluePlayers.Add(p);

            RedPlayers.Clear();
            foreach (var p in redVms) RedPlayers.Add(p);

            MayhemAdvisorItems.Clear();
            foreach (var a in advisorVms) MayhemAdvisorItems.Add(a);
            HasMayhemAdvisor = advisorVms.Count > 0;
            if (HasMayhemAdvisor)
            {
                int pickedCount = advisorVms.Count(x => x.IsPicked);
                string heroTag = localHero is not null && !string.IsNullOrWhiteSpace(localHero.AssignedChampionName)
                    ? $"{localHero.AssignedChampionName} · "
                    : "";
                MayhemAdvisorHeader = pickedCount > 0
                    ? $"{heroTag}海克斯大乱斗局内同步（已选 {pickedCount} 项 / 关键推荐）"
                    : $"{heroTag}海克斯大乱斗关键强化优选（2999 局内实时同步）";
            }
            else
            {
                MayhemAdvisorHeader = "";
            }

            HasActiveBoard = BluePlayers.Count > 0 || RedPlayers.Count > 0;
        });

        await Task.WhenAll(blueVms.Concat(redVms).Select(p => p.LoadIconsAsync(_imgCache))
            .Concat(advisorVms.Select(a => a.LoadIconAsync(_imgCache)))).ConfigureAwait(false);
    }

    private async Task<Dictionary<int, (double WinRate, string Tier)>> GetModeHeroMetaAsync(string modeKey, CancellationToken ct)
    {
        if (_modeMetaCache.TryGetValue(modeKey, out var cached)) return cached;
        var map = new Dictionary<int, (double WinRate, string Tier)>();
        try
        {
            var resp = await _shell.ApiClient.GetMetaTierListAsync("global", modeKey, "emerald_plus", "all", false, ct).ConfigureAwait(false);
            if (resp?.Items is not null)
            {
                foreach (var item in resp.Items)
                {
                    if (!map.ContainsKey(item.ChampionId))
                        map[item.ChampionId] = (item.WinRate, item.TierLabel);
                }
                if (map.Count > 0) _modeMetaCache[modeKey] = map;
            }
        }
        catch { }
        return map;
    }

    private static string MapQueueToModeKey(int queueId, string? gameMode)
    {
        if (queueId == 2400) return "mayhem";
        if (queueId == 450) return "aram";
        if (queueId == 1700 || queueId == 1710) return "arena";
        if (queueId == 900 || queueId == 1900) return "urf";
        return (gameMode ?? "").ToUpperInvariant() switch
        {
            "ARAM" => "aram",
            "KIWI" => "mayhem",
            "CHERRY" => "arena",
            "URF" or "ARURF" => "urf",
            _ => "ranked"
        };
    }

    private static void CollectSessionTeam(JsonElement gd, string prop, string teamKey, List<(string, string, string, int, bool)> target)
    {
        if (!gd.TryGetProperty(prop, out var arr) || arr.ValueKind != JsonValueKind.Array) return;
        foreach (var el in arr.EnumerateArray())
        {
            var p = el.TryGetProperty("puuid", out var pe) ? pe.GetString() ?? "" : "";
            var n = el.TryGetProperty("summonerName", out var se) ? se.GetString() ?? "" : "";
            var cid = el.TryGetProperty("championId", out var ce) && ce.TryGetInt32(out var ci) ? ci : 0;
            bool isBot = (el.TryGetProperty("botPlayer", out var bp) && bp.ValueKind == JsonValueKind.True) ||
                         string.IsNullOrWhiteSpace(p) || p.StartsWith("00000000");
            if (!string.IsNullOrWhiteSpace(p) || !string.IsNullOrWhiteSpace(n) || isBot)
                target.Add((p, n, teamKey, cid, isBot));
        }
    }

    private static void CollectChampSelectTeam(JsonElement cs, string prop, string teamKey, List<(string, string, string, int, bool)> target)
    {
        if (!cs.TryGetProperty(prop, out var arr) || arr.ValueKind != JsonValueKind.Array) return;
        foreach (var el in arr.EnumerateArray())
        {
            var p = el.TryGetProperty("puuid", out var pe) ? pe.GetString() ?? "" : "";
            var cid = el.TryGetProperty("championId", out var ce) && ce.TryGetInt32(out var ci) ? ci : 0;
            bool isBot = (el.TryGetProperty("isBot", out var ib) && ib.ValueKind == JsonValueKind.True) ||
                         (el.TryGetProperty("playerType", out var pt) && string.Equals(pt.GetString(), "BOT", StringComparison.OrdinalIgnoreCase)) ||
                         string.IsNullOrWhiteSpace(p) || p.StartsWith("00000000");
            target.Add((p, "", teamKey, cid, isBot));
        }
    }

    private static string TranslatePhase(string phase, bool needElev) => phase switch
    {
        "Connected" => needElev ? "已接入国服客户端（SGP + 2999 实时）" : "已接入客户端大厅",
        "None" => "客户端大厅空闲",
        "Lobby" => "组队房间中",
        "Matchmaking" => "正在匹配队列",
        "ReadyCheck" => "确认对局中",
        "ChampSelect" => "英雄选择 (BP)",
        "InProgress" => "对局实时进行中",
        "WaitingForStats" => "对局结算中",
        "EndOfGame" => "对局已结束",
        _ => phase
    };

    private static string NormalizeVer(string p)
    {
        var t = (p ?? "16.23.1").Trim().TrimStart('v');
        return t.Count(c => c == '.') == 1 ? t + ".1" : t;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _pollTimer.Stop();
        _lcu.Dispose();
        _sgp.Dispose();
        _scanLock.Dispose();
    }
}
