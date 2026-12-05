using System.Collections.ObjectModel;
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
        "HighRisk" => new SolidColorBrush(Color.FromArgb(45, 244, 63, 94)),
        "Carry" => new SolidColorBrush(Color.FromArgb(40, 16, 185, 129)),
        "Tilt" => new SolidColorBrush(Color.FromArgb(42, 249, 115, 22)),
        "Premade" => new SolidColorBrush(Color.FromArgb(42, 14, 165, 233)),
        _ => new SolidColorBrush(Color.FromArgb(32, 148, 163, 184))
    };

    public Brush ForegroundBrush => Model.Severity switch
    {
        "HighRisk" => new SolidColorBrush(Color.FromRgb(251, 113, 133)),
        "Carry" => new SolidColorBrush(Color.FromRgb(52, 211, 153)),
        "Tilt" => new SolidColorBrush(Color.FromRgb(251, 146, 60)),
        "Premade" => new SolidColorBrush(Color.FromRgb(56, 189, 248)),
        _ => new SolidColorBrush(Color.FromRgb(203, 213, 225))
    };
}

public sealed partial class ScoutPlayerCardVm : ObservableObject
{
    public ScoutPlayerSummary Model { get; }
    public List<ScoutAlertChipVm> Alerts { get; }

    public ScoutPlayerCardVm(ScoutPlayerSummary model)
    {
        Model = model;
        Alerts = model.Alerts.Select(a => new ScoutAlertChipVm(a)).ToList();
        TopChampLine = model.TopChampions.Count > 0
            ? string.Join(" · ", model.TopChampions.Select(c => $"{c.NameZh} {c.WinRate:F0}%"))
            : "暂无近场英雄统计";
        StreakText = model.CurrentStreak switch
        {
            >= 2 => $"{model.CurrentStreak} 连胜",
            <= -2 => $"{Math.Abs(model.CurrentStreak)} 连败",
            _ => "胜负交替"
        };
    }

    public string RiotId => Model.RiotId;
    public string RankLabel => Model.RankLabel;
    public string ChampName => string.IsNullOrWhiteSpace(Model.AssignedChampionName) ? "待锁定" : Model.AssignedChampionName;
    public string EloText => $"{Model.EloScore:F0}";
    public string EloGrade => Model.EloGrade;
    public string StatsLine => $"近场胜率 {Model.RecentWinRate:F0}% · KDA {Model.AvgKda:F2} · Akari {Model.AvgAkariScore:F1}";
    public string TopChampLine { get; }
    public string StreakText { get; }

    public Brush EloBadgeBrush => Model.EloScore switch
    {
        >= 2100 => new SolidColorBrush(Color.FromRgb(244, 63, 94)),
        >= 1800 => new SolidColorBrush(Color.FromRgb(16, 185, 129)),
        >= 1520 => new SolidColorBrush(Color.FromRgb(14, 165, 233)),
        >= 1280 => new SolidColorBrush(Color.FromRgb(100, 116, 139)),
        _ => new SolidColorBrush(Color.FromRgb(249, 115, 22))
    };

    [ObservableProperty] private BitmapSource? _championIcon;

    public async Task LoadIconAsync(ToolsImageCache cache)
    {
        var url = !string.IsNullOrWhiteSpace(Model.AssignedChampionIconUrl)
            ? Model.AssignedChampionIconUrl
            : Model.TopChampions.FirstOrDefault()?.IconUrl;
        if (string.IsNullOrWhiteSpace(url)) return;
        var bmp = await cache.GetBitmapAsync(url, 84).ConfigureAwait(false);
        if (bmp is not null)
            await Application.Current.Dispatcher.InvokeAsync(() => ChampionIcon = bmp);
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

    private List<MetaChampionCatalogEntry> _championCatalog = new();
    private string _patch = "15.22.1";
    private bool _disposed;

    public MatchScoutViewModel(VaultShellContext shell, ToolsImageCache imgCache)
    {
        _shell = shell;
        _imgCache = imgCache;
        _lcu = new LeagueClientLcuService(shell.Settings);
        _sgp = new SgpMatchClient(_lcu);
        _pollTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(4)
        };
        _pollTimer.Tick += async (_, _) =>
        {
            if (IsAutoMonitorEnabled)
                await ScanNowInternalAsync(silentIfOffline: true).ConfigureAwait(false);
        };
    }

    public ObservableCollection<ScoutPlayerCardVm> BluePlayers { get; } = new();
    public ObservableCollection<ScoutPlayerCardVm> RedPlayers { get; } = new();

