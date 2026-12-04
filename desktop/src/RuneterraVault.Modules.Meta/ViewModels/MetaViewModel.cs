using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RuneterraVault.Core.Modular;
using RuneterraVault.Core.Services;

namespace RuneterraVault.Modules.Meta.ViewModels;

public sealed partial class MetaViewModel : ObservableObject
{
    private readonly VaultShellContext _shell;
    private readonly MetaImageCache _imgCache;
    private CancellationTokenSource? _tierCts;
    private CancellationTokenSource? _champCts;
    private CancellationTokenSource? _summonerCts;
    private bool _initialized;
    private List<MetaTierListEntry> _rawTierItems = new();

    public MetaViewModel(VaultShellContext shell)
    {
        _shell = shell;
        _imgCache = new MetaImageCache(shell.ApiClient);
    }

    // Top-level sub-tabs inside 数据: 0=全服英雄梯度榜, 1=英雄深度百科与数据, 2=跨服与模式对比, 3=召唤师实时战绩
    [ObservableProperty] private int _selectedSubTab;
    // Inner tabs inside 英雄深度百科与数据: 0=出装符文加点, 1=克制与搭档, 2=曲线绝活皮肤, 3=背景技能与满级属性
    [ObservableProperty] private int _heroDetailTab;

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isHeroLoading;
    [ObservableProperty] private bool _isSummonerLoading;
    [ObservableProperty] private string _statusBanner = "等待预加载全服英雄数据...";
    [ObservableProperty] private string _patchBadge = "Patch --";
    [ObservableProperty] private string _tierTableHeaderExtra = "禁用率";

    // Selectors
    public ObservableCollection<MetaSelectOption> RegionOptions { get; } = new();
    public ObservableCollection<MetaSelectOption> SummonerRegionOptions { get; } = new();
    public ObservableCollection<MetaSelectOption> ModeOptions { get; } = new();
    public ObservableCollection<MetaSelectOption> TierOptions { get; } = new();
    public ObservableCollection<MetaSelectOption> PositionOptions { get; } = new();

    [ObservableProperty] private MetaSelectOption? _selectedRegion;
    [ObservableProperty] private MetaSelectOption? _selectedMode;
    [ObservableProperty] private MetaSelectOption? _selectedTierFilter;
    [ObservableProperty] private MetaSelectOption? _selectedPosition;
    [ObservableProperty] private string _tierSearchText = "";
    private bool _suppressReload;

    partial void OnSelectedRegionChanged(MetaSelectOption? value)
    {
        if (!_suppressReload && value is not null) _ = ReloadTierListAndActiveHeroAsync();
    }

    partial void OnSelectedModeChanged(MetaSelectOption? value)
    {
        if (!_suppressReload && value is not null)
        {
            TierTableHeaderExtra = string.Equals(value.Key, "arena", StringComparison.OrdinalIgnoreCase) ? "吃鸡 / 均名" : "禁用率";
            _ = ReloadTierListAndActiveHeroAsync();
        }
    }

    partial void OnSelectedTierFilterChanged(MetaSelectOption? value)
    {
        if (!_suppressReload && value is not null) _ = ReloadTierListAndActiveHeroAsync();
    }

    partial void OnSelectedPositionChanged(MetaSelectOption? value)
    {
        if (!_suppressReload && value is not null) _ = LoadTierListAsync(forceRefresh: false);
    }

    partial void OnTierSearchTextChanged(string value) => ApplyTierSearchFilter();

    // Tier List
    public ObservableCollection<MetaTierRowVm> FilteredTierRows { get; } = new();
    [ObservableProperty] private MetaTierRowVm? _selectedTierRow;

    // Champion Quick Picker (Tab 1)
    private List<MetaChampionPickerRowVm> _allChampionPickers = new();
    public ObservableCollection<MetaChampionPickerRowVm> FilteredChampionPickers { get; } = new();
    [ObservableProperty] private string _championSearchText = "";
    [ObservableProperty] private MetaChampionPickerRowVm? _selectedChampionPicker;

    partial void OnChampionSearchTextChanged(string value) => ApplyChampionPickerFilter();

    partial void OnSelectedChampionPickerChanged(MetaChampionPickerRowVm? value)
    {
        if (value is not null && !_suppressHeroPickerSync)
            _ = OpenChampionAsync(value.Key, switchTab: false);
    }

    private bool _suppressHeroPickerSync;

