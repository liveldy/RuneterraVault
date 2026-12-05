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
    private readonly LeagueClientLcuService _lcu;
    private readonly SgpMatchClient _sgp;
    private CancellationTokenSource? _tierCts;
    private CancellationTokenSource? _champCts;
    private CancellationTokenSource? _summonerCts;
    private bool _initialized;
    private bool _tftLoaded;
    private string _rawPatch = "15.22.1";
    private List<MetaTierListEntry> _rawTierItems = new();
    private List<MetaMayhemAugmentVm> _allMayhemAugments = new();
    private List<MetaTftDeckVm> _allTftDecks = new();
    private List<MetaTftChampionVm> _allTftChamps = new();
    private List<MetaTftAugmentVm> _allTftAugs = new();
    private List<MetaTftItemVm> _allTftItems = new();

    public MetaViewModel(VaultShellContext shell)
    {
        _shell = shell;
        _imgCache = new MetaImageCache(shell.ApiClient);
        _lcu = new LeagueClientLcuService(shell.Settings);
        _sgp = new SgpMatchClient(_lcu);
        foreach (var srv in SgpMatchClient.Servers.Where(s => s.IsTencent))
            CnSgpServerOptions.Add(new MetaSelectOption { Key = srv.SgpServerId, Label = $"国服 · {srv.NameZh}" });
        SelectedCnSgpServer = CnSgpServerOptions.FirstOrDefault();
    }

    // Game switcher: 0 = 英雄联盟 (LoL), 1 = 云顶之弈 (TFT)
    [ObservableProperty] private int _selectedGameIndex;
    public bool IsLolGameMode => SelectedGameIndex == 0;
    public bool IsTftGameMode => SelectedGameIndex == 1;

    partial void OnSelectedGameIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsLolGameMode));
        OnPropertyChanged(nameof(IsTftGameMode));
        OnPropertyChanged(nameof(ActiveHeaderBanner));
        if (value == 1 && !_tftLoaded)
            _ = LoadTftDataAsync(forceRefresh: false);
    }

    // Top-level sub-tabs inside LoL 数据: 0=全服英雄梯度榜, 1=英雄深度数据与百科 (含跨服/全模式对比), 2=海克斯大乱斗图鉴, 3=召唤师实时战绩
    [ObservableProperty] private int _selectedSubTab;
    // Inner tabs inside 英雄深度数据与百科: 0=出装符文加点, 1=克制与搭档, 2=跨服与全模式对比, 3=曲线绝活皮肤, 4=背景技能与满级属性
    [ObservableProperty] private int _heroDetailTab;
    // Top-level sub-tabs inside TFT 云顶之弈: 0=版本热门阵容榜, 1=弈子梯度与出装库, 2=海克斯与装备合成矩阵
    [ObservableProperty] private int _tftSubTab;

    partial void OnSelectedSubTabChanged(int value)
    {
        if (value == 2 && _allMayhemAugments.Count == 0)
            _ = LoadMayhemAugmentsAsync(forceRefresh: false);
        else if (value == 3 && ProAccountOptions.Count == 0)
            _ = LoadProAccountsAsync(null);
    }

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isHeroLoading;
    [ObservableProperty] private bool _isSummonerLoading;
    [ObservableProperty] private string _statusBanner = "等待预加载全服英雄数据...";
    [ObservableProperty] private string _patchBadge = "Patch --";
    [ObservableProperty] private string _tierTableHeaderExtra = "禁用率";

    public string ActiveHeaderBanner => IsTftGameMode ? TftBanner : StatusBanner;
    partial void OnStatusBannerChanged(string value) => OnPropertyChanged(nameof(ActiveHeaderBanner));
    partial void OnTftBannerChanged(string value) => OnPropertyChanged(nameof(ActiveHeaderBanner));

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

    // Cross-Mode Quick Comparison (Ranked vs ARAM vs Mayhem vs Arena vs URF) inside Hero Dossier
    public ObservableCollection<MetaRegionCompareEntry> ModeComparisons { get; } = new();

    // Hextech Mayhem Augment Encyclopedia & Champion Matrix (Tab 2)
    public string[] MayhemRarityFilters { get; } = ["全部", "棱彩海克斯", "黄金海克斯", "白银海克斯"];
    public ObservableCollection<MetaMayhemAugmentVm> FilteredMayhemAugments { get; } = new();
    [ObservableProperty] private string _selectedMayhemRarity = "全部";
    [ObservableProperty] private string _mayhemSearchText = "";
    [ObservableProperty] private MetaMayhemAugmentVm? _selectedMayhemAugment;
    [ObservableProperty] private bool _isMayhemLoading;
    [ObservableProperty] private string _mayhemBanner = "收录全部海克斯大乱斗强化符文与全英雄适配胜率矩阵";

    partial void OnSelectedMayhemRarityChanged(string value) => ApplyMayhemFilter();
    partial void OnMayhemSearchTextChanged(string value) => ApplyMayhemFilter();
    partial void OnSelectedMayhemAugmentChanged(MetaMayhemAugmentVm? value)
    {
        if (value is not null)
            _ = value.LoadChampionIconsAsync(_imgCache);
    }

    // TFT Analytics (IsTftGameMode)
    public string[] TftTierFilters { get; } = ["全部", "OP", "S", "A", "B"];
    public string[] TftCostFilters { get; } = ["全部费用", "5 费", "4 费", "3 费", "2 费", "1 费"];
    public string[] TftAugTierFilters { get; } = ["全部", "棱彩海克斯", "黄金海克斯", "白银海克斯"];
    public ObservableCollection<MetaTftDeckVm> FilteredTftDecks { get; } = new();
    public ObservableCollection<MetaTftChampionVm> FilteredTftChampions { get; } = new();
    public ObservableCollection<MetaTftAugmentVm> FilteredTftAugments { get; } = new();
    public ObservableCollection<MetaTftItemVm> FilteredTftItems { get; } = new();
    [ObservableProperty] private MetaTftDeckVm? _selectedTftDeck;
    [ObservableProperty] private string _selectedTftTierFilter = "全部";
    [ObservableProperty] private string _tftDeckSearchText = "";
    [ObservableProperty] private string _selectedTftCostFilter = "全部费用";
    [ObservableProperty] private string _tftChampSearchText = "";
    [ObservableProperty] private string _selectedTftAugTierFilter = "全部";
    [ObservableProperty] private string _tftAugSearchText = "";
    [ObservableProperty] private string _tftItemSearchText = "";
    [ObservableProperty] private bool _isTftLoading;
    [ObservableProperty] private string _tftBanner = "云顶之弈版本热门阵容、4×7 棋盘站位、三件套核心与装备合成公式";

    partial void OnSelectedTftTierFilterChanged(string value) => ApplyTftDeckFilter();
    partial void OnTftDeckSearchTextChanged(string value) => ApplyTftDeckFilter();
    partial void OnSelectedTftCostFilterChanged(string value) => ApplyTftChampionFilter();
    partial void OnTftChampSearchTextChanged(string value) => ApplyTftChampionFilter();
    partial void OnSelectedTftAugTierFilterChanged(string value) => ApplyTftAugmentFilter();
    partial void OnTftAugSearchTextChanged(string value) => ApplyTftAugmentFilter();
    partial void OnTftItemSearchTextChanged(string value) => ApplyTftItemFilter();
    partial void OnTftSubTabChanged(int value) => HydrateVisibleTftTabIcons();

    partial void OnSelectedTftDeckChanged(MetaTftDeckVm? value)
    {
        if (value is not null)
            _ = value.LoadAssetsAsync(_imgCache);
    }

    // Summoner Lookup (Tab 3)
    public ObservableCollection<MetaProAccountPreset> ProAccountOptions { get; } = new();
    public ObservableCollection<MetaSelectOption> CnSgpServerOptions { get; } = new();
    [ObservableProperty] private MetaSelectOption? _selectedCnSgpServer;
    [ObservableProperty] private MetaProAccountPreset? _selectedProAccount;
    private bool _suppressProAutoSearch;
    [ObservableProperty] private MetaSelectOption? _selectedSummonerRegion;
    public bool IsCnSummonerRegion => string.Equals(SelectedSummonerRegion?.Key, "cn", StringComparison.OrdinalIgnoreCase);

    partial void OnSelectedSummonerRegionChanged(MetaSelectOption? value)
    {
        OnPropertyChanged(nameof(IsCnSummonerRegion));
        if (IsCnSummonerRegion && (string.IsNullOrWhiteSpace(SummonerSearchInput) || string.Equals(SummonerSearchInput, "Hide on bush#KR1", StringComparison.OrdinalIgnoreCase)))
            SummonerSearchInput = "me";
    }
    [ObservableProperty] private string _summonerSearchInput = "me";
    [ObservableProperty] private MetaSummonerProfileResponse? _activeSummoner;
    [ObservableProperty] private BitmapSource? _summonerAvatar;
    [ObservableProperty] private string _summonerBanner = "";
    [ObservableProperty] private string _summonerMmrScore = "--";
    [ObservableProperty] private string _summonerMmrMeta = "";
    [ObservableProperty] private string _summonerWinRateText = "--";
    [ObservableProperty] private string _summonerKdaSummary = "--";
    [ObservableProperty] private string _summonerOpAvgText = "--";
    [ObservableProperty] private string _summonerKpText = "--";
    [ObservableProperty] private string _summonerDmgShareText = "--";
    [ObservableProperty] private string _summonerCsMinText = "--";
    [ObservableProperty] private string _summonerDpmGpmText = "--";
    [ObservableProperty] private string _summonerVisionMvpText = "--";
    [ObservableProperty] private string _summonerStreakText = "";

    partial void OnSelectedProAccountChanged(MetaProAccountPreset? value)
    {
        if (value is null || _suppressProAutoSearch) return;
        SummonerSearchInput = value.RiotId;
        var regKey = value.Region.ToLowerInvariant();
        SelectedSummonerRegion = SummonerRegionOptions.FirstOrDefault(r => r.Key.Equals(regKey, StringComparison.OrdinalIgnoreCase)) ?? SelectedSummonerRegion;
        _ = SearchSummonerAsync();
    }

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
                    PopulateFacetCollection(SummonerRegionOptions, boot.Regions.Where(r =>
                        !string.Equals(r.Key, "global", StringComparison.OrdinalIgnoreCase)));
                    PopulateFacetCollection(ModeOptions, boot.Modes);
                    PopulateFacetCollection(TierOptions, boot.Tiers);
                    PopulateFacetCollection(PositionOptions, boot.Positions);

                    SelectedRegion = RegionOptions.FirstOrDefault(r => r.Key == "kr") ?? RegionOptions.FirstOrDefault();
                    SelectedSummonerRegion = SummonerRegionOptions.FirstOrDefault(r => r.Key == "cn")
                                             ?? SummonerRegionOptions.FirstOrDefault(r => r.Key == "kr")
                                             ?? SummonerRegionOptions.FirstOrDefault();
                    SelectedMode = ModeOptions.FirstOrDefault(m => m.Key == "ranked") ?? ModeOptions.FirstOrDefault();
                    SelectedTierFilter = TierOptions.FirstOrDefault(t => t.Key == "emerald_plus") ?? TierOptions.FirstOrDefault();
                    SelectedPosition = PositionOptions.FirstOrDefault(p => p.Key == "all") ?? PositionOptions.FirstOrDefault();

                    _rawPatch = string.IsNullOrWhiteSpace(boot.Patch) ? _rawPatch : boot.Patch;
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

            var preloadTierIcons = FilteredTierRows.Take(35).Select(r => r.LoadIconsAsync(_imgCache));
            var preloadChamps = _allChampionPickers.Take(36).Select(p => p.LoadIconAsync(_imgCache));
            await Task.WhenAll(preloadTierIcons.Concat(preloadChamps));

            // Warm Pro Accounts Dropdown, Mayhem Augments, and TFT Bootstrap during startup preload for instant tab switches
            await Task.WhenAll(LoadProAccountsAsync(null, ct), LoadMayhemAugmentsAsync(false, ct), LoadTftDataAsync(false, ct));
            _ = Task.WhenAll(_allChampionPickers.Skip(36).Select(p => p.LoadIconAsync(_imgCache)));
        }
        finally
        {
            await RunOnUiAsync(() => IsBusy = false);
        }
    }

    public async Task HandleNavigationRequestAsync(MetaNavigationRequest req)
    {
        await EnsureInitializedAsync();
        if (string.Equals(req.GameMode, "tft", StringComparison.OrdinalIgnoreCase))
        {
            await RunOnUiAsync(() => SelectedGameIndex = 1);
            if (!_tftLoaded) await LoadTftDataAsync(false);
            return;
        }

        await RunOnUiAsync(() => SelectedGameIndex = 0);

        if (!string.IsNullOrWhiteSpace(req.ProPlayerQuery) || !string.IsNullOrWhiteSpace(req.SummonerRiotId))
        {
            string? resolvedRiotId = req.SummonerRiotId;
            string? resolvedReg = req.Region;
            if (!string.IsNullOrWhiteSpace(req.ProPlayerQuery))
            {
                var prosResp = await _shell.ApiClient.GetMetaProAccountsAsync(req.ProPlayerQuery);
                var hit = prosResp?.Items.FirstOrDefault(p =>
                    p.Player.Equals(req.ProPlayerQuery, StringComparison.OrdinalIgnoreCase));
                if (hit is not null && !string.IsNullOrWhiteSpace(hit.RiotId))
                {
                    resolvedRiotId = hit.RiotId;
                    resolvedReg = hit.Region.ToLowerInvariant();
                }
            }
            if (string.IsNullOrWhiteSpace(resolvedRiotId))
                resolvedRiotId = req.ProPlayerQuery;

            await RunOnUiAsync(() =>
            {
                _suppressProAutoSearch = true;
                try
                {
                    if (!string.IsNullOrWhiteSpace(resolvedRiotId))
                    {
                        SummonerSearchInput = resolvedRiotId!;
                        SelectedProAccount = ProAccountOptions.FirstOrDefault(p =>
                            p.RiotId.Equals(resolvedRiotId, StringComparison.OrdinalIgnoreCase) ||
                            (!string.IsNullOrWhiteSpace(req.ProPlayerQuery) && p.Player.Equals(req.ProPlayerQuery, StringComparison.OrdinalIgnoreCase)));
                    }
                    if (!string.IsNullOrWhiteSpace(resolvedReg))
                        SelectedSummonerRegion = SummonerRegionOptions.FirstOrDefault(r => r.Key.Equals(resolvedReg, StringComparison.OrdinalIgnoreCase)) ?? SelectedSummonerRegion;
                    SelectedSubTab = 3;
                }
                finally
                {
                    _suppressProAutoSearch = false;
                }
            });
            await SearchSummonerAsync();
            return;
        }
        if (req.SubTabIndex is int tabIdx)
            await RunOnUiAsync(() => SelectedSubTab = tabIdx);
        if (!string.IsNullOrWhiteSpace(req.ChampionKey))
        {
            if (!string.IsNullOrWhiteSpace(req.Mode))
            {
                var targetMode = ModeOptions.FirstOrDefault(m => m.Key.Equals(req.Mode, StringComparison.OrdinalIgnoreCase));
                if (targetMode is not null) SelectedMode = targetMode;
            }
            await OpenChampionAsync(req.ChampionKey, switchTab: true, explicitPos: req.Position);
        }
    }

    [RelayCommand]
    private async Task RefreshAllAsync()
    {
        if (IsTftGameMode)
        {
            await LoadTftDataAsync(forceRefresh: true);
            _shell.ShowToast("云顶之弈数据已刷新", "已拉取最新阵容胜率、棋盘站位与装备合成数据。");
            return;
        }
        _initialized = false;
        await PreloadAsync(forceRefresh: true, CancellationToken.None);
        _shell.ShowToast("数据快照已更新", $"已拉取最新 {PatchBadge} 全服梯度与英雄数据。");
    }

    [RelayCommand]
    private void SelectGameMode(string idxStr)
    {
        if (int.TryParse(idxStr, out int i)) SelectedGameIndex = i;
    }

    [RelayCommand]
    private void OpenAugmentCatalogEntry(MetaAugmentEntry? aug)
    {
        SelectedSubTab = 2;
        if (aug is null) return;
        var hit = _allMayhemAugments.FirstOrDefault(a => a.Id == aug.Id)
                  ?? _allMayhemAugments.FirstOrDefault(a => a.Name.Equals(aug.Name, StringComparison.OrdinalIgnoreCase));
        if (hit is not null)
        {
            SelectedMayhemRarity = "全部";
            MayhemSearchText = "";
            SelectedMayhemAugment = hit;
        }
        else
        {
            MayhemSearchText = aug.Name;
        }
    }

    [RelayCommand]
    private async Task OpenMayhemHeroAsync(MetaMayhemHeroFitVm? fit)
    {
        if (fit is null) return;
        var mayhemMode = ModeOptions.FirstOrDefault(m => m.Key.Equals("aram_mayhem", StringComparison.OrdinalIgnoreCase));
        if (mayhemMode is not null) SelectedMode = mayhemMode;
        var targetKey = !string.IsNullOrWhiteSpace(fit.Key) ? fit.Key : fit.ChampionId.ToString();
        await OpenChampionAsync(targetKey, switchTab: true);
    }

    [RelayCommand]
    private void CopyTftTeamCode(string? teamCode)
    {
        if (string.IsNullOrWhiteSpace(teamCode)) return;
        try
        {
            Clipboard.SetText(teamCode.Trim());
            _shell.ShowToast("已复制阵容代码", "可在云顶之弈客户端「阵容编辑 → 导入阵容代码」直接粘贴使用。");
        }
        catch { }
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
        var reg = SelectedSummonerRegion?.Key ?? "kr";
        var rid = (SummonerSearchInput ?? "").Trim();
        if (string.IsNullOrWhiteSpace(rid))
        {
            if (string.Equals(reg, "cn", StringComparison.OrdinalIgnoreCase))
                rid = "me";
            else
                return;
        }

        _summonerCts?.Cancel();
        _summonerCts = new CancellationTokenSource();
        var ct = _summonerCts.Token;

        IsSummonerLoading = true;
        try
        {
            MetaSummonerProfileResponse? prof;
            if (string.Equals(reg, "cn", StringComparison.OrdinalIgnoreCase))
            {
                var cat = _allChampionPickers.Select(x => x.Model).ToList();
                prof = await _sgp.QuerySummonerProfileAsync(rid, SelectedCnSgpServer?.Key, cat, _rawPatch, ct);
                if (ct.IsCancellationRequested) return;
                if (prof is null)
                {
                    await RunOnUiAsync(() => SummonerBanner = _sgp.LastError ?? "国服客户端查询未命中，请确认英雄联盟客户端已运行。");
                    return;
                }
            }
            else
            {
                prof = await _shell.ApiClient.GetMetaSummonerProfileAsync(reg, rid, ct);
                if (ct.IsCancellationRequested) return;
                if (prof is null)
                {
                    await RunOnUiAsync(() => SummonerBanner = _shell.ApiClient.LastMetaError ?? "未能查询到该召唤师，请检查大区与 Riot ID 格式（如 Hide on bush#KR1）。");
                    return;
                }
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
                    : $"{prof.RiotId} · {prof.ProTeam} {prof.ProNickname} · {prof.RegionZh}";

                SummonerMmrScore = prof.EstimatedMmr > 0 ? $"{prof.EstimatedMmr}" : "--";
                SummonerMmrMeta = prof.EstimatedMmr > 0 ? $"{prof.MmrGrade} 级 · {prof.MmrTierHint}" : "";
                SummonerWinRateText = $"{prof.RecentWinRate:F1}%";
                SummonerKdaSummary = string.IsNullOrWhiteSpace(prof.AvgKdaLine) ? $"{prof.AvgKdaRatio:F2}" : $"{prof.AvgKdaRatio:F2} ({prof.AvgKdaLine})";
                SummonerOpAvgText = $"{prof.AvgOpScore:F1}";
                SummonerKpText = prof.AvgKp > 0 ? $"{prof.AvgKp:F1}%" : "--";
                SummonerDmgShareText = prof.AvgDmgShare > 0 ? $"{prof.AvgDmgShare:F1}%" : "--";
                SummonerCsMinText = $"{prof.AvgCsPerMin:F1}/m";
                SummonerDpmGpmText = $"{prof.AvgDpm} / {prof.AvgGpm}";
                SummonerVisionMvpText = $"视野 {prof.AvgVision:F1} · MVP {prof.MvpCount} · SVP {prof.SvpCount}";
                SummonerStreakText = prof.CurrentStreak switch
                {
                    >= 2 => $"{prof.CurrentStreak} 连胜",
                    <= -2 => $"{Math.Abs(prof.CurrentStreak)} 连败",
                    _ => "胜负交替"
                };

                ReplaceCollection(SummonerRanks, ranks);
                ReplaceCollection(SummonerTopChampions, tops);
                ReplaceCollection(SummonerMatches, matches);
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
        catch (OperationCanceledException)
        {
            // Superseded by newer lookup
        }
        catch (Exception ex)
        {
            await RunOnUiAsync(() => SummonerBanner = $"查询召唤师失败：{ex.Message}");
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
            var detail = match.Model.Participants.Count > 0
                ? match.Model
                : await _shell.ApiClient.GetMetaMatchDetailAsync(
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
        catch (OperationCanceledException)
        {
            // Superseded by newer match expansion
        }
        catch (Exception ex)
        {
            await RunOnUiAsync(() => SummonerBanner = $"加载对局明细失败：{ex.Message}");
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
        catch (OperationCanceledException)
        {
            // Superseded by newer filter selection
        }
        catch (Exception ex)
        {
            await RunOnUiAsync(() => StatusBanner = $"加载梯度榜失败：{ex.Message}");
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

            var enc = detail.Encyclopedia ?? new();
            var positions = (detail.Positions ?? []).ToList();
            var starters = (detail.StarterItems ?? []).Select(b => new MetaBuildOptionVm(b)).ToList();
            var boots = (detail.Boots ?? []).Select(b => new MetaBuildOptionVm(b)).ToList();
            var cores = (detail.CoreItems ?? []).Select(b => new MetaBuildOptionVm(b)).ToList();
            var prisms = (detail.PrismItems ?? []).Select(b => new MetaBuildOptionVm(b)).ToList();
            var lasts = (detail.LastItems ?? []).Select(i => new MetaEntityIconVm(i)).ToList();
            var spells = (detail.SummonerSpells ?? []).Select(s => new MetaBuildOptionVm(s)).ToList();
            var runes = (detail.Runes ?? []).Select(r => new MetaRunePageVm(r)).ToList();
            var skills = (detail.Skills ?? []).Select(s => new MetaSkillBuildVm(s)).ToList();
            var easy = (detail.CountersEasy ?? []).Select(m => new MetaMatchupVm(m)).ToList();
            var hard = (detail.CountersHard ?? []).Select(m => new MetaMatchupVm(m)).ToList();
            var syns = (detail.Synergies ?? []).Select(s => new MetaSynergyVm(s)).ToList();
            var lb = (detail.Leaderboard ?? []).Select(l => new MetaLeaderboardVm(l)).ToList();
            var heroSpells = new List<MetaSpellVm> { new(enc.Passive ?? new()) };
            heroSpells.AddRange((enc.Spells ?? []).Select(sp => new MetaSpellVm(sp)));

            var glChart = MetaChartBuilder.BuildGameLengthChart(detail.GameLengths);
            var trChart = MetaChartBuilder.BuildPatchTrendChart(detail.Trends);

            // Gather mode comparison across Ranked / ARAM / Arena / URF from local cache/server cleanly
            var modeRows = await BuildCrossModeComparisonAsync(enc.ChampionId, reg, tier, token);

            await RunOnUiAsync(() =>
            {
                ActiveChampion = detail;
                ActiveHeroIcon = null;
                ActiveHeroSplash = null;
                HeroTagsLine = $"{string.Join(" / ", enc.TagsZh ?? [])} · {enc.NameEn} · {detail.Patch}";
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
                ReplaceCollection(AugmentRecommendations, detail.Augments ?? []);
                ReplaceCollection(CountersEasy, easy);
                ReplaceCollection(CountersHard, hard);
                ReplaceCollection(HeroSynergies, syns);
                ReplaceCollection(RegionComparisons, detail.RegionComparisons ?? []);
                ReplaceCollection(ModeComparisons, modeRows);
                ReplaceCollection(HeroLeaderboard, lb);
                ReplaceCollection(HeroSkins, detail.Skins ?? []);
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
        catch (OperationCanceledException)
        {
            // Superseded by newer champion click
        }
        catch (Exception ex)
        {
            await RunOnUiAsync(() => StatusBanner = $"加载英雄百科失败：{ex.Message}");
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
            ("aram_mayhem", "海克斯大乱斗 (Mayhem)"),
            ("arena", "斗魂竞技场 (Arena)"),
            ("urf", "无限火力 (URF)"),
        };
        var outList = new MetaRegionCompareEntry?[modes.Length];
        try
        {
            await Task.WhenAll(modes.Select(async (m, idx) =>
            {
                var tl = await _shell.ApiClient.GetMetaTierListAsync(reg, m.Key, tier, "all", false, ct);
                var hit = tl?.Items?.FirstOrDefault(i => i.ChampionId == champId);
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
        }
        catch (OperationCanceledException)
        {
            return new();
        }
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

    private async Task LoadProAccountsAsync(string? query, CancellationToken ct = default)
    {
        try
        {
            var resp = await _shell.ApiClient.GetMetaProAccountsAsync(query, ct);
            if (resp is null) return;
            await RunOnUiAsync(() =>
            {
                _suppressProAutoSearch = true;
                try
                {
                    ReplaceCollection(ProAccountOptions, resp.Items);
                    if (SelectedProAccount is null && !string.IsNullOrWhiteSpace(SummonerSearchInput))
                    {
                        var initialMatch = ProAccountOptions.FirstOrDefault(p =>
                            p.RiotId.Equals(SummonerSearchInput.Trim(), StringComparison.OrdinalIgnoreCase));
                        if (initialMatch is not null)
                            SelectedProAccount = initialMatch;
                    }
                }
                finally
                {
                    _suppressProAutoSearch = false;
                }
            });
        }
        catch (OperationCanceledException) { }
    }

    private async Task LoadMayhemAugmentsAsync(bool forceRefresh, CancellationToken ct = default)
    {
        IsMayhemLoading = true;
        try
        {
            var cat = await _shell.ApiClient.GetMetaAugmentsAsync(forceRefresh, ct);
            if (cat is null || ct.IsCancellationRequested) return;
            var vms = cat.Items.Select(i => new MetaMayhemAugmentVm(i)).ToList();
            _allMayhemAugments = vms;
            await RunOnUiAsync(() =>
            {
                MayhemBanner = $"Patch {cat.Patch} · 共收录 {cat.Total} 个海克斯大乱斗强化符文与全英雄适配数据 ({cat.DataSource})";
                ApplyMayhemFilter();
                if (SelectedMayhemAugment is null && FilteredMayhemAugments.Count > 0)
                    SelectedMayhemAugment = FilteredMayhemAugments[0];
            });
            await Task.WhenAll(vms.Take(24).Select(v => v.LoadIconAsync(_imgCache)));
            if (SelectedMayhemAugment is not null)
                await SelectedMayhemAugment.LoadChampionIconsAsync(_imgCache);
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (!ct.IsCancellationRequested)
                await RunOnUiAsync(() => IsMayhemLoading = false);
        }
    }

    private void ApplyMayhemFilter()
    {
        var rarity = SelectedMayhemRarity;
        var q = (MayhemSearchText ?? "").Trim();
        IEnumerable<MetaMayhemAugmentVm> seq = _allMayhemAugments;
        if (!string.IsNullOrWhiteSpace(rarity) && rarity != "全部")
            seq = seq.Where(a => string.Equals(a.RarityLabel, rarity, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(q))
            seq = seq.Where(a => a.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                                 a.Description.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                                 a.Champions.Any(c => c.NameZh.Contains(q, StringComparison.OrdinalIgnoreCase) || c.Key.Contains(q, StringComparison.OrdinalIgnoreCase)));
        var list = seq.ToList();
        ReplaceCollection(FilteredMayhemAugments, list);
        if ((SelectedMayhemAugment is null || !list.Contains(SelectedMayhemAugment)) && list.Count > 0)
            SelectedMayhemAugment = list[0];
        _ = Task.WhenAll(list.Take(24).Select(v => v.LoadIconAsync(_imgCache)));
    }

    private async Task LoadTftDataAsync(bool forceRefresh, CancellationToken ct = default)
    {
        if (_tftLoaded && !forceRefresh) return;
        IsTftLoading = true;
        try
        {
            var resp = await _shell.ApiClient.GetMetaTftBootstrapAsync(forceRefresh, ct);
            if (resp is null || ct.IsCancellationRequested) return;
            _tftLoaded = true;

            _allTftDecks = resp.Decks.Select(d => new MetaTftDeckVm(d)).ToList();
            _allTftChamps = resp.Champions.Select(c => new MetaTftChampionVm(c)).ToList();
            _allTftAugs = resp.Augments.Select(a => new MetaTftAugmentVm(a)).ToList();
            _allTftItems = resp.Items.Select(i => new MetaTftItemVm(i)).ToList();

            await RunOnUiAsync(() =>
            {
                TftBanner = $"S{resp.SetNumber} · Patch {resp.Patch} · 已载入 {_allTftDecks.Count} 套主流阵容 · {_allTftChamps.Count} 个弈子 · {_allTftAugs.Count} 个强化 · {_allTftItems.Count} 件装备";
                ApplyTftDeckFilter();
                ApplyTftChampionFilter();
                ApplyTftAugmentFilter();
                ApplyTftItemFilter();
                if (SelectedTftDeck is null && FilteredTftDecks.Count > 0)
                    SelectedTftDeck = FilteredTftDecks[0];
            });

            // Load visible items of active deck & initial viewport synchronously (~55 unique URLs -> <0.4s)
            var visibleTasks = new List<Task>();
            if (SelectedTftDeck is not null)
                visibleTasks.Add(SelectedTftDeck.LoadAssetsAsync(_imgCache));
            visibleTasks.AddRange(FilteredTftChampions.Take(40).Select(c => c.LoadAssetsAsync(_imgCache)));
            visibleTasks.AddRange(FilteredTftAugments.Take(24).Select(a => a.LoadIconAsync(_imgCache)));
            visibleTasks.AddRange(FilteredTftItems.Take(24).Select(i => i.LoadIconAsync(_imgCache)));
            await Task.WhenAll(visibleTasks);
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (!ct.IsCancellationRequested)
                await RunOnUiAsync(() => IsTftLoading = false);
        }
    }

    private void HydrateVisibleTftTabIcons()
    {
        if (TftSubTab == 0 && SelectedTftDeck is not null)
            _ = SelectedTftDeck.LoadAssetsAsync(_imgCache);
        else if (TftSubTab == 1)
            _ = Task.WhenAll(FilteredTftChampions.Take(36).Select(c => c.LoadAssetsAsync(_imgCache)));
        else if (TftSubTab == 2)
            _ = Task.WhenAll(
                FilteredTftAugments.Take(28).Select(a => a.LoadIconAsync(_imgCache))
                    .Concat(FilteredTftItems.Take(28).Select(i => i.LoadIconAsync(_imgCache))));
    }

    private void ApplyTftDeckFilter()
    {
        var tier = SelectedTftTierFilter;
        var q = (TftDeckSearchText ?? "").Trim();
        IEnumerable<MetaTftDeckVm> seq = _allTftDecks;
        if (!string.IsNullOrWhiteSpace(tier) && tier != "全部")
            seq = seq.Where(d => string.Equals(d.Tier, tier, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(q))
            seq = seq.Where(d => d.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                                 d.Traits.Any(t => t.Label.Contains(q, StringComparison.OrdinalIgnoreCase)) ||
                                 d.BoardCells.Any(c => c.HasUnit && c.Name.Contains(q, StringComparison.OrdinalIgnoreCase)));
        var list = seq.ToList();
        ReplaceCollection(FilteredTftDecks, list);
        if ((SelectedTftDeck is null || !list.Contains(SelectedTftDeck)) && list.Count > 0)
            SelectedTftDeck = list[0];
    }

    private void ApplyTftChampionFilter()
    {
        var costFilter = SelectedTftCostFilter;
        var q = (TftChampSearchText ?? "").Trim();
        IEnumerable<MetaTftChampionVm> seq = _allTftChamps;
        if (costFilter.StartsWith('5')) seq = seq.Where(c => c.Cost == 5);
        else if (costFilter.StartsWith('4')) seq = seq.Where(c => c.Cost == 4);
        else if (costFilter.StartsWith('3')) seq = seq.Where(c => c.Cost == 3);
        else if (costFilter.StartsWith('2')) seq = seq.Where(c => c.Cost == 2);
        else if (costFilter.StartsWith('1')) seq = seq.Where(c => c.Cost == 1);
        if (!string.IsNullOrWhiteSpace(q))
            seq = seq.Where(c => c.Name.Contains(q, StringComparison.OrdinalIgnoreCase));
        var list = seq.ToList();
        ReplaceCollection(FilteredTftChampions, list);
        _ = Task.WhenAll(list.Take(28).Select(c => c.LoadAssetsAsync(_imgCache)));
    }

    private void ApplyTftAugmentFilter()
    {
        var tf = SelectedTftAugTierFilter;
        var q = (TftAugSearchText ?? "").Trim();
        IEnumerable<MetaTftAugmentVm> seq = _allTftAugs;
        if (tf == "棱彩海克斯") seq = seq.Where(a => a.Tier == "prismatic");
        else if (tf == "黄金海克斯") seq = seq.Where(a => a.Tier == "gold");
        else if (tf == "白银海克斯") seq = seq.Where(a => a.Tier == "silver");
        if (!string.IsNullOrWhiteSpace(q))
            seq = seq.Where(a => a.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || a.Description.Contains(q, StringComparison.OrdinalIgnoreCase));
        var list = seq.ToList();
        ReplaceCollection(FilteredTftAugments, list);
        _ = Task.WhenAll(list.Take(24).Select(a => a.LoadIconAsync(_imgCache)));
    }

    private void ApplyTftItemFilter()
    {
        var q = (TftItemSearchText ?? "").Trim();
        IEnumerable<MetaTftItemVm> seq = _allTftItems;
        if (!string.IsNullOrWhiteSpace(q))
            seq = seq.Where(i => i.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                                 i.RecipeText.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                                 i.Description.Contains(q, StringComparison.OrdinalIgnoreCase));
        var list = seq.ToList();
        ReplaceCollection(FilteredTftItems, list);
        _ = Task.WhenAll(list.Take(24).Select(i => i.LoadIconAsync(_imgCache)));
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