    [ObservableProperty] private bool _isAutoMonitorEnabled;
    [ObservableProperty] private bool _isScanning;
    [ObservableProperty] private string _phaseBadge = "未接入客户端";
    [ObservableProperty] private string _queueLine = "等待检测英雄联盟对局 · 100% 官方只读安全接口";
    [ObservableProperty] private string _eloSummaryBanner = "点击「立即检测本地对局」扫描正在运行中的 LCU/SGP 对局；无对局时也可点击「演示模拟对局」预览全量 ELO 与车队分析能力。";
    [ObservableProperty] private string _blueAverageEloText = "--";
    [ObservableProperty] private string _redAverageEloText = "--";
    [ObservableProperty] private bool _hasActiveBoard;
    [ObservableProperty] private string _safetyNotice = "安全合规声明：仅读取官方只读本地端口（LCU REST / SGP / LiveClient 2999），无内存读写与自动化宏操作。";

    partial void OnIsAutoMonitorEnabledChanged(bool value)
    {
        if (value)
        {
            _pollTimer.Start();
            _ = ScanNowAsync();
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
            var rules = await _shell.ApiClient.GetScoutingRulesAsync(ct).ConfigureAwait(false);
            if (rules is not null && !string.IsNullOrWhiteSpace(rules.SafetySpec))
                await Application.Current.Dispatcher.InvokeAsync(() => SafetyNotice = "安全基线：官方只读 LCU REST + SGP JWT + 2999 实时数据口（无内存注入 / 无自动化脚本）");

            var boot = await _shell.ApiClient.GetMetaBootstrapAsync(false, ct).ConfigureAwait(false);
            if (boot is not null)
            {
                _championCatalog = boot.Champions;
                _patch = string.IsNullOrWhiteSpace(boot.Patch) ? _patch : boot.Patch;
            }
        }
        catch { }

        // If no local client match is active during initial load, show a helpful status cleanly (or live data if LoL is running)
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
    private void OpenPlayerInMeta(ScoutPlayerCardVm? card)
    {
        if (card is null || string.IsNullOrWhiteSpace(card.RiotId)) return;
        _shell.NavigateToModule?.Invoke("data-meta", new MetaNavigationRequest(
            SummonerRiotId: card.RiotId,
            Region: "cn",
            SubTabIndex: 3));
    }

    private async Task ScanNowInternalAsync(bool silentIfOffline, CancellationToken ct = default)
    {
        if (!await _scanLock.WaitAsync(0, ct).ConfigureAwait(false)) return;
        await Application.Current.Dispatcher.InvokeAsync(() => IsScanning = true);
        try
        {
            var conn = await _lcu.TryConnectAsync(ct).ConfigureAwait(false);
            if (conn is null)
            {
                if (!silentIfOffline || !HasActiveBoard)
                {
                    await Application.Current.Dispatcher.InvokeAsync(() =>
                    {
                        PhaseBadge = "未检测到游戏客户端";
                        QueueLine = "本地无运行中的英雄联盟客户端（LeagueClientUx.exe）";
                        EloSummaryBanner = "请先通过 WeGame 或 Riot Client 登录英雄联盟；进入匹配、选人（BP）或对局中将自动提取 10 人历史战绩并计算 ELO 风险标记。亦可直接点击「加载演示对局」预览界面效果。";
                    });
                }
                return;
            }

            var platformId = await _lcu.GetPlatformIdAsync(ct).ConfigureAwait(false);
            var srv = SgpMatchClient.ResolveServer(platformId);
            var phase = (await _lcu.GetGameflowPhaseAsync(ct).ConfigureAwait(false)) ?? "None";
            var champById = _championCatalog.ToDictionary(c => c.ChampionId, c => c);

            var roster = new List<(string Puuid, string RiotId, string Team, int ChampId)>();
            string queueName = $"国服 · {srv.NameZh}";

            if (phase is "InProgress" or "WaitingForStats" or "GameStart")
            {
                var session = await _lcu.GetGameflowSessionAsync(ct).ConfigureAwait(false);
                if (session is { ValueKind: JsonValueKind.Object } sessObj &&
                    sessObj.TryGetProperty("gameData", out var gd))
                {
                    if (gd.TryGetProperty("queue", out var qEl) && qEl.TryGetProperty("description", out var qd))
                        queueName = qd.GetString() ?? queueName;
                    CollectSessionTeam(gd, "teamOne", "BLUE", roster);
                    CollectSessionTeam(gd, "teamTwo", "RED", roster);
                }
            }
            else if (phase == "ChampSelect")
            {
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
                            roster.Add((puuid, name, "BLUE", 0));
                    }
                }
            }

            if (roster.Count == 0)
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
                        roster.Add((p, rid, "BLUE", 0));
                }
            }

            // Enrich each participant safely via concurrent SGP/LCU read-only lookups
            using var gate = new SemaphoreSlim(4, 4);
            var tasks = roster.Select(async slot =>
            {
                await gate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    string rid = slot.RiotId;
                    if (string.IsNullOrWhiteSpace(rid) && !string.IsNullOrWhiteSpace(slot.Puuid))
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

                    var ranks = !string.IsNullOrWhiteSpace(slot.Puuid)
                        ? await _sgp.FetchRanksAsync(slot.Puuid, srv, ct).ConfigureAwait(false)
                        : new List<MetaSummonerRankEntry>();
                    var matches = !string.IsNullOrWhiteSpace(slot.Puuid)
                        ? await _sgp.FetchMatchEntriesAsync(slot.Puuid, srv, _championCatalog, _patch, 15, ct).ConfigureAwait(false)
                        : new List<MetaSummonerMatchEntry>();

                    champById.TryGetValue(slot.ChampId, out var cInfo);
                    var cKey = cInfo?.Key ?? "";
                    var cZh = cInfo?.NameZh ?? "";
                    var cIcon = !string.IsNullOrWhiteSpace(cKey) ? $"https://ddragon.leagueoflegends.com/cdn/{NormalizeVer(_patch)}/img/champion/{cKey}.png" : "";

                    return MatchEloAdvisor.EvaluatePlayer(
                        slot.Puuid, rid, slot.Team, slot.ChampId, cKey, cZh, cIcon, ranks, matches);
                }
                finally
                {
                    gate.Release();
                }
            });

            var players = await Task.WhenAll(tasks).ConfigureAwait(false);
            var blue = players.Where(p => p.TeamKey == "BLUE").ToList();
            var red = players.Where(p => p.TeamKey == "RED").ToList();
            var snap = MatchEloAdvisor.FinalizeSnapshot(phase, TranslatePhase(phase), queueName, $"国服 · {srv.NameZh}", false, blue, red);
            await ApplySnapshotAsync(snap).ConfigureAwait(false);
        }
        finally
        {
            _scanLock.Release();
            await Application.Current.Dispatcher.InvokeAsync(() => IsScanning = false);
        }
    }

    private async Task ApplySnapshotAsync(ScoutSessionSnapshot snap)
    {
        var blueVms = snap.BlueTeam.Select(p => new ScoutPlayerCardVm(p)).ToList();
        var redVms = snap.RedTeam.Select(p => new ScoutPlayerCardVm(p)).ToList();

        await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            PhaseBadge = snap.PhaseZh;
            QueueLine = $"{snap.QueueNameZh} · {snap.ServerNameZh} · 更新于 {snap.UpdatedAt:HH:mm:ss}";
            EloSummaryBanner = snap.EloDiffSummary;
            BlueAverageEloText = snap.BlueAverageElo > 0 ? $"{snap.BlueAverageElo:F0}" : "--";
            RedAverageEloText = snap.RedAverageElo > 0 ? $"{snap.RedAverageElo:F0}" : "--";

            BluePlayers.Clear();
            foreach (var p in blueVms) BluePlayers.Add(p);

            RedPlayers.Clear();
            foreach (var p in redVms) RedPlayers.Add(p);

            HasActiveBoard = BluePlayers.Count > 0 || RedPlayers.Count > 0;
        });

        await Task.WhenAll(blueVms.Concat(redVms).Select(p => p.LoadIconAsync(_imgCache))).ConfigureAwait(false);
    }

    private static void CollectSessionTeam(JsonElement gd, string prop, string teamKey, List<(string, string, string, int)> target)
    {
        if (!gd.TryGetProperty(prop, out var arr) || arr.ValueKind != JsonValueKind.Array) return;
        foreach (var el in arr.EnumerateArray())
        {
            var p = el.TryGetProperty("puuid", out var pe) ? pe.GetString() ?? "" : "";
            var n = el.TryGetProperty("summonerName", out var se) ? se.GetString() ?? "" : "";
            var cid = el.TryGetProperty("championId", out var ce) && ce.TryGetInt32(out var ci) ? ci : 0;
            if (!string.IsNullOrWhiteSpace(p) || !string.IsNullOrWhiteSpace(n))
                target.Add((p, n, teamKey, cid));
        }
    }

    private static void CollectChampSelectTeam(JsonElement cs, string prop, string teamKey, List<(string, string, string, int)> target)
    {
        if (!cs.TryGetProperty(prop, out var arr) || arr.ValueKind != JsonValueKind.Array) return;
        foreach (var el in arr.EnumerateArray())
        {
            var p = el.TryGetProperty("puuid", out var pe) ? pe.GetString() ?? "" : "";
            var cid = el.TryGetProperty("championId", out var ce) && ce.TryGetInt32(out var ci) ? ci : 0;
            if (!string.IsNullOrWhiteSpace(p))
                target.Add((p, "", teamKey, cid));
        }
    }

    private static string TranslatePhase(string phase) => phase switch
    {
        "None" => "客户端大厅空闲",
        "Lobby" => "组队房间中",
        "Matchmaking" => "正在匹配队列",
        "ReadyCheck" => "确认对局中",
        "ChampSelect" => "英雄选择 (BP)",
        "InProgress" => "对局进行中",
        "WaitingForStats" => "对局结算中",
        "EndOfGame" => "对局已结束",
        _ => phase
    };

    private static string NormalizeVer(string p)
    {
        var t = (p ?? "15.22.1").Trim().TrimStart('v');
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