    // Active Hero Analytics Dossier
    [ObservableProperty] private MetaChampionAnalyticsResponse? _activeChampion;
    [ObservableProperty] private BitmapSource? _activeHeroIcon;
    [ObservableProperty] private BitmapSource? _activeHeroSplash;
    [ObservableProperty] private string _heroTagsLine = "";
    [ObservableProperty] private string _heroModeSummaryLine = "";
    [ObservableProperty] private string _heroArenaExtrasLine = "";
    [ObservableProperty] private bool _hasArenaExtras;
    [ObservableProperty] private int _selectedChampionLevel = 18;
    [ObservableProperty] private MetaChartVm? _gameLengthChart;
    [ObservableProperty] private MetaChartVm? _patchTrendChart;

    partial void OnSelectedChampionLevelChanged(int value) => RebuildScaledStats();

    public ObservableCollection<MetaChampionPositionMini> HeroPositions { get; } = new();
    public ObservableCollection<MetaBuildOptionVm> StarterBuilds { get; } = new();
    public ObservableCollection<MetaBuildOptionVm> BootBuilds { get; } = new();
    public ObservableCollection<MetaBuildOptionVm> CoreBuilds { get; } = new();
    public ObservableCollection<MetaBuildOptionVm> PrismBuilds { get; } = new();
    public ObservableCollection<MetaEntityIconVm> SituationalItems { get; } = new();
    public ObservableCollection<MetaBuildOptionVm> SummonerSpellBuilds { get; } = new();
    public ObservableCollection<MetaRunePageVm> RunePages { get; } = new();
    public ObservableCollection<MetaSkillBuildVm> SkillBuilds { get; } = new();
    public ObservableCollection<MetaAugmentEntry> AugmentRecommendations { get; } = new();
    public ObservableCollection<MetaMatchupVm> CountersEasy { get; } = new();
    public ObservableCollection<MetaMatchupVm> CountersHard { get; } = new();
    public ObservableCollection<MetaSynergyVm> HeroSynergies { get; } = new();
    public ObservableCollection<MetaRegionCompareEntry> RegionComparisons { get; } = new();
    public ObservableCollection<MetaLeaderboardVm> HeroLeaderboard { get; } = new();
    public ObservableCollection<MetaSkinStatEntry> HeroSkins { get; } = new();
    public ObservableCollection<MetaSpellVm> HeroSpells { get; } = new();
    public ObservableCollection<MetaScaledStatVm> HeroScaledStats { get; } = new();

    // Cross-Mode Quick Comparison (Ranked vs ARAM vs Arena vs URF) for Tab 2
    public ObservableCollection<MetaRegionCompareEntry> ModeComparisons { get; } = new();

    // Summoner Lookup (Tab 3)
    [ObservableProperty] private MetaSelectOption? _selectedSummonerRegion;
    [ObservableProperty] private string _summonerSearchInput = "Hide on bush#KR1";
    [ObservableProperty] private MetaSummonerProfileResponse? _activeSummoner;
    [ObservableProperty] private BitmapSource? _summonerAvatar;
    [ObservableProperty] private string _summonerBanner = "输入任意区服召唤师 Riot ID（格式：Name#Tag）查询实时排位段位、绝活英雄与对局 OP 分。";

    public ObservableCollection<MetaSummonerRankVm> SummonerRanks { get; } = new();
    public ObservableCollection<MetaSummonerChampVm> SummonerTopChampions { get; } = new();
    public ObservableCollection<MetaSummonerMatchVm> SummonerMatches { get; } = new();

    public Task EnsureInitializedAsync() =>
        _initialized ? Task.CompletedTask : PreloadAsync(forceRefresh: false, CancellationToken.None);

