using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RuneterraVault.Core.Modular;
using RuneterraVault.Core.Services;

namespace RuneterraVault.Modules.Esports.ViewModels;

public sealed partial class EsportsViewModel : ObservableObject
{
    private readonly VaultShellContext _shell;
    private readonly EsportsImageCache _imgCache;
    private CancellationTokenSource? _tourCts;
    private CancellationTokenSource? _playerCts;
    private CancellationTokenSource? _searchCts;
    private CancellationTokenSource? _loadMoreCts;
    private bool _initialized;

    private const int PlayerBatchSize = 36;

    public EsportsViewModel(VaultShellContext shell)
    {
        _shell = shell;
        _imgCache = new EsportsImageCache(shell.ApiClient);
        RegionOptions.Add("全部");
        RoleOptions.Add("全部");
    }

    // Main Top Sub-Tabs: 0 = 全球总决赛 (Worlds), 1 = 季中冠军赛 (MSI), 2 = 职业选手
    [ObservableProperty] private int _selectedSectionIndex;
    public bool IsWorldsTabSelected => SelectedSectionIndex == 0;
    public bool IsMsiTabSelected => SelectedSectionIndex == 1;
    public bool IsPlayersTabSelected => SelectedSectionIndex == 2;
    public bool IsTournamentTabSelected => SelectedSectionIndex is 0 or 1;

