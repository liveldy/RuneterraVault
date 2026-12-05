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
        "Bot" => new SolidColorBrush(Color.FromArgb(55, 244, 63, 94)),
        "HighRisk" => new SolidColorBrush(Color.FromArgb(45, 244, 63, 94)),
        "Carry" => new SolidColorBrush(Color.FromArgb(40, 16, 185, 129)),
        "Tilt" => new SolidColorBrush(Color.FromArgb(42, 249, 115, 22)),
        "Premade" => new SolidColorBrush(Color.FromArgb(42, 14, 165, 233)),
        _ => new SolidColorBrush(Color.FromArgb(32, 148, 163, 184))
    };

    public Brush ForegroundBrush => Model.Severity switch
    {
        "Bot" => new SolidColorBrush(Color.FromRgb(253, 164, 175)),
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
    public string ChampName => string.IsNullOrWhiteSpace(Model.AssignedChampionName)
        ? "待锁定"
        : Model.AssignedChampionMetaWinRate > 1.0 && !string.IsNullOrWhiteSpace(Model.AssignedChampionTier)
            ? $"{Model.AssignedChampionName} ({Model.AssignedChampionTier} · {Model.AssignedChampionMetaWinRate:F1}%)"
            : Model.AssignedChampionMetaWinRate > 1.0
                ? $"{Model.AssignedChampionName} ({Model.AssignedChampionMetaWinRate:F1}%)"
                : Model.AssignedChampionName;
    public string EloText => $"{Model.EloScore:F0}";
    public string EloGrade => Model.EloGrade;
    public string MmrSubText => string.IsNullOrWhiteSpace(Model.MmrTierHint) ? $"{Model.EloGrade} 级" : $"{Model.EloGrade} · {Model.MmrTierHint}";
    public string StatsLine => Model.RecentGames > 0
        ? $"{Model.RankLabel} · 近{Model.RecentGames}场 {Model.RecentWins}胜{Model.RecentLosses}负 ({Model.RecentWinRate:F0}%) · {StreakText}"
        : $"{Model.RankLabel} · {StreakText}";
    public string DetailMetricsLine => $"KDA {Model.AvgKda:F2} · Akari {Model.AvgAkariScore:F1} · 参团 {Model.AvgKp:F0}% · 伤占 {Model.AvgDamageShare:F0}% · CS/m {Model.AvgCsPerMin:F1} · 视野 {Model.AvgVision:F0} · MVP {Model.MvpCount}";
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
        if (string.IsNullOrWhiteSpace(url))
            url = Model.FallbackAvatarUrl;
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
    private readonly Dictionary<string, Dictionary<int, (double WinRate, string Tier)>> _modeMetaCache = new(StringComparer.OrdinalIgnoreCase);

    private List<MetaChampionCatalogEntry> _championCatalog = new();
    private string _patch = "16.23.1";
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
    [ObservableProperty] private bool _showElevationButton;
    [ObservableProperty] private string _phaseBadge = "未接入客户端";
    [ObservableProperty] private string _queueLine = "等待检测英雄联盟对局 · 100% 官方只读安全接口";
    [ObservableProperty] private string _eloSummaryBanner = "点击「立即检测本地对局」扫描正在运行中的 LCU/SGP 对局；无对局时也可点击「加载演示对局」预览全量 ELO 与车队分析能力。";
    [ObservableProperty] private string _blueAverageEloText = "--";
    [ObservableProperty] private string _redAverageEloText = "--";
    [ObservableProperty] private string _blueWinProbText = "";
    [ObservableProperty] private string _redWinProbText = "";
    [ObservableProperty] private GridLength _blueProbWidth = new(50, GridUnitType.Star);
    [ObservableProperty] private GridLength _redProbWidth = new(50, GridUnitType.Star);
    [ObservableProperty] private bool _hasWinProbability;
    [ObservableProperty] private string _predictionDetailText = "";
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
    private void RestartElevated()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exe)) return;
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, Verb = "runas" });
            Application.Current.Shutdown();
        }
        catch
        {
            // User declined UAC prompt cleanly
        }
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
            var connected = await _lcu.TryConnectAnyAsync(ct).ConfigureAwait(false);
            bool needElev = _lcu.IsLeagueUxElevationRequired && !_lcu.IsLcuConnected;
            await Application.Current.Dispatcher.InvokeAsync(() => ShowElevationButton = needElev);

            if (!connected)
            {
                if (!silentIfOffline || !HasActiveBoard)
                {
                    await Application.Current.Dispatcher.InvokeAsync(() =>
                    {
                        PhaseBadge = "未检测到游戏客户端";
                        QueueLine = "本地无运行中的英雄联盟客户端或 Riot Client";
                        EloSummaryBanner = "请先通过 WeGame 或 Riot Client 登录英雄联盟；接入后将自动提取当前对局/大厅玩家 SGP 战绩并计算 ELO。亦可点击「加载演示对局」预览界面。";
                    });
                }
                return;
            }

            var platformId = await _lcu.GetPlatformIdAsync(ct).ConfigureAwait(false);
            var srv = SgpMatchClient.ResolveServer(platformId);
            var champById = _championCatalog
                .GroupBy(c => c.ChampionId)
                .ToDictionary(g => g.Key, g => g.First());
            var champByKey = _championCatalog
                .Where(c => !string.IsNullOrWhiteSpace(c.Key))
                .GroupBy(c => c.Key, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            var roster = new List<(string Puuid, string RiotId, string Team, int ChampId, bool IsBot)>();
            string phase = "None";
            string queueName = $"国服 · {srv.NameZh}";
            string gameModeKey = "ranked";
            bool enforceIdentityBotCheck = false;

            // Tier 1: Full LCU when accessible
            if (_lcu.IsLcuConnected)
            {
                phase = (await _lcu.GetGameflowPhaseAsync(ct).ConfigureAwait(false)) ?? "None";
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

            // Tier 2A: Port 2999 Official Live Client Data (when InProgress — zero Admin needed!)
            if (roster.Count == 0)
            {
                var liveGame = await _lcu.GetLiveClientAllGameDataAsync(ct).ConfigureAwait(false);
                if (liveGame is { ValueKind: JsonValueKind.Object } lgObj &&
                    lgObj.TryGetProperty("allPlayers", out var playersArr) &&
                    playersArr.ValueKind == JsonValueKind.Array &&
                    playersArr.GetArrayLength() > 0)
                {
                    phase = "InProgress";
                    enforceIdentityBotCheck = true;
                    queueName = "对局进行中";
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

            // Tier 2B: Riot Client Presences + Current Self (Lobby / Idle on WeGame non-admin)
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

            // Batch-fetch SGP summoner metadata (level + profileIconId) & mode tier winrates in parallel!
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

            var players = await Task.WhenAll(tasks).ConfigureAwait(false);
            var blue = players.Where(p => p.TeamKey == "BLUE").ToList();
            var red = players.Where(p => p.TeamKey == "RED").ToList();
            var snap = MatchEloAdvisor.FinalizeSnapshot(phase, TranslatePhase(phase, needElev), queueName, $"国服 · {srv.NameZh}", false, blue, red, gameModeKey);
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

            HasActiveBoard = BluePlayers.Count > 0 || RedPlayers.Count > 0;
        });

        await Task.WhenAll(blueVms.Concat(redVms).Select(p => p.LoadIconAsync(_imgCache))).ConfigureAwait(false);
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
        "Connected" => needElev ? "已接入国服客户端（SGP + 对局内实时）" : "已接入客户端大厅",
        "None" => "客户端大厅空闲",
        "Lobby" => "组队房间中",
        "Matchmaking" => "正在匹配队列",
        "ReadyCheck" => "确认对局中",
        "ChampSelect" => needElev ? "选人 BP（建议提权读全员）" : "英雄选择 (BP)",
        "InProgress" => "对局进行中",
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