    /// <summary>
    /// Preloads global meta catalog, KR/Global Ranked/ARAM/Arena tier lists, and initial avatars
    /// during startup splash so switching tabs is instantaneous with zero extra server requests.
    /// </summary>
    public async Task PreloadAsync(bool forceRefresh, CancellationToken ct)
    {
        if (_initialized && !forceRefresh) return;
        IsBusy = true;
        try
        {
            var boot = await _shell.ApiClient.GetMetaBootstrapAsync(forceRefresh, ct);
            if (boot is null)
            {
                await RunOnUiAsync(() =>
                {
                    StatusBanner = string.IsNullOrWhiteSpace(_shell.ApiClient.LastMetaError)
                        ? "无法连接全服数据服务端，请检查网络或服务端状态"
                        : $"数据接口暂不可用：{_shell.ApiClient.LastMetaError}";
                });
                return;
            }

            var initialTier = boot.KoreaTierList ?? boot.DefaultTierList;
            if (initialTier is null)
                initialTier = await _shell.ApiClient.GetMetaTierListAsync("kr", "ranked", "emerald_plus", "all", forceRefresh, ct);

            // Also seed session cache with bundled snapshots for instant zero-network mode switches
            if (boot.KoreaTierList is not null)
                _shell.ApiClient.SessionCache.StoreJson("meta:tl:kr:ranked:emerald_plus:all", boot.KoreaTierList);
            if (boot.DefaultTierList is not null)
                _shell.ApiClient.SessionCache.StoreJson("meta:tl:global:ranked:emerald_plus:all", boot.DefaultTierList);
            if (boot.AramTierList is not null)
                _shell.ApiClient.SessionCache.StoreJson("meta:tl:kr:aram:emerald_plus:all", boot.AramTierList);
            if (boot.ArenaTierList is not null)
                _shell.ApiClient.SessionCache.StoreJson("meta:tl:kr:arena:emerald_plus:all", boot.ArenaTierList);

            await RunOnUiAsync(() =>
            {
                _suppressReload = true;
                try
                {
                    PopulateFacetCollection(RegionOptions, boot.Regions);
                    PopulateFacetCollection(SummonerRegionOptions, boot.Regions.Where(r => !string.Equals(r.Key, "global", StringComparison.OrdinalIgnoreCase)));
                    PopulateFacetCollection(ModeOptions, boot.Modes);
                    PopulateFacetCollection(TierOptions, boot.Tiers);
                    PopulateFacetCollection(PositionOptions, boot.Positions);

                    SelectedRegion = RegionOptions.FirstOrDefault(r => r.Key == "kr") ?? RegionOptions.FirstOrDefault();
                    SelectedSummonerRegion = SummonerRegionOptions.FirstOrDefault(r => r.Key == "kr") ?? SummonerRegionOptions.FirstOrDefault();
                    SelectedMode = ModeOptions.FirstOrDefault(m => m.Key == "ranked") ?? ModeOptions.FirstOrDefault();
                    SelectedTierFilter = TierOptions.FirstOrDefault(t => t.Key == "emerald_plus") ?? TierOptions.FirstOrDefault();
                    SelectedPosition = PositionOptions.FirstOrDefault(p => p.Key == "all") ?? PositionOptions.FirstOrDefault();

                    PatchBadge = $"Patch {boot.Patch}";

                    _allChampionPickers = boot.Champions
                        .Select(c => new MetaChampionPickerRowVm(c))
                        .ToList();
                    ApplyChampionPickerFilter();

                    if (initialTier is not null)
                        ApplyTierListResponse(initialTier);
                }
                finally
                {
                    _suppressReload = false;
                }
            });

            _initialized = true;

            // Preload default hero detail FIRST so Hero Dossier + Compare tabs are guaranteed warm immediately,
            // then populate all visible tierlist & picker thumbnails smoothly into session cache.
            var defaultHeroKey = FilteredTierRows.FirstOrDefault()?.Key
                                 ?? _allChampionPickers.FirstOrDefault(c => c.Key.Equals("Ahri", StringComparison.OrdinalIgnoreCase))?.Key
                                 ?? _allChampionPickers.FirstOrDefault()?.Key;
            if (!string.IsNullOrWhiteSpace(defaultHeroKey))
                await OpenChampionAsync(defaultHeroKey, switchTab: false, ct: ct);

            var preloadTierIcons = FilteredTierRows.Take(80).Select(r => r.LoadIconsAsync(_imgCache));
            var preloadChamps = _allChampionPickers.Select(p => p.LoadIconAsync(_imgCache));
            await Task.WhenAll(preloadTierIcons.Concat(preloadChamps));
        }
        finally
        {
            await RunOnUiAsync(() => IsBusy = false);
        }
    }

    public async Task HandleNavigationRequestAsync(MetaNavigationRequest req)
    {
        await EnsureInitializedAsync();
        if (!string.IsNullOrWhiteSpace(req.SummonerRiotId))
        {
            await RunOnUiAsync(() =>
            {
                SummonerSearchInput = req.SummonerRiotId;
                if (!string.IsNullOrWhiteSpace(req.Region))
                    SelectedSummonerRegion = SummonerRegionOptions.FirstOrDefault(r => r.Key.Equals(req.Region, StringComparison.OrdinalIgnoreCase)) ?? SelectedSummonerRegion;
                SelectedSubTab = 3;
            });
            await SearchSummonerAsync();
            return;
        }
        if (!string.IsNullOrWhiteSpace(req.ChampionKey))
        {
            await OpenChampionAsync(req.ChampionKey, switchTab: true, explicitPos: req.Position);
        }
    }