    partial void OnSelectedSectionIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsWorldsTabSelected));
        OnPropertyChanged(nameof(IsMsiTabSelected));
        OnPropertyChanged(nameof(IsPlayersTabSelected));
        OnPropertyChanged(nameof(IsTournamentTabSelected));

        if (value == 0 && SelectedWorlds is not null)
            _ = LoadTournamentDetailAsync(SelectedWorlds.OverviewPage);
        else if (value == 1 && SelectedMsi is not null)
            _ = LoadTournamentDetailAsync(SelectedMsi.OverviewPage);
        else if (value == 2 && HotPlayers.Count > 0 && SelectedPlayer is null)
            SelectedPlayer = HotPlayers[0];
    }

    // Inner Tournament Detail Sub-Tabs: 0=名次与阵容, 1=赛程树状图, 2=英雄BP统计, 3=单局BP明细
    [ObservableProperty] private int _tournamentDetailTab;
    [ObservableProperty] private bool _showScheduleListMode;

    partial void OnTournamentDetailTabChanged(int value)
    {
        if (value == 3 && ActiveGames.Count > 0)
            _ = Task.WhenAll(ActiveGames.Take(35).Select(g => g.LoadIconsAsync(_imgCache)));
    }

    // Inner Player Dossier Sub-Tabs: 0=Worlds/MSI荣誉与历程, 1=英雄池, 2=对局记录, 3=历代赛事影像
    [ObservableProperty] private int _playerDetailTab;

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isTournamentLoading;
    [ObservableProperty] private bool _isPlayerLoading;
    [ObservableProperty] private string _statusBanner = "等待连接赛事服务端...";
    [ObservableProperty] private string _dataSourceInfo = "";

    public ObservableCollection<TournamentCardVm> WorldsList { get; } = new();
    public ObservableCollection<TournamentCardVm> MsiList { get; } = new();

    [ObservableProperty] private TournamentCardVm? _selectedWorlds;
    [ObservableProperty] private TournamentCardVm? _selectedMsi;

    partial void OnSelectedWorldsChanged(TournamentCardVm? value)
    {
        if (value is not null && IsWorldsTabSelected)
            _ = LoadTournamentDetailAsync(value.OverviewPage);
    }

    partial void OnSelectedMsiChanged(TournamentCardVm? value)
    {
        if (value is not null && IsMsiTabSelected)
            _ = LoadTournamentDetailAsync(value.OverviewPage);
    }

    // Active Tournament Detail properties
    [ObservableProperty] private TournamentCardVm? _activeTournamentSummary;
    public ObservableCollection<StandingRowVm> ActiveStandings { get; } = new();
    public ObservableCollection<MatchRowVm> ActiveMatches { get; } = new();
    public ObservableCollection<BracketTreeSectionVm> ActiveBracketTrees { get; } = new();
    public ObservableCollection<MatchStageGroupVm> ActiveMatchStages { get; } = new();
    public ObservableCollection<ChampionStatRowVm> ActiveChampStats { get; } = new();
    public ObservableCollection<GameRowVm> ActiveGames { get; } = new();
    [ObservableProperty] private int _activeTournamentGameCount;
    public bool HasBracketTrees => ActiveBracketTrees.Count > 0;
    public bool HasMatchStages => ActiveMatchStages.Count > 0;

    // Pro Players Directory & Filters (Immersive Infinite Scroll — No Pagination)
    public ObservableCollection<PlayerCardVm> HotPlayers { get; } = new();
    public ObservableCollection<string> RegionOptions { get; } = new();
    public ObservableCollection<string> RoleOptions { get; } = new();
    public string[] EventScopeOptions { get; } = ["全部", "Worlds", "MSI"];

    [ObservableProperty] private PlayerCardVm? _selectedPlayer;
    [ObservableProperty] private string _playerSearchQuery = "";
    [ObservableProperty] private string _selectedEventScope = "全部";
    [ObservableProperty] private string _selectedRegionFilter = "全部";
    [ObservableProperty] private string _selectedRoleFilter = "全部";
    [ObservableProperty] private bool _filterChampionOnly;
    [ObservableProperty] private bool _filterActiveOnly;
    [ObservableProperty] private int _totalMatchedPlayers;
    [ObservableProperty] private bool _isLoadingMorePlayers;
    [ObservableProperty] private bool _hasMorePlayers;

    public string PageSummaryText => HasMorePlayers
        ? $"已载入 {HotPlayers.Count} / 共 {TotalMatchedPlayers} 位选手（下滑自动加载更多）"
        : $"已全部显示 {HotPlayers.Count} 位 Worlds / MSI 职业选手";

    partial void OnSelectedEventScopeChanged(string value) { if (_initialized) _ = SearchPlayersCommand.ExecuteAsync(null); }
    partial void OnSelectedRegionFilterChanged(string value) { if (_initialized) _ = SearchPlayersCommand.ExecuteAsync(null); }
    partial void OnSelectedRoleFilterChanged(string value) { if (_initialized) _ = SearchPlayersCommand.ExecuteAsync(null); }
    partial void OnFilterChampionOnlyChanged(bool value) { if (_initialized) _ = SearchPlayersCommand.ExecuteAsync(null); }
    partial void OnFilterActiveOnlyChanged(bool value) { if (_initialized) _ = SearchPlayersCommand.ExecuteAsync(null); }

    partial void OnPlayerSearchQueryChanged(string value)
    {
        if (!_initialized) return;
        _ = DebouncedSearchAsync();
    }

    partial void OnSelectedPlayerChanged(PlayerCardVm? value)
    {
        if (value is not null)
            _ = LoadPlayerDetailAsync(value.Id, value);
    }

    // Active Player Full Dossier
    [ObservableProperty] private string _playerHeaderId = "";
    [ObservableProperty] private string _playerHeaderZh = "";
    [ObservableProperty] private string _playerBioLine = "";
    [ObservableProperty] private string _playerTeamLine = "";
    [ObservableProperty] private string _playerMetaExtra = "";
    [ObservableProperty] private string _playerSoloqLine = "";
    [ObservableProperty] private BitmapSource? _playerHeroPortrait;
    [ObservableProperty] private BitmapSource? _playerHeroTeamLogo;
    [ObservableProperty] private EsportsPlayerAggregateStats _playerStats = new();
    public string PlayerWinLossSummary => $"{PlayerStats.Wins} 胜 {PlayerStats.Losses} 负 · Worlds {PlayerStats.WorldsGames} 局 / MSI {PlayerStats.MsiGames} 局";
    public string PlayerAvgKdaSummary => $"{PlayerStats.AvgKills:F1} / {PlayerStats.AvgDeaths:F1} / {PlayerStats.AvgAssists:F1}";
    public bool HasFavChamps => PlayerFavChamps.Count > 0;

    public ObservableCollection<ChampionBadgeVm> PlayerFavChamps { get; } = new();
    public ObservableCollection<PlayerHonorCardVm> PlayerHonors { get; } = new();
    public ObservableCollection<PlayerAppearanceRowVm> PlayerAppearances { get; } = new();
    public ObservableCollection<PlayerChampRowVm> PlayerChampPool { get; } = new();
    public ObservableCollection<PlayerMatchRowVm> PlayerRecentGames { get; } = new();
    public ObservableCollection<PlayerPhotoVm> PlayerGallery { get; } = new();

    public Task EnsureInitializedAsync()
    {
        if (_initialized) return Task.CompletedTask;
        _initialized = true;
        return RefreshOverviewAsync(force: false);
    }

    public Task PreloadAsync(CancellationToken ct = default) => EnsureInitializedAsync();

    public void ClearSessionMemory()
    {
        _tourCts?.Cancel();
        _playerCts?.Cancel();
        _searchCts?.Cancel();
        _loadMoreCts?.Cancel();
        _imgCache.Clear();
    }

    [RelayCommand]
    private async Task RefreshAsync() => await RefreshOverviewAsync(force: true);

    [RelayCommand]
    private void SelectSection(string indexStr)
    {
        if (int.TryParse(indexStr, out int idx))
            SelectedSectionIndex = idx;
    }

    [RelayCommand]
    private void ToggleScheduleMode(string mode)
    {
        ShowScheduleListMode = string.Equals(mode, "list", StringComparison.OrdinalIgnoreCase);
    }

    [RelayCommand]
    private void OpenMetaChampion(string? championKeyOrName)
    {
        if (string.IsNullOrWhiteSpace(championKeyOrName)) return;
        _shell.NavigateToModule?.Invoke("data-meta", new MetaNavigationRequest(ChampionKey: championKeyOrName.Trim()));
    }

    [RelayCommand]
    private void OpenVideoUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        if (Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            try
            {
                Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                StatusBanner = $"无法打开视频链接：{ex.Message}";
            }
        }
    }

    private async Task RefreshOverviewAsync(bool force)
    {
        IsBusy = true;
        StatusBanner = "正在连接服务端每日快照，载入 Worlds、MSI 与职业选手数据库...";
        try
        {
            var ov = await _shell.ApiClient.GetEsportsOverviewAsync(force);
            if (ov is null)
            {
                var errDetail = _shell.ApiClient.LastEsportsError;
                StatusBanner = string.IsNullOrWhiteSpace(errDetail)
                    ? "无法连接赛事数据接口（请点击右侧刷新重试）"
                    : $"赛事接口连接失败：{errDetail}";
                return;
            }

            DataSourceInfo = $"数据源：{ov.DataSource} · 英雄本地化 {ov.ChampionsZhCount} 位";
            StatusBanner = !string.IsNullOrWhiteSpace(ov.Notice)
                ? ov.Notice
                : $"已载入 {ov.Worlds.Count} 届 Worlds · {ov.Msi.Count} 届 MSI · {ov.TotalPlayers} 位职业选手";

            await RunOnUiAsync(() =>
            {
                WorldsList.Clear();
                foreach (var w in ov.Worlds) WorldsList.Add(new TournamentCardVm(w));

                MsiList.Clear();
                foreach (var m in ov.Msi) MsiList.Add(new TournamentCardVm(m));

                RegionOptions.Clear();
                RegionOptions.Add("全部");
                foreach (var r in ov.RegionFacets) RegionOptions.Add(r);

                RoleOptions.Clear();
                RoleOptions.Add("全部");
                foreach (var role in ov.RoleFacets) RoleOptions.Add(role);

                SelectedRegionFilter = "全部";
                SelectedRoleFilter = "全部";

                if (WorldsList.Count > 0) SelectedWorlds = WorldsList[0];
                if (MsiList.Count > 0) SelectedMsi = MsiList[0];
            });

            await Task.WhenAll(
                LoadListLogosAsync(WorldsList.Take(10)),
                LoadListLogosAsync(MsiList.Take(8)));
            _ = LoadListLogosAsync(WorldsList.Skip(10));
            _ = LoadListLogosAsync(MsiList.Skip(8));

            await ExecutePlayerSearchAsync(selectFirst: SelectedPlayer is null);

            if (IsWorldsTabSelected && SelectedWorlds is not null)
                await LoadTournamentDetailAsync(SelectedWorlds.OverviewPage);
            else if (IsMsiTabSelected && SelectedMsi is not null)
                await LoadTournamentDetailAsync(SelectedMsi.OverviewPage);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task DebouncedSearchAsync()
    {
        _searchCts?.Cancel();
        var localCts = new CancellationTokenSource();
        _searchCts = localCts;
        try
        {
            await Task.Delay(220, localCts.Token);
            await ExecutePlayerSearchAsync(selectFirst: true);
        }
        catch (OperationCanceledException) { }
    }

    [RelayCommand]
    private async Task SearchPlayersAsync() => await ExecutePlayerSearchAsync(selectFirst: true);

    [RelayCommand]
    private async Task ResetPlayerFiltersAsync()
    {
        PlayerSearchQuery = "";
        SelectedEventScope = "全部";
        SelectedRegionFilter = "全部";
        SelectedRoleFilter = "全部";
        FilterChampionOnly = false;
        FilterActiveOnly = false;
        await ExecutePlayerSearchAsync(selectFirst: true);
    }

    private async Task ExecutePlayerSearchAsync(bool selectFirst)
    {
        _searchCts?.Cancel();
        _loadMoreCts?.Cancel();
        _searchCts = new CancellationTokenSource();
        var ct = _searchCts.Token;

        var evParam = SelectedEventScope == "全部" ? "" : SelectedEventScope;
        var res = await _shell.ApiClient.SearchEsportsPlayersAsync(
            PlayerSearchQuery,
            evParam,
            SelectedRegionFilter,
            SelectedRoleFilter,
            FilterChampionOnly,
            FilterActiveOnly,
            PlayerBatchSize,
            0,
            ct);
        if (ct.IsCancellationRequested || res is null) return;

        List<PlayerCardVm> batch = new(res.Items.Count);
        await RunOnUiAsync(() =>
        {
            TotalMatchedPlayers = res.Total;
            HotPlayers.Clear();
            foreach (var p in res.Items)
            {
                var vm = new PlayerCardVm(p);
                HotPlayers.Add(vm);
                batch.Add(vm);
            }
            HasMorePlayers = HotPlayers.Count < res.Total;
            OnPropertyChanged(nameof(PageSummaryText));
            if (selectFirst && HotPlayers.Count > 0)
                SelectedPlayer = HotPlayers[0];
        });

        await Task.WhenAll(batch.Select(c => c.LoadMediaAsync(_imgCache)));
    }

    [RelayCommand]
    public async Task LoadMorePlayersAsync()
    {
        if (IsLoadingMorePlayers || !HasMorePlayers) return;
        _loadMoreCts?.Cancel();
        _loadMoreCts = new CancellationTokenSource();
        var ct = _loadMoreCts.Token;

        IsLoadingMorePlayers = true;
        try
        {
            int currentCount = HotPlayers.Count;
            var evParam = SelectedEventScope == "全部" ? "" : SelectedEventScope;
            var res = await _shell.ApiClient.SearchEsportsPlayersAsync(
                PlayerSearchQuery,
                evParam,
                SelectedRegionFilter,
                SelectedRoleFilter,
                FilterChampionOnly,
                FilterActiveOnly,
                PlayerBatchSize,
                currentCount,
                ct);
            if (ct.IsCancellationRequested || res is null) return;

            var appended = new List<PlayerCardVm>();
            await RunOnUiAsync(() =>
            {
                TotalMatchedPlayers = res.Total;
                var existing = HotPlayers.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var p in res.Items)
                {
                    if (existing.Add(p.Id))
                    {
                        var vm = new PlayerCardVm(p);
                        HotPlayers.Add(vm);
                        appended.Add(vm);
                    }
                }
                HasMorePlayers = res.Items.Count > 0 && HotPlayers.Count < res.Total;
                OnPropertyChanged(nameof(PageSummaryText));
            });

            await Task.WhenAll(appended.Select(c => c.LoadMediaAsync(_imgCache)));
        }
        finally
        {
            IsLoadingMorePlayers = false;
        }
    }

    [RelayCommand]
    private async Task OpenPlayerByIdAsync(string? playerId)
    {
        if (string.IsNullOrWhiteSpace(playerId)) return;
        SelectedSectionIndex = 2;

        var existing = HotPlayers.FirstOrDefault(p => string.Equals(p.Id, playerId, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            SelectedPlayer = existing;
            return;
        }
        await LoadPlayerDetailAsync(playerId, null);
    }

    [RelayCommand]
    private async Task OpenTournamentByPageAsync(string? overviewPage)
    {
        if (string.IsNullOrWhiteSpace(overviewPage)) return;
        var wMatch = WorldsList.FirstOrDefault(w => string.Equals(w.OverviewPage, overviewPage, StringComparison.OrdinalIgnoreCase));
        if (wMatch is not null)
        {
            SelectedSectionIndex = 0;
            SelectedWorlds = wMatch;
            await LoadTournamentDetailAsync(wMatch.OverviewPage);
            return;
        }
        var mMatch = MsiList.FirstOrDefault(m => string.Equals(m.OverviewPage, overviewPage, StringComparison.OrdinalIgnoreCase));
        if (mMatch is not null)
        {
            SelectedSectionIndex = 1;
            SelectedMsi = mMatch;
            await LoadTournamentDetailAsync(mMatch.OverviewPage);
        }
    }

    private async Task LoadTournamentDetailAsync(string overviewPage)
    {
        _tourCts?.Cancel();
        _tourCts = new CancellationTokenSource();
        var ct = _tourCts.Token;

        IsTournamentLoading = true;
        TournamentCardVm? cardVm = null;
        List<StandingRowVm>? standings = null;
        List<MatchRowVm>? matches = null;
        List<BracketTreeSectionVm>? trees = null;
        List<MatchStageGroupVm>? stages = null;
        List<ChampionStatRowVm>? champStats = null;
        List<GameRowVm>? games = null;
        try
        {
            var detail = await _shell.ApiClient.GetEsportsTournamentAsync(overviewPage, ct);
            if (ct.IsCancellationRequested || detail is null) return;

            cardVm = new TournamentCardVm(detail.Summary);
            standings = detail.Standings.Select(s => new StandingRowVm(s)).ToList();
            matches = detail.Matches.Select(m => new MatchRowVm(m)).ToList();
            (trees, stages) = EsportsBracketBuilder.Build(matches);
            champStats = detail.ChampionStats.Select(c => new ChampionStatRowVm(c)).ToList();
            games = detail.Games.Select(g => new GameRowVm(g)).ToList();

            await RunOnUiAsync(() =>
            {
                ActiveTournamentSummary = cardVm;
                ActiveTournamentGameCount = detail.TotalGames;

                ActiveStandings.Clear();
                foreach (var s in standings) ActiveStandings.Add(s);

                ActiveMatches.Clear();
                foreach (var m in matches) ActiveMatches.Add(m);

                ActiveBracketTrees.Clear();
                foreach (var t in trees) ActiveBracketTrees.Add(t);

                ActiveMatchStages.Clear();
                foreach (var st in stages) ActiveMatchStages.Add(st);

                ActiveChampStats.Clear();
                foreach (var c in champStats) ActiveChampStats.Add(c);

                ActiveGames.Clear();
                foreach (var g in games) ActiveGames.Add(g);

                OnPropertyChanged(nameof(HasBracketTrees));
                OnPropertyChanged(nameof(HasMatchStages));
            });
        }
        finally
        {
            if (!ct.IsCancellationRequested) IsTournamentLoading = false;
        }

        // Stage 1 (<0.3s): Fast Data Dragon champion icons + main crest + initial game BP rows (zero starvation from Fandom cutouts)
        if (cardVm is not null && !ct.IsCancellationRequested)
        {
            var fastTasks = new List<Task> { cardVm.LoadLogosAsync(_imgCache) };
            if (champStats is not null) fastTasks.AddRange(champStats.Select(c => c.LoadIconAsync(_imgCache)));
            await Task.WhenAll(fastTasks);

            if (games is not null && !ct.IsCancellationRequested)
                await Task.WhenAll(games.Take(40).Select(g => g.LoadIconsAsync(_imgCache)));

            var stage2 = new List<Task>();
            if (standings is not null) stage2.AddRange(standings.Take(6).Select(s => s.LoadLogoAsync(_imgCache)));
            if (matches is not null) stage2.AddRange(matches.Select(m => m.LoadLogosAsync(_imgCache)));
            if (stage2.Count > 0 && !ct.IsCancellationRequested)
                await Task.WhenAll(stage2);

            if (games is not null && games.Count > 40 && !ct.IsCancellationRequested)
            {
                foreach (var batch in games.Skip(40).Chunk(25))
                {
                    if (ct.IsCancellationRequested) break;
                    await Task.WhenAll(batch.Select(g => g.LoadIconsAsync(_imgCache)));
                }
            }

            if (standings is not null && standings.Count > 6 && !ct.IsCancellationRequested)
            {
                await Task.WhenAll(standings.Skip(6).Select(s => s.LoadLogoAsync(_imgCache)));
            }
        }
    }

    private async Task LoadPlayerDetailAsync(string playerId, PlayerCardVm? cardHint)
    {
        _playerCts?.Cancel();
        _playerCts = new CancellationTokenSource();
        var ct = _playerCts.Token;

        IsPlayerLoading = true;
        EsportsPlayerSummary? sumModel = null;
        List<PlayerHonorCardVm>? honors = null;
        List<PlayerAppearanceRowVm>? appearances = null;
        List<PlayerChampRowVm>? pool = null;
        List<PlayerMatchRowVm>? games = null;
        List<ChampionBadgeVm>? favs = null;
        List<PlayerPhotoVm>? photos = null;
        try
        {
            var detail = await _shell.ApiClient.GetEsportsPlayerDetailAsync(playerId, ct);
            if (ct.IsCancellationRequested || detail is null) return;

            sumModel = detail.Summary;
            var s = sumModel;
            honors = detail.Honors.Select(h => new PlayerHonorCardVm(h)).ToList();
            appearances = detail.Appearances.Select(a => new PlayerAppearanceRowVm(a)).ToList();
            pool = detail.ChampionPool.Select(p => new PlayerChampRowVm(p)).ToList();
            games = detail.RecentGames.Select(g => new PlayerMatchRowVm(g)).ToList();
            favs = detail.FavChamps.Select(f => new ChampionBadgeVm(f)).ToList();
            photos = detail.Images.Select(i => new PlayerPhotoVm(i)).ToList();

            await RunOnUiAsync(() =>
            {
                PlayerHeaderId = s.DisplayName;
                PlayerHeaderZh = s.NameZh;
                var countryText = string.IsNullOrWhiteSpace(s.CountryZh) ? s.Country : s.CountryZh;
                var ageText = string.IsNullOrWhiteSpace(s.Age) ? "" : $" · {s.Age}岁";
                var birthText = string.IsNullOrWhiteSpace(detail.Birthdate) ? "" : $" ({detail.Birthdate})";
                PlayerBioLine = $"国籍：{countryText}{ageText}{birthText} · 赛区归属：{(string.IsNullOrWhiteSpace(detail.ResidencyZh) ? s.RegionZh : detail.ResidencyZh)}";

                var statusTag = s.IsRetired ? "已退役" : "现役/赛事注册";
                var teamText = string.IsNullOrWhiteSpace(s.TeamZh) ? s.Team : s.TeamZh;
                PlayerTeamLine = $"效力战队：{teamText} · 位置：{s.RoleZh} · 状态：{statusTag}";
                PlayerMetaExtra = !string.IsNullOrWhiteSpace(detail.Contract)
                    ? $"合约到期：{detail.Contract}"
                    : $"累计 Worlds ×{s.WorldsAppearances} · MSI ×{s.MsiAppearances}";
                PlayerSoloqLine = detail.SoloqueueIds.Count > 0
                    ? "排位赛 ID：" + string.Join(" / ", detail.SoloqueueIds.Take(5))
                    : "";

                PlayerStats = detail.CareerStats;
                OnPropertyChanged(nameof(PlayerWinLossSummary));
                OnPropertyChanged(nameof(PlayerAvgKdaSummary));

                PlayerFavChamps.Clear();
                foreach (var fc in favs) PlayerFavChamps.Add(fc);
                OnPropertyChanged(nameof(HasFavChamps));

                PlayerHonors.Clear();
                foreach (var h in honors) PlayerHonors.Add(h);

                PlayerAppearances.Clear();
                foreach (var a in appearances) PlayerAppearances.Add(a);

                PlayerChampPool.Clear();
                foreach (var c in pool) PlayerChampPool.Add(c);

                PlayerRecentGames.Clear();
                foreach (var g in games) PlayerRecentGames.Add(g);

                PlayerGallery.Clear();
                foreach (var ph in photos) PlayerGallery.Add(ph);

                PlayerHeroPortrait = cardHint?.PortraitImage;
                PlayerHeroTeamLogo = cardHint?.TeamLogo;
            });
        }
        finally
        {
            if (!ct.IsCancellationRequested) IsPlayerLoading = false;
        }

        if (sumModel is not null && !ct.IsCancellationRequested)
        {
            var imgTasks = new List<Task>();
            if (!string.IsNullOrWhiteSpace(sumModel.PortraitURLSafe()))
            {
                imgTasks.Add(Task.Run(async () =>
                {
                    var bmp = await _imgCache.GetPortraitBitmapAsync(sumModel.PortraitURLSafe(), 216, 268, ct);
                    if (bmp is not null && !ct.IsCancellationRequested)
                    {
                        await RunOnUiAsync(() =>
                        {
                            PlayerHeroPortrait = bmp;
                            if (cardHint is not null && cardHint.PortraitImage is null) cardHint.PortraitImage = bmp;
                        });
                    }
                }, ct));
            }
            if (!string.IsNullOrWhiteSpace(sumModel.TeamLogoUrl))
            {
                imgTasks.Add(Task.Run(async () =>
                {
                    var bmp = await _imgCache.GetBitmapAsync(sumModel.TeamLogoUrl, 64, ct);
                    if (bmp is not null && !ct.IsCancellationRequested)
                    {
                        await RunOnUiAsync(() =>
                        {
                            PlayerHeroTeamLogo = bmp;
                            if (cardHint is not null && cardHint.TeamLogo is null) cardHint.TeamLogo = bmp;
                        });
                    }
                }, ct));
            }
            if (favs is not null) imgTasks.AddRange(favs.Select(fc => fc.LoadIconAsync(_imgCache)));
            if (honors is not null) imgTasks.AddRange(honors.Select(h => h.LoadLogoAsync(_imgCache)));
            if (appearances is not null) imgTasks.AddRange(appearances.Select(a => a.LoadLogoAsync(_imgCache)));
            if (pool is not null) imgTasks.AddRange(pool.Select(c => c.LoadIconAsync(_imgCache)));
            if (games is not null) imgTasks.AddRange(games.Take(40).Select(g => g.LoadIconAsync(_imgCache)));
            if (photos is not null) imgTasks.AddRange(photos.Take(24).Select(ph => ph.LoadPhotoAsync(_imgCache)));
            await Task.WhenAll(imgTasks);
        }
    }

    private Task LoadListLogosAsync(IEnumerable<TournamentCardVm> items) =>
        Task.WhenAll(items.ToList().Select(item => item.LoadLogosAsync(_imgCache)));

    private static Task RunOnUiAsync(Action action)
    {
        var disp = Application.Current?.Dispatcher;
        if (disp is null || disp.CheckAccess())
        {
            action();
            return Task.CompletedTask;
        }
        return disp.InvokeAsync(action).Task;
    }
}

internal static class EsportsSummaryExt
{
    public static string PortraitURLSafe(this EsportsPlayerSummary s) => s.PortraitUrl ?? "";
}