    [RelayCommand]
    private async Task RefreshAllAsync()
    {
        _initialized = false;
        await PreloadAsync(forceRefresh: true, CancellationToken.None);
        _shell.ShowToast("数据快照已更新", $"已拉取最新 {PatchBadge} 全服梯度与英雄数据。");
    }

    [RelayCommand]
    private Task SelectPositionKeyAsync(string? posKey)
    {
        if (string.IsNullOrWhiteSpace(posKey)) return Task.CompletedTask;
        var opt = PositionOptions.FirstOrDefault(p => p.Key.Equals(posKey, StringComparison.OrdinalIgnoreCase));
        if (opt is not null) SelectedPosition = opt;
        return Task.CompletedTask;
    }

    [RelayCommand]
    private async Task OpenTierRowAsync(MetaTierRowVm? row)
    {
        if (row is null) return;
        await OpenChampionAsync(row.Key, switchTab: true, explicitPos: row.Position);
    }

    [RelayCommand]
    private async Task OpenChampionByKeyAsync(string? champKey)
    {
        if (string.IsNullOrWhiteSpace(champKey)) return;
        await OpenChampionAsync(champKey, switchTab: true);
    }

    [RelayCommand]
    private async Task SwitchHeroPositionAsync(MetaChampionPositionMini? posMini)
    {
        if (posMini is null || ActiveChampion is null) return;
        await OpenChampionAsync(ActiveChampion.Encyclopedia.Key, switchTab: false, explicitPos: posMini.Position);
    }

    [RelayCommand]
    private void JumpToResources3D()
    {
        var key = ActiveChampion?.Encyclopedia.Key ?? SelectedChampionPicker?.Key ?? SelectedTierRow?.Key;
        if (string.IsNullOrWhiteSpace(key)) return;
        _shell.NavigateToModule?.Invoke("lol-extractor", new LolNavigationRequest(key));
    }

    [RelayCommand]
    private async Task SearchSummonerFromLeaderboardAsync(MetaLeaderboardVm? row)
    {
        if (row is null || string.IsNullOrWhiteSpace(row.RiotId)) return;
        SummonerSearchInput = row.RiotId;
        var regKey = SelectedRegion?.Key is "global" or null ? "kr" : SelectedRegion.Key;
        SelectedSummonerRegion = SummonerRegionOptions.FirstOrDefault(r => r.Key.Equals(regKey, StringComparison.OrdinalIgnoreCase)) ?? SelectedSummonerRegion;
        SelectedSubTab = 3;
        await SearchSummonerAsync();
    }

    [RelayCommand]
    private async Task SearchSummonerPresetAsync(string? riotId)
    {
        if (string.IsNullOrWhiteSpace(riotId)) return;
        SummonerSearchInput = riotId;
        SelectedSubTab = 3;
        await SearchSummonerAsync();
    }

    [RelayCommand]
    private async Task SearchSummonerAsync()
    {
        var rid = (SummonerSearchInput ?? "").Trim();
        if (string.IsNullOrWhiteSpace(rid)) return;
        var reg = SelectedSummonerRegion?.Key ?? "kr";

        _summonerCts?.Cancel();
        _summonerCts = new CancellationTokenSource();
        var ct = _summonerCts.Token;

        IsSummonerLoading = true;
        try
        {
            var prof = await _shell.ApiClient.GetMetaSummonerProfileAsync(reg, rid, ct);
            if (ct.IsCancellationRequested) return;
            if (prof is null)
            {
                await RunOnUiAsync(() => SummonerBanner = _shell.ApiClient.LastMetaError ?? "未能查询到该召唤师，请检查大区与 Riot ID 格式（如 Hide on bush#KR1）。");
                return;
            }

            var ranks = (prof.Ranks ?? []).Select(r => new MetaSummonerRankVm(r)).ToList();
            var tops = (prof.TopChampions ?? []).Select(c => new MetaSummonerChampVm(c)).ToList();
            var matches = (prof.RecentMatches ?? []).Select(m => new MetaSummonerMatchVm(m)).ToList();

            await RunOnUiAsync(() =>
            {
                ActiveSummoner = prof;
                SummonerAvatar = null;
                SummonerBanner = string.IsNullOrWhiteSpace(prof.ProTeam)
                    ? $"{prof.RiotId} · {prof.RegionZh} · 等级 {prof.Level}"
                    : $"{prof.RiotId} · 职业选手：{prof.ProTeam} {prof.ProNickname} · {prof.RegionZh}";

                SummonerRanks.Clear();
                foreach (var r in ranks) SummonerRanks.Add(r);

                SummonerTopChampions.Clear();
                foreach (var c in tops) SummonerTopChampions.Add(c);

                SummonerMatches.Clear();
                foreach (var m in matches) SummonerMatches.Add(m);
            });

            var imgTasks = new List<Task>();
            if (!string.IsNullOrWhiteSpace(prof.ProfileIconUrl))
                imgTasks.Add(Task.Run(async () =>
                {
                    var bmp = await _imgCache.GetBitmapAsync(prof.ProfileIconUrl, 96, ct);
                    if (bmp is not null && !ct.IsCancellationRequested)
                        await RunOnUiAsync(() => SummonerAvatar = bmp);
                }, ct));
            imgTasks.AddRange(ranks.Select(r => r.LoadIconAsync(_imgCache)));
            imgTasks.AddRange(tops.Select(c => c.LoadIconAsync(_imgCache)));
            imgTasks.AddRange(matches.Select(m => m.LoadIconsAsync(_imgCache)));
            await Task.WhenAll(imgTasks);
        }
        finally
        {
            if (!ct.IsCancellationRequested)
                await RunOnUiAsync(() => IsSummonerLoading = false);
        }
    }

    [RelayCommand]
    private async Task ToggleMatchDetailAsync(MetaSummonerMatchVm? match)
    {
        if (match is null || ActiveSummoner is null) return;
        match.IsExpanded = !match.IsExpanded;
        if (!match.IsExpanded || match.BlueTeam.Count > 0) return;

        match.IsDetailLoading = true;
        try
        {
            var detail = await _shell.ApiClient.GetMetaMatchDetailAsync(
                ActiveSummoner.Region, match.GameId, match.Model.CreatedAt, ActiveSummoner.RiotId);
            if (detail is not null && detail.Participants.Count > 0)
            {
                var blue = new List<MetaMatchParticipantVm>();
                var red = new List<MetaMatchParticipantVm>();
                foreach (var p in detail.Participants)
                {
                    var pvm = new MetaMatchParticipantVm(p);
                    if (string.Equals(p.TeamKey, "RED", StringComparison.OrdinalIgnoreCase))
                        red.Add(pvm);
                    else
                        blue.Add(pvm);
                }
                await RunOnUiAsync(() =>
                {
                    match.BlueTeam.Clear();
                    foreach (var p in blue) match.BlueTeam.Add(p);
                    match.RedTeam.Clear();
                    foreach (var p in red) match.RedTeam.Add(p);
                });
                await Task.WhenAll(blue.Concat(red).Select(p => p.LoadIconsAsync(_imgCache)));
            }
        }
        finally
        {
            await RunOnUiAsync(() => match.IsDetailLoading = false);
        }
    }

    private async Task ReloadTierListAndActiveHeroAsync()
    {
        await LoadTierListAsync(forceRefresh: false);
        if (ActiveChampion is not null)
            await OpenChampionAsync(ActiveChampion.Encyclopedia.Key, switchTab: false);
    }

    private async Task LoadTierListAsync(bool forceRefresh)
    {
        _tierCts?.Cancel();
        _tierCts = new CancellationTokenSource();
        var ct = _tierCts.Token;

        var reg = SelectedRegion?.Key ?? "kr";
        var mode = SelectedMode?.Key ?? "ranked";
        var tier = SelectedTierFilter?.Key ?? "emerald_plus";
        var pos = SelectedPosition?.Key ?? "all";

        IsBusy = true;
        try
        {
            var resp = await _shell.ApiClient.GetMetaTierListAsync(reg, mode, tier, pos, forceRefresh, ct);
            if (ct.IsCancellationRequested || resp is null) return;
            await RunOnUiAsync(() => ApplyTierListResponse(resp));
            await Task.WhenAll(FilteredTierRows.Take(35).Select(r => r.LoadIconsAsync(_imgCache)));
            if (!ct.IsCancellationRequested)
                await Task.WhenAll(FilteredTierRows.Skip(35).Take(60).Select(r => r.LoadIconsAsync(_imgCache)));
        }
        finally
        {
            if (!ct.IsCancellationRequested)
                await RunOnUiAsync(() => IsBusy = false);
        }
    }

    public async Task OpenChampionAsync(string champKeyOrId, bool switchTab = true, string? explicitPos = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(champKeyOrId)) return;

        if (switchTab)
            await RunOnUiAsync(() => SelectedSubTab = 1);

        _champCts?.Cancel();
        _champCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token = _champCts.Token;

        var reg = SelectedRegion?.Key ?? "kr";
        var mode = SelectedMode?.Key ?? "ranked";
        var tier = SelectedTierFilter?.Key ?? "emerald_plus";
        var pos = !string.IsNullOrWhiteSpace(explicitPos)
            ? explicitPos
            : (SelectedPosition?.Key ?? "all");

        await RunOnUiAsync(() =>
        {
            IsHeroLoading = true;
            var matchPicker = FindChampionPicker(champKeyOrId);
            if (matchPicker is not null && !ReferenceEquals(SelectedChampionPicker, matchPicker))
            {
                _suppressHeroPickerSync = true;
                SelectedChampionPicker = matchPicker;
                _suppressHeroPickerSync = false;
            }
        });

        try
        {
            var detail = await _shell.ApiClient.GetMetaChampionDetailAsync(champKeyOrId, reg, mode, tier, pos, token);
            if (token.IsCancellationRequested || detail is null) return;

            var enc = detail.Encyclopedia;
            var positions = detail.Positions;
            var starters = detail.StarterItems.Select(b => new MetaBuildOptionVm(b)).ToList();
            var boots = detail.Boots.Select(b => new MetaBuildOptionVm(b)).ToList();
            var cores = detail.CoreItems.Select(b => new MetaBuildOptionVm(b)).ToList();
            var prisms = detail.PrismItems.Select(b => new MetaBuildOptionVm(b)).ToList();
            var lasts = detail.LastItems.Select(i => new MetaEntityIconVm(i)).ToList();
            var spells = detail.SummonerSpells.Select(s => new MetaBuildOptionVm(s)).ToList();
            var runes = detail.Runes.Select(r => new MetaRunePageVm(r)).ToList();
            var skills = detail.Skills.Select(s => new MetaSkillBuildVm(s)).ToList();
            var easy = detail.CountersEasy.Select(m => new MetaMatchupVm(m)).ToList();
            var hard = detail.CountersHard.Select(m => new MetaMatchupVm(m)).ToList();
            var syns = detail.Synergies.Select(s => new MetaSynergyVm(s)).ToList();
            var lb = detail.Leaderboard.Select(l => new MetaLeaderboardVm(l)).ToList();
            var heroSpells = new List<MetaSpellVm> { new(enc.Passive) };
            heroSpells.AddRange(enc.Spells.Select(sp => new MetaSpellVm(sp)));

            var glChart = MetaChartBuilder.BuildGameLengthChart(detail.GameLengths);
            var trChart = MetaChartBuilder.BuildPatchTrendChart(detail.Trends);

            // Gather mode comparison across Ranked / ARAM / Arena / URF from local cache/server cleanly
            var modeRows = await BuildCrossModeComparisonAsync(enc.ChampionId, reg, tier, token);

            await RunOnUiAsync(() =>
            {
                ActiveChampion = detail;
                ActiveHeroIcon = null;
                ActiveHeroSplash = null;
                HeroTagsLine = $"{string.Join(" / ", enc.TagsZh)} · {enc.NameEn} · {detail.Patch}";
                HeroModeSummaryLine = $"{detail.RegionZh} · {detail.ModeZh} · {detail.PositionZh} · {detail.TierZh}";
                HasArenaExtras = detail.FirstPlaceRate > 0;
                HeroArenaExtrasLine = HasArenaExtras
                    ? $"吃鸡率 {detail.FirstPlaceRate:F1}% · 平均排名 第 {detail.AvgPlace:F2} 名"
                    : "";
                GameLengthChart = glChart;
                PatchTrendChart = trChart;

                ReplaceCollection(HeroPositions, positions);
                ReplaceCollection(StarterBuilds, starters);
                ReplaceCollection(BootBuilds, boots);
                ReplaceCollection(CoreBuilds, cores);
                ReplaceCollection(PrismBuilds, prisms);
                ReplaceCollection(SituationalItems, lasts);
                ReplaceCollection(SummonerSpellBuilds, spells);
                ReplaceCollection(RunePages, runes);
                ReplaceCollection(SkillBuilds, skills);
                ReplaceCollection(AugmentRecommendations, detail.Augments);
                ReplaceCollection(CountersEasy, easy);
                ReplaceCollection(CountersHard, hard);
                ReplaceCollection(HeroSynergies, syns);
                ReplaceCollection(RegionComparisons, detail.RegionComparisons);
                ReplaceCollection(ModeComparisons, modeRows);
                ReplaceCollection(HeroLeaderboard, lb);
                ReplaceCollection(HeroSkins, detail.Skins);
                ReplaceCollection(HeroSpells, heroSpells);
                RebuildScaledStats();
            });

            // Load hero images smoothly
            var iconTasks = new List<Task>
            {
                Task.Run(async () =>
                {
                    var bmp = await _imgCache.GetBitmapAsync(enc.IconUrl, 96, token);
                    if (bmp is not null && !token.IsCancellationRequested)
                        await RunOnUiAsync(() => ActiveHeroIcon = bmp);
                }, token),
                Task.Run(async () =>
                {
                    var splash = await _imgCache.GetBitmapAsync(enc.SplashUrl, 900, token);
                    if (splash is not null && !token.IsCancellationRequested)
                        await RunOnUiAsync(() => ActiveHeroSplash = splash);
                }, token)
            };
            iconTasks.AddRange(heroSpells.Select(s => s.LoadIconAsync(_imgCache)));
            iconTasks.AddRange(starters.Select(b => b.LoadIconsAsync(_imgCache)));
            iconTasks.AddRange(boots.Select(b => b.LoadIconsAsync(_imgCache)));
            iconTasks.AddRange(cores.Select(b => b.LoadIconsAsync(_imgCache)));
            iconTasks.AddRange(prisms.Select(b => b.LoadIconsAsync(_imgCache)));
            iconTasks.AddRange(lasts.Select(b => b.LoadIconAsync(_imgCache)));
            iconTasks.AddRange(spells.Select(b => b.LoadIconsAsync(_imgCache)));
            iconTasks.AddRange(runes.Select(r => r.LoadIconsAsync(_imgCache)));
            iconTasks.AddRange(easy.Select(m => m.LoadIconAsync(_imgCache)));
            iconTasks.AddRange(hard.Select(m => m.LoadIconAsync(_imgCache)));
            iconTasks.AddRange(syns.Select(s => s.LoadIconAsync(_imgCache)));
            iconTasks.AddRange(lb.Select(l => l.LoadIconAsync(_imgCache)));
            await Task.WhenAll(iconTasks);
        }
        finally
        {
            if (!token.IsCancellationRequested)
                await RunOnUiAsync(() => IsHeroLoading = false);
        }
    }

    private async Task<List<MetaRegionCompareEntry>> BuildCrossModeComparisonAsync(int champId, string reg, string tier, CancellationToken ct)
    {
        var modes = new (string Key, string Label)[]
        {
            ("ranked", "单双排位 (Ranked)"),
            ("aram", "极地大乱斗 (ARAM)"),
            ("arena", "斗魂竞技场 (Arena)"),
            ("urf", "无限火力 (URF)"),
        };
        var outList = new MetaRegionCompareEntry?[modes.Length];
        await Task.WhenAll(modes.Select(async (m, idx) =>
        {
            var tl = await _shell.ApiClient.GetMetaTierListAsync(reg, m.Key, tier, "all", false, ct);
            var hit = tl?.Items.FirstOrDefault(i => i.ChampionId == champId);
            if (hit is not null)
            {
                outList[idx] = new MetaRegionCompareEntry
                {
                    Region = m.Key,
                    RegionZh = m.Label,
                    Position = m.Key == "arena" ? $"吃鸡 {hit.FirstPlaceRate:F1}%" : hit.PositionZh,
                    TierLabel = hit.TierLabel,
                    Rank = hit.Rank,
                    WinRate = hit.WinRate,
                    PickRate = hit.PickRate,
                    BanRate = hit.BanRate,
                    Kda = hit.Kda,
                    Play = hit.Play
                };
            }
        }));
        return outList.Where(x => x is not null).Cast<MetaRegionCompareEntry>().ToList();
    }

    private void RebuildScaledStats()
    {
        HeroScaledStats.Clear();
        var st = ActiveChampion?.Encyclopedia.Stats;
        if (st is null) return;
        int lv = Math.Clamp(SelectedChampionLevel, 1, 18);
        HeroScaledStats.Add(new("生命值", $"{MetaChampionStatsBase.ScaleStat(st.Hp, st.HpPerLevel, lv):F0}", $"+{st.HpPerLevel:F0}/级"));
        HeroScaledStats.Add(new(string.IsNullOrWhiteSpace(st.Partype) ? "能量/法力" : st.Partype, $"{MetaChampionStatsBase.ScaleStat(st.Mp, st.MpPerLevel, lv):F0}", $"+{st.MpPerLevel:F0}/级"));
        HeroScaledStats.Add(new("攻击力", $"{MetaChampionStatsBase.ScaleStat(st.AttackDamage, st.AttackDamagePerLevel, lv):F1}", $"+{st.AttackDamagePerLevel:F2}/级"));
        HeroScaledStats.Add(new("攻击速度", $"{MetaChampionStatsBase.ScaleAttackSpeed(st.AttackSpeed, st.AttackSpeedPerLevel, lv):F3}", $"+{st.AttackSpeedPerLevel:F2}%/级"));
        HeroScaledStats.Add(new("护甲", $"{MetaChampionStatsBase.ScaleStat(st.Armor, st.ArmorPerLevel, lv):F1}", $"+{st.ArmorPerLevel:F2}/级"));
        HeroScaledStats.Add(new("魔法抗性", $"{MetaChampionStatsBase.ScaleStat(st.MagicResist, st.MagicResistPerLevel, lv):F1}", $"+{st.MagicResistPerLevel:F2}/级"));
        HeroScaledStats.Add(new("移动速度", $"{st.MoveSpeed:F0}", "固定"));
        HeroScaledStats.Add(new("攻击距离", $"{st.AttackRange:F0}", "固定"));
    }

    private void ApplyTierListResponse(MetaTierListResponse resp)
    {
        _rawTierItems = resp.Items;
        PatchBadge = $"Patch {resp.Patch}";
        StatusBanner = $"{resp.RegionZh} · {resp.ModeZh} · {resp.TierZh} · 共 {_rawTierItems.Count} 条榜单记录";
        ApplyTierSearchFilter();
    }

    private void ApplyTierSearchFilter()
    {
        var q = (TierSearchText ?? "").Trim();
        var posKey = SelectedPosition?.Key ?? "all";
        var modeKey = SelectedMode?.Key ?? "ranked";

        IEnumerable<MetaTierListEntry> seq = _rawTierItems;
        if (modeKey == "ranked" && posKey != "all")
            seq = seq.Where(x => string.Equals(x.Position, posKey, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrEmpty(q))
        {
            seq = seq.Where(x =>
                x.DisplayZh.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                x.Key.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                x.NameZh.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        FilteredTierRows.Clear();
        foreach (var item in seq)
            FilteredTierRows.Add(new MetaTierRowVm(item));
    }

    private void ApplyChampionPickerFilter()
    {
        var q = (ChampionSearchText ?? "").Trim();
        FilteredChampionPickers.Clear();
        foreach (var p in _allChampionPickers)
        {
            if (string.IsNullOrEmpty(q) ||
                p.DisplayZh.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                p.Key.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                p.Model.NameZh.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                FilteredChampionPickers.Add(p);
            }
        }
    }

    private MetaChampionPickerRowVm? FindChampionPicker(string query)
    {
        var compact = query.Replace(" ", "").Replace("'", "").Replace(".", "").Replace("-", "");
        return _allChampionPickers.FirstOrDefault(p =>
                   p.Key.Equals(query, StringComparison.OrdinalIgnoreCase) ||
                   p.Model.Slug.Equals(compact, StringComparison.OrdinalIgnoreCase) ||
                   p.Model.TitleZh.Equals(query, StringComparison.OrdinalIgnoreCase) ||
                   p.Model.NameZh.Equals(query, StringComparison.OrdinalIgnoreCase))
               ?? _allChampionPickers.FirstOrDefault(p =>
                   p.DisplayZh.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                   p.Key.Contains(compact, StringComparison.OrdinalIgnoreCase));
    }

    private static void PopulateFacetCollection(ObservableCollection<MetaSelectOption> target, IEnumerable<MetaSelectOption> items)
    {
        target.Clear();
        foreach (var it in items) target.Add(it);
    }

    private static void ReplaceCollection<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        target.Clear();
        foreach (var it in items) target.Add(it);
    }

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
