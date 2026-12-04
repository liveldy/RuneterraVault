using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using NAudio.Wave;
using RuneterraVault.Core.LoL;
using RuneterraVault.Core.Modular;
using RuneterraVault.Core.Services;
using RuneterraVault.Modules.Lol.Controls;

namespace RuneterraVault.Modules.Lol.ViewModels;

public enum SceneTarget
{
    Champion,
    LittleLegend,
    WadExplorer
}

public sealed record SkinScenePayload(
    SceneTarget Target,
    DecodedModel? Model,
    DecodedTexture? DefaultTexture,
    IReadOnlyDictionary<string, DecodedTexture>? SubmeshTextures,
    IReadOnlyDictionary<string, string>? SubmeshTexturePaths,
    IReadOnlySet<string>? InitialHiddenSubmeshes,
    RigSkeleton? Rig,
    IReadOnlyList<TextureChoice>? AvailableTextures,
    Func<string, DecodedTexture?>? TextureLoader,
    IReadOnlyList<AnimationChoice>? AnimationChoices,
    Func<string, IAnimationEvaluator?>? AnimationLoader,
    IReadOnlySet<string>? VfxHiddenSubmeshes = null);

public sealed partial class LolWorkbenchViewModel : ObservableObject, IDisposable
{
    private static readonly JsonSerializerOptions PrettyJsonOpts = new() { WriteIndented = true };

    private readonly VaultShellContext _shell;
    private readonly HashTableService _hashService;
    private readonly FasterWhisperService _whisper;
    private NameTable _names = NameTable.Empty;
    private LeagueClientDataService? _clientData;
    private Dictionary<string, ClientChampionLocalization> _clientLoc = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<int, CompanionJsonMeta> _companionMeta = new();
    private readonly Dictionary<int, RichChampionProfile> _richProfileCache = new();
    private IReadOnlyList<BgmTrackRecord>? _bgmTracksCache;
    private readonly ConcurrentDictionary<string, ImageSource> _thumbCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _thumbGate = new(6, 6);
    private readonly List<WadEntryItem> _currentWadAllEntries = new();
    private readonly List<VoiceLineRowVm> _allVoiceLines = new();
    private readonly List<EncyclopediaRowVm> _allEncyclopediaRows = new();

    private IWavePlayer? _waveOut;
    private AudioFileReader? _audioReader;
    private CancellationTokenSource? _opCts;
    private CancellationTokenSource? _champDetailCts;
    private CancellationTokenSource? _thumbCts;
    private readonly Action _authChangedHandler;

    public LolWorkbenchViewModel(VaultShellContext shell)
    {
        _shell = shell;
        _hashService = new HashTableService(shell.Settings, shell.ApiClient);
        _whisper = new FasterWhisperService(shell.Settings);

        var envGame = Environment.GetEnvironmentVariable("RUNETERRAVAULT_GAME_DATA");
        _gameDataPath = !string.IsNullOrWhiteSpace(envGame)
            ? envGame
            : shell.Settings.Current.DefaultGameDataPath;
        _exportOutputDir = string.IsNullOrWhiteSpace(shell.Settings.Current.LastExportDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "RuneterraVault_Export")
            : shell.Settings.Current.LastExportDirectory;
        _selectedWhisperModel = shell.Settings.Current.WhisperModel;
        _selectedWhisperDevice = shell.Settings.Current.WhisperDevice;

        foreach (var cat in LeagueClientDataService.EncyclopediaCategories)
            EncyclopediaCategories.Add(new EncyclopediaCategoryTab(cat.Key, cat.Label));
        _selectedEncyclopediaCategory = EncyclopediaCategories.FirstOrDefault();

        _authChangedHandler = () => Application.Current.Dispatcher.BeginInvoke(() => _ = OnAuthAccountChangedAsync());
        _shell.AuthService.AuthStateChanged += _authChangedHandler;
    }

    public event Action<SkinScenePayload>? SkinSceneUpdated;

    // 0: 英雄与 3D 预览, 1: 小小英雄与 3D 预览, 2: 语音与转文字, 3: 多源资源, 4: WAD 档案浏览器, 5: 导出设置与日志
    [ObservableProperty] private int _activeTabIndex;

    // Common Source & Hash State
    [ObservableProperty] private string _gameDataPath;
    [ObservableProperty] private bool _includeClientPlugins = true;
    [ObservableProperty] private string _sourceDetectionStatus = "待扫描数据源";
    [ObservableProperty] private string _hashStatus = "未加载哈希表";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _busyMessage = "";
    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private bool _showChineseNames = true;

    // Champion Catalog
    public ObservableCollection<CatalogEntityRowVm> Champions { get; } = new();
    public ObservableCollection<CatalogEntityRowVm> FilteredChampions { get; } = new();
    public ObservableCollection<SkinNodeRowVm> SelectedChampionSkins { get; } = new();
    [ObservableProperty] private string _championSearch = "";
    [ObservableProperty] private CatalogEntityRowVm? _selectedChampion;
    [ObservableProperty] private SkinNodeRowVm? _selectedSkin;
    [ObservableProperty] private ImageSource? _catalogSkinTexture;
    [ObservableProperty] private string _catalogSkinSummary = "";
    [ObservableProperty] private string _catalogChampionBio = "";
    [ObservableProperty] private string _catalogBinText = "";

    // Little Legends (Companions) Catalog & 3D Preview
    public ObservableCollection<CatalogEntityRowVm> LittleLegends { get; } = new();
    public ObservableCollection<CatalogEntityRowVm> FilteredLittleLegends { get; } = new();
    public ObservableCollection<SkinNodeRowVm> SelectedCompanionVariants { get; } = new();
    [ObservableProperty] private string _companionSearch = "";
    [ObservableProperty] private CatalogEntityRowVm? _selectedCompanion;
    [ObservableProperty] private SkinNodeRowVm? _selectedCompanionVariant;
    [ObservableProperty] private ImageSource? _companionSkinTexture;
    [ObservableProperty] private string _companionSkinSummary = "";
    [ObservableProperty] private string _companionBio = "";
    [ObservableProperty] private string _companionBinText = "";

    // Voice & Speech-to-Text + Account Notes
    public ObservableCollection<string> VoiceLocales { get; } = new() { "zh_CN", "en_US" };
    public ObservableCollection<string> SemanticGroups { get; } = new()
        { "全部", "Ability", "Attack", "Move", "Interaction", "Joke", "Taunt", "Recall", "Death", "Kill", "Other", "Unmapped" };
    public ObservableCollection<string> WhisperModels { get; } = new() { "tiny", "base", "small", "medium", "large-v3" };
    public ObservableCollection<string> WhisperDevices { get; } = new() { "auto", "cuda", "cpu" };
    public ObservableCollection<VoiceLineRowVm> FilteredVoiceLines { get; } = new();

    [ObservableProperty] private string _selectedVoiceLocale = "zh_CN";
    [ObservableProperty] private string _selectedSemanticGroup = "全部";
    [ObservableProperty] private string _voiceSearchText = "";
    [ObservableProperty] private bool _includeSfxInVoice;
    [ObservableProperty] private VoiceLineRowVm? _selectedVoiceLine;
    [ObservableProperty] private string _voiceMappingSummary = "选择英雄与皮肤以解析语音事件映射";
    [ObservableProperty] private string _selectedWhisperModel;
    [ObservableProperty] private string _selectedWhisperDevice;
    [ObservableProperty] private string _nowPlayingLabel = "未在播放";
    [ObservableProperty] private AudioOutputFormat _voiceExportFormat = AudioOutputFormat.Mp3;

    // LeagueClient\Plugins & Multi-Source Resources
    public ObservableCollection<EncyclopediaCategoryTab> EncyclopediaCategories { get; } = new();
    public ObservableCollection<EncyclopediaRowVm> FilteredEncyclopediaItems { get; } = new();
    [ObservableProperty] private EncyclopediaCategoryTab? _selectedEncyclopediaCategory;
    [ObservableProperty] private string _encyclopediaSearch = "";
    [ObservableProperty] private EncyclopediaRowVm? _selectedEncyclopediaItem;
    [ObservableProperty] private string _encyclopediaSummary = "扫描后可浏览全量英雄、装备、符文、召唤师技能、小小英雄、守卫皮肤、头像、云顶、地图与背景音乐";
    [ObservableProperty] private ImageSource? _encyclopediaPreviewIcon;
    [ObservableProperty] private string _encyclopediaDetailTitle = "";
    [ObservableProperty] private string _encyclopediaDetailSubTitle = "";
    [ObservableProperty] private string _encyclopediaDetailDesc = "";
    [ObservableProperty] private string _encyclopediaDetailJson = "";
    [ObservableProperty] private bool _isChampionDetailMode;
    [ObservableProperty] private bool _isBgmDetailMode;
    [ObservableProperty] private bool _isStandardDetailMode = true;
    [ObservableProperty] private ChampionDetailVm? _selectedChampionRichDetail;
    [ObservableProperty] private BgmTrackRecord? _selectedBgmTrack;
    [ObservableProperty] private string _bgmPlaybackStatus = "未在播放";

    // WAD Explorer
    private readonly List<WadNodeRow> _allWads = new();
    public ObservableCollection<WadNodeRow> Wads { get; } = new();
    public ObservableCollection<WadEntryRow> FilteredWadEntries { get; } = new();
    [ObservableProperty] private string _wadSearchText = "";
    [ObservableProperty] private WadNodeRow? _selectedWad;
    [ObservableProperty] private string _entrySearchText = "";
    [ObservableProperty] private string _entryExtensionFilter = "全部";
    [ObservableProperty] private WadEntryRow? _selectedWadEntry;
    [ObservableProperty] private ImageSource? _wadPreviewImage;
    [ObservableProperty] private string _wadPreviewText = "";
    [ObservableProperty] private string _wadPreviewMeta = "";
    [ObservableProperty] private bool _showWadImagePreview;
    [ObservableProperty] private bool _showWadModelPreview;
    [ObservableProperty] private bool _showWadTextPreview = true;
    public ObservableCollection<string> ExtensionFilters { get; } = new()
        { "全部", "tex", "dds", "skn", "skl", "anm", "bin", "bnk", "wpk", "json", "png", "jpg", "txt" };

    // Batch Export & Presets
    [ObservableProperty] private string _exportOutputDir;
    [ObservableProperty] private bool _exportConvertTextures = true;
    [ObservableProperty] private bool _exportConvertBin = true;
    [ObservableProperty] private bool _exportModelsGlb = true;
    [ObservableProperty] private bool _exportOverwrite = true;
    [ObservableProperty] private string _presetName = "英雄全量提取";
    public ObservableCollection<string> ExportLogs { get; } = new();
    public ObservableCollection<RemotePresetRecord> CloudPresets { get; } = new();

    private bool _initialized;
    public bool IsInitialized => _initialized;

    public async Task InitializeAsync()
    {
        if (_initialized) return;
        _initialized = true;

        await Task.Run(() =>
        {
            _names = _hashService.LoadBestAvailable(AppendLog);
        });
        HashStatus = _names.WadPathCount > 0
            ? $"哈希表已就绪 ({_names.WadPathCount:N0} 路径)"
            : "未找到本地哈希表，可点击同步";

        if (Directory.Exists(GameDataPath))
            await ScanGameDataAsync();
    }

    private CatalogEntityRowVm? FindChampionRow(string clean) =>
        Champions.FirstOrDefault(c =>
            c.Champion?.Alias.Equals(clean, StringComparison.OrdinalIgnoreCase) == true ||
            string.Equals(c.Champion?.ChineseName, clean, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(c.Champion?.ChineseTitle, clean, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(c.DisplayName, clean, StringComparison.OrdinalIgnoreCase));

    public void SelectChampionByAlias(string alias)
    {
        if (string.IsNullOrWhiteSpace(alias)) return;
        ActiveTabIndex = 0;
        var clean = alias.Trim();
        var match = FindChampionRow(clean);
        if (match is not null)
        {
            SelectedChampion = match;
        }
        else if (!IsInitialized && !_isInitializingFromNav)
        {
            _ = SelectChampionAfterInitAsync(clean);
        }
        else
        {
            ChampionSearch = clean;
        }
    }

    private bool _isInitializingFromNav;

    private async Task SelectChampionAfterInitAsync(string clean)
    {
        _isInitializingFromNav = true;
        try
        {
            await InitializeAsync();
            var match = FindChampionRow(clean);
            if (match is not null) SelectedChampion = match;
        }
        finally
        {
            _isInitializingFromNav = false;
        }
    }

    partial void OnShowChineseNamesChanged(bool value)
    {
        foreach (var row in Champions) row.RefreshName(value);
        foreach (var row in LittleLegends) row.RefreshName(value);
        foreach (var sk in SelectedChampionSkins) sk.RefreshName(value);
        foreach (var v in SelectedCompanionVariants) v.RefreshName(value);

        if (SelectedChampion?.Champion is { } champ && SelectedSkin is { } skin)
            CatalogSkinSummary = FormatModelSummary(champ.GetDisplayName(value), skin.Node.GetDisplayLabel(value), null, null, null, skin.Node);
        if (SelectedCompanion?.LittleLegend is { } comp && SelectedCompanionVariant is { } variant)
            CompanionSkinSummary = FormatModelSummary(comp.GetDisplayName(value), variant.Node.GetDisplayLabel(value), null, null, null, variant.Node);
    }

    partial void OnChampionSearchChanged(string value) => ApplyChampionFilter();
    partial void OnCompanionSearchChanged(string value) => ApplyCompanionFilter();
    partial void OnVoiceSearchTextChanged(string value) => ApplyVoiceFilter();
    partial void OnSelectedSemanticGroupChanged(string value) => ApplyVoiceFilter();
    partial void OnWadSearchTextChanged(string value) => RefreshWadFilterView();
    partial void OnEntrySearchTextChanged(string value) => ApplyWadEntryFilter();
    partial void OnEntryExtensionFilterChanged(string value) => ApplyWadEntryFilter();
    partial void OnEncyclopediaSearchChanged(string value) => ApplyEncyclopediaFilter();

    partial void OnSelectedChampionChanged(CatalogEntityRowVm? value)
    {
        if (value is null) return;
        _ = LoadChampionDetailsAsync(value);
    }

    partial void OnSelectedSkinChanged(SkinNodeRowVm? value)
    {
        if (value is null || SelectedChampion?.Champion is null) return;
        _ = LoadSkinPreviewAsync(SelectedChampion.Champion, value.Node);
    }

    partial void OnSelectedCompanionChanged(CatalogEntityRowVm? value)
    {
        if (value is null) return;
        _ = LoadCompanionDetailsAsync(value);
    }

    partial void OnSelectedCompanionVariantChanged(SkinNodeRowVm? value)
    {
        if (value is null || SelectedCompanion?.LittleLegend is null) return;
        _ = LoadCompanionVariantPreviewAsync(SelectedCompanion.LittleLegend, value.Node);
    }

    partial void OnSelectedVoiceLocaleChanged(string value)
    {
        if (SelectedChampion?.Champion is { } c && SelectedSkin is { } s)
            _ = LoadVoiceMappingAsync(c, s.Node, value);
    }

    partial void OnIncludeSfxInVoiceChanged(bool value)
    {
        if (SelectedChampion?.Champion is { } c && SelectedSkin is { } s)
            _ = LoadVoiceMappingAsync(c, s.Node, SelectedVoiceLocale);
    }

    partial void OnSelectedWadChanged(WadNodeRow? value)
    {
        if (value is null) return;
        _ = LoadWadEntriesAsync(value);
    }

    partial void OnSelectedWadEntryChanged(WadEntryRow? value)
    {
        if (value is null || SelectedWad is null) return;
        _ = PreviewWadEntryAsync(SelectedWad.Summary, value.Entry);
    }

    partial void OnSelectedEncyclopediaCategoryChanged(EncyclopediaCategoryTab? value)
    {
        if (value is null) return;
        _ = LoadEncyclopediaCategoryAsync(value);
    }

    partial void OnSelectedEncyclopediaItemChanged(EncyclopediaRowVm? value)
    {
        if (value is null) return;
        _ = ShowEncyclopediaDetailAsync(value);
    }

    [RelayCommand]
    private void BrowseGameData()
    {
        var dlg = new OpenFolderDialog
        {
            Title = "选择英雄联盟根目录、Game\\DATA 或 LeagueClient\\Plugins",
            InitialDirectory = Directory.Exists(GameDataPath) ? GameDataPath : ""
        };
        if (dlg.ShowDialog() == true)
        {
            GameDataPath = dlg.FolderName;
            _shell.Settings.Current.DefaultGameDataPath = GameDataPath;
            _shell.Settings.Save();
        }
    }

    [RelayCommand]
    private void BrowseExportDir()
    {
        var dlg = new OpenFolderDialog
        {
            Title = "选择导出输出目录",
            InitialDirectory = Directory.Exists(ExportOutputDir) ? ExportOutputDir : ""
        };
        if (dlg.ShowDialog() == true)
        {
            ExportOutputDir = dlg.FolderName;
            _shell.Settings.Current.LastExportDirectory = ExportOutputDir;
            _shell.Settings.Save();
        }
    }

    [RelayCommand]
    private async Task ScanGameDataAsync()
    {
        if (!Directory.Exists(GameDataPath))
        {
            _shell.ShowToast("目录不存在", GameDataPath);
            return;
        }
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("RUNETERRAVAULT_GAME_DATA")))
        {
            _shell.Settings.Current.DefaultGameDataPath = GameDataPath;
            _shell.Settings.Save();
        }

        await RunBusyAsync("正在扫描 Game\\DATA 与 LeagueClient\\Plugins...", async () =>
        {
            var (gameDir, pluginsDir) = WadScanner.ResolveInstallDirectories(GameDataPath);

            var newClientData = (!string.IsNullOrEmpty(pluginsDir) && IncludeClientPlugins)
                ? await Task.Run(() => new LeagueClientDataService(pluginsDir))
                : null;
            var locMap = newClientData is { HasData: true }
                ? await Task.Run(() => newClientData.LoadChampionLocalizations())
                : new Dictionary<string, ClientChampionLocalization>(StringComparer.OrdinalIgnoreCase);
            var companionMap = newClientData is { HasData: true }
                ? await Task.Run(() => newClientData.LoadCompanionsByItemId())
                : new Dictionary<int, CompanionJsonMeta>();

            var champs = await Task.Run(() => ChampionCatalogService.DiscoverChampions(GameDataPath, locMap));
            var companions = await Task.Run(() => LittleLegendsCatalogService.DiscoverLittleLegends(GameDataPath, companionMap, _names));
            var wads = await Task.Run(() => WadScanner.ScanWads(GameDataPath, IncludeClientPlugins));

            Application.Current.Dispatcher.Invoke(() =>
            {
                _clientData?.Dispose();
                _clientData = newClientData;
                _clientLoc = locMap;
                _companionMeta = companionMap;
                _richProfileCache.Clear();
                _bgmTracksCache = null;
                _thumbCache.Clear();

                bool hasGame = !string.IsNullOrEmpty(gameDir) && Directory.Exists(gameDir);
                bool hasPlugins = _clientData is { HasData: true };
                SourceDetectionStatus = (hasGame, hasPlugins) switch
                {
                    (true, true) => "双源就绪: Game\\DATA + Plugins",
                    (true, false) => "仅 Game\\DATA",
                    (false, true) => "仅 LeagueClient\\Plugins",
                    _ => "未发现可用资源包"
                };

                Champions.Clear();
                foreach (var c in champs)
                {
                    var row = new CatalogEntityRowVm(c);
                    row.RefreshName(ShowChineseNames);
                    Champions.Add(row);
                }
                ApplyChampionFilter();

                LittleLegends.Clear();
                foreach (var ll in companions)
                {
                    var row = new CatalogEntityRowVm(ll);
                    row.RefreshName(ShowChineseNames);
                    LittleLegends.Add(row);
                }
                ApplyCompanionFilter();

                _allWads.Clear();
                foreach (var w in wads)
                {
                    var prefix = w.IsClientPlugin ? "[Plugins] " : "";
                    _allWads.Add(new WadNodeRow(w, prefix + w.RelativePath, $"{w.SizeLabel} · {w.EntryCount:N0} 项"));
                }
                RefreshWadFilterView();
                if (SelectedWad is null && Wads.Count > 0)
                    SelectedWad = Wads[0];
                if (Champions.Count > 0)
                    SelectedChampion = Champions[0];
                if (LittleLegends.Count > 0)
                    SelectedCompanion = LittleLegends[0];
            });

            _ = QueueEntityAvatarsAsync(Champions.ToList());
            _ = QueueEntityAvatarsAsync(LittleLegends.ToList());

            if (SelectedEncyclopediaCategory is not null && (newClientData is { HasData: true } || SelectedEncyclopediaCategory.Key == "bgm"))
                await LoadEncyclopediaCategoryAsync(SelectedEncyclopediaCategory);

            AppendLog($"扫描完成：{champs.Count} 位英雄，{companions.Count} 位小小英雄，{wads.Count} 个 WAD 归档（{_clientLoc.Count} 个客户端中文词条）");
        });
    }

    [RelayCommand]
    private async Task SyncHashTablesAsync()
    {
        await RunBusyAsync("正在同步 CommunityDragon 哈希表...", async () =>
        {
            var progress = new Progress<string>(msg =>
            {
                BusyMessage = msg;
                AppendLog(msg);
            });
            _names = await _hashService.SyncFromServerOrGitHubAsync(progress, _opCts!.Token);
            HashStatus = $"哈希表已就绪 ({_names.WadPathCount:N0} 路径)";
            _shell.ShowToast("哈希表同步完成", $"共 {_names.WadPathCount:N0} 条路径");
            if (SelectedChampion is not null)
                await LoadChampionDetailsAsync(SelectedChampion);
        });
    }

    private async Task LoadChampionDetailsAsync(CatalogEntityRowVm champRow)
    {
        var champ = champRow.Champion;
        if (champ is null) return;
        try
        {
            RichChampionProfile? rich = null;
            ClientChampionLocalization? detail = null;
            if (_clientData is { HasData: true } && _clientLoc.TryGetValue(champ.Alias, out var summaryLoc))
            {
                if (!_richProfileCache.TryGetValue(summaryLoc.ChampionId, out rich))
                {
                    rich = await Task.Run(() => _clientData.LoadRichChampionProfile(summaryLoc.ChampionId));
                    if (rich is not null) _richProfileCache[summaryLoc.ChampionId] = rich;
                }
                if (rich is null)
                    detail = await Task.Run(() => _clientData.LoadChampionDetail(summaryLoc.ChampionId));
            }

            IReadOnlyDictionary<int, string>? skinNames = rich is not null
                ? rich.Skins.ToDictionary(s => s.SkinIndex, s => s.Name)
                : detail?.SkinNames;

            var skins = await Task.Run(() =>
                ChampionCatalogService.LoadChampionSkins(champ, _names, skinNames, rich?.Skins));

            var rows = skins.Select(s =>
            {
                var stats = $"模型:{(string.IsNullOrEmpty(s.SimpleSkinPath) ? "无" : "有")} 贴:{s.TexturePaths.Count} 音:{s.EventCount}";
                var vm = new SkinNodeRowVm(s, stats);
                vm.RefreshName(ShowChineseNames);
                return vm;
            }).ToList();

            Application.Current.Dispatcher.Invoke(() =>
            {
                CatalogChampionBio = rich is not null
                    ? $"{rich.Name} · {rich.Title}：{rich.ShortBio}"
                    : (detail is not null ? $"{detail.Name} · {detail.Title}：{detail.ShortBio}" : "");
                SelectedChampionSkins.Clear();
                foreach (var r in rows) SelectedChampionSkins.Add(r);
                SelectedSkin = rows.FirstOrDefault();
            });

            _ = QueueSkinAvatarsAsync(rows, champ.BaseWadPath);
        }
        catch (Exception ex)
        {
            AppendLog($"加载英雄 {champ.Alias} 失败: {ex.Message}");
        }
    }

    private async Task LoadCompanionDetailsAsync(CatalogEntityRowVm compRow)
    {
        var comp = compRow.LittleLegend;
        if (comp is null) return;
        try
        {
            var variants = await Task.Run(() => LittleLegendsCatalogService.LoadVariants(comp, _companionMeta, _names));
            var rows = variants.Select(v =>
            {
                var stats = $"模型:{(string.IsNullOrEmpty(v.SimpleSkinPath) ? "无" : "有")} 贴:{v.TexturePaths.Count} 动:{v.AnimationPaths?.Count ?? 0}";
                var vm = new SkinNodeRowVm(v, stats);
                vm.RefreshName(ShowChineseNames);
                return vm;
            }).ToList();

            Application.Current.Dispatcher.Invoke(() =>
            {
                CompanionBio = $"{comp.DisplayTitle} · 共 {variants.Count} 个星级 / 形态";
                SelectedCompanionVariants.Clear();
                foreach (var r in rows) SelectedCompanionVariants.Add(r);
                SelectedCompanionVariant = rows.FirstOrDefault();
            });

            _ = QueueSkinAvatarsAsync(rows, comp.CompanionsWadPath);
        }
        catch (Exception ex)
        {
            AppendLog($"加载小小英雄 {comp.SpeciesKey} 失败: {ex.Message}");
        }
    }

    private async Task LoadSkinPreviewAsync(ChampionCatalogItem champ, ChampionSkinNode skin)
    {
        await LoadModelSceneCoreAsync(
            SceneTarget.Champion,
            champ.GetDisplayName(ShowChineseNames),
            champ.Alias,
            skin,
            champ.BaseWadPath,
            (summary, bin, texBmp) =>
            {
                CatalogSkinSummary = summary;
                CatalogBinText = bin;
                CatalogSkinTexture = texBmp;
            });

        await LoadVoiceMappingAsync(champ, skin, SelectedVoiceLocale);
    }

    private async Task LoadCompanionVariantPreviewAsync(LittleLegendCatalogItem comp, ChampionSkinNode variant)
    {
        await LoadModelSceneCoreAsync(
            SceneTarget.LittleLegend,
            comp.GetDisplayName(ShowChineseNames),
            comp.SpeciesKey,
            variant,
            comp.CompanionsWadPath,
            (summary, bin, texBmp) =>
            {
                CompanionSkinSummary = summary;
                CompanionBinText = bin;
                CompanionSkinTexture = texBmp;
            });
    }

    private Task LoadModelSceneCoreAsync(
        SceneTarget target,
        string entityDisplayTitle,
        string entityAlias,
        ChampionSkinNode skin,
        string baseWadPath,
        Action<string, string, ImageSource?> applyToUi)
    {
        return Task.Run(() =>
        {
            try
            {
                using var wad = ReadOnlyWadArchive.Open(baseWadPath);
                DecodedModel? model = null;
                if (!string.IsNullOrEmpty(skin.SimpleSkinPath) && wad.TryGetBytesByPath(skin.SimpleSkinPath, out var sknBytes))
                    model = ModelService.Decode(sknBytes, "skn");

                RigSkeleton? rig = null;
                if (!string.IsNullOrEmpty(skin.SkeletonPath) && wad.TryGetBytesByPath(skin.SkeletonPath, out var sklBytes))
                {
                    try { rig = RigSkeleton.Parse(sklBytes, $"{entityAlias}_skin{skin.SkinIndex}"); }
                    catch { }
                }

                var decodedCache = new Dictionary<string, DecodedTexture>(StringComparer.OrdinalIgnoreCase);
                DecodedTexture? DecodeWadTex(string? path)
                {
                    if (string.IsNullOrWhiteSpace(path)) return null;
                    if (decodedCache.TryGetValue(path, out var hit)) return hit;
                    if (!wad.TryGetBytesByPathOrHash(path, out var texBytes)) return null;
                    try
                    {
                        var dec = TextureService.Decode(texBytes, GuessTexExt(path, texBytes));
                        decodedCache[path] = dec;
                        return dec;
                    }
                    catch { return null; }
                }

                var effectiveSubmeshPaths = skin.SubmeshTextures is not null
                    ? new Dictionary<string, string>(skin.SubmeshTextures, StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                if (model is not null && !string.IsNullOrWhiteSpace(skin.FaceTexturePath))
                {
                    foreach (var part in model.Parts)
                    {
                        if (effectiveSubmeshPaths.ContainsKey(part.Name)) continue;
                        if (StaticMaterialInfo.IsFacialSubmeshName(part.Name))
                        {
                            effectiveSubmeshPaths[part.Name] = skin.FaceTexturePath;
                        }
                    }
                }

                var submeshTexMap = new Dictionary<string, DecodedTexture>(StringComparer.OrdinalIgnoreCase);
                foreach (var (sub, tp) in effectiveSubmeshPaths)
                {
                    var dec = DecodeWadTex(tp);
                    if (dec is not null) submeshTexMap[sub] = dec;
                }

                var candidateDefault =
                    (!StaticMaterialInfo.IsWeakDefaultTexture(skin.DefaultTexturePath) ? skin.DefaultTexturePath : null)
                    ?? skin.TexturePaths.FirstOrDefault(t => !StaticMaterialInfo.IsWeakDefaultTexture(t))
                    ?? skin.DefaultTexturePath
                    ?? skin.TexturePaths.FirstOrDefault(t => !PropertyBinDocument.IsUiPortraitTexture(t))
                    ?? skin.TexturePaths.FirstOrDefault();
                var defaultTex = DecodeWadTex(candidateDefault) ?? submeshTexMap.Values.FirstOrDefault();

                // Preserve /particles/ textures too (crystal tails, ribbons, weapons often live there)
                var allTexCandidates = new List<string>(skin.TexturePaths);
                allTexCandidates.AddRange(effectiveSubmeshPaths.Values);

                var texChoices = allTexCandidates
                    .Where(p => !PropertyBinDocument.IsUiPortraitTexture(p))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Select(p => new TextureChoice(
                        p.StartsWith("wadhash://", StringComparison.OrdinalIgnoreCase) ? p : Path.GetFileName(p),
                        p))
                    .ToList();

                var animChoices = (skin.AnimationPaths ?? Array.Empty<string>())
                    .OrderBy(p => AnimationPriorityScore(p, entityAlias))
                    .ThenBy(p => p, StringComparer.OrdinalIgnoreCase)
                    .Take(120)
                    .Select(p => new AnimationChoice(FormatAnimDisplayName(p, entityAlias), p))
                    .ToList();

                string binText = "";
                if (wad.TryGetBytesByPath(skin.BinPath, out var binBytes))
                    binText = PropertyBinDocument.Parse(binBytes).ToRitobinText(_names, 1200);

                DecodedTexture? OnDemandTexLoader(string entryPath)
                {
                    using var w = ReadOnlyWadArchive.Open(baseWadPath);
                    return w.TryGetBytesByPathOrHash(entryPath, out var raw)
                        ? TextureService.Decode(raw, GuessTexExt(entryPath, raw))
                        : null;
                }

                IAnimationEvaluator? OnDemandAnimLoader(string entryPath)
                {
                    using var w = ReadOnlyWadArchive.Open(baseWadPath);
                    return w.TryGetBytesByPath(entryPath, out var raw)
                        ? AnimationLoader.Parse(raw, Path.GetFileNameWithoutExtension(entryPath), entryPath)
                        : null;
                }

                var payload = new SkinScenePayload(
                    Target: target,
                    Model: model,
                    DefaultTexture: defaultTex,
                    SubmeshTextures: submeshTexMap,
                    SubmeshTexturePaths: effectiveSubmeshPaths,
                    InitialHiddenSubmeshes: skin.InitialHiddenSubmeshes,
                    Rig: rig,
                    AvailableTextures: texChoices,
                    TextureLoader: OnDemandTexLoader,
                    AnimationChoices: animChoices,
                    AnimationLoader: OnDemandAnimLoader,
                    VfxHiddenSubmeshes: skin.VfxHiddenSubmeshes);

                Application.Current.Dispatcher.Invoke(() =>
                {
                    var summary = FormatModelSummary(entityDisplayTitle, skin.GetDisplayLabel(ShowChineseNames), model, rig, animChoices.Count, skin);
                    var bmp = defaultTex is not null ? CreateBitmap(defaultTex) : null;
                    applyToUi(summary, binText, bmp);
                    SkinSceneUpdated?.Invoke(payload);
                });
            }
            catch (Exception ex)
            {
                AppendLog($"预览模型失败 ({entityAlias}): {ex.Message}");
            }
        });
    }

    private static string GuessTexExt(string path, byte[] raw)
    {
        if (raw.Length >= 4 && raw[0] == 0x44 && raw[1] == 0x44 && raw[2] == 0x53) return "dds";
        var ext = path.StartsWith("wadhash://", StringComparison.OrdinalIgnoreCase) ? "" : Path.GetExtension(path).TrimStart('.');
        return string.IsNullOrEmpty(ext) ? "tex" : ext;
    }

    private static string FormatModelSummary(
        string entityName,
        string skinLabel,
        DecodedModel? model,
        RigSkeleton? rig,
        int? animCount,
        ChampionSkinNode skin)
    {
        var rigText = rig is not null ? $" | 骨骼: {rig.Joints.Count} | 动作: {animCount ?? skin.AnimationPaths?.Count ?? 0}" : "";
        return $"{entityName} · {skinLabel} | {model?.Summary ?? $"纹理:{skin.TexturePaths.Count}"}{rigText} | 贴图: {skin.TexturePaths.Count}";
    }

    private async Task LoadVoiceMappingAsync(ChampionCatalogItem champ, ChampionSkinNode skin, string locale)
    {
        try
        {
            var report = await Task.Run(() =>
                ChampionCatalogService.MapChampionVoice(champ, skin, locale, _names, IncludeSfxInVoice));
            var notesMap = await Task.Run(() => _shell.NoteStore.LoadAll());

            Application.Current.Dispatcher.Invoke(() =>
            {
                _allVoiceLines.Clear();
                foreach (var line in report.Lines)
                {
                    var vm = new VoiceLineRowVm(line);
                    var id = AudioNoteStore.BuildNoteId(line.Champion, line.Locale, line.WemId);
                    if (notesMap.TryGetValue(id, out var savedNote))
                    {
                        vm.SetNoteSilent(savedNote.Note);
                        if (string.IsNullOrEmpty(vm.Transcript) && savedNote.Source == "whisper")
                        {
                            vm.Transcript = savedNote.Note;
                            vm.TranscriptStatus = "已缓存结果";
                        }
                    }
                    vm.NoteEditedCallback = OnVoiceRowNoteEdited;
                    _allVoiceLines.Add(vm);
                }

                VoiceMappingSummary = $"{champ.DisplayTitle} · {skin.Label} [{locale}] — 共 {report.TotalWems} 条音频，映射 {report.MappedWems} 条 ({report.CoveragePercent:F1}%) · 已载入账号备注 {notesMap.Count} 条";
                ApplyVoiceFilter();
            });
        }
        catch (Exception ex)
        {
            VoiceMappingSummary = $"映射解析失败: {ex.Message}";
            AppendLog($"语音映射失败: {ex.Message}");
        }
    }

    private void OnVoiceRowNoteEdited(VoiceLineRowVm row, string newNote)
    {
        var rec = _shell.NoteStore.UpsertLocal(
            row.Model.Champion,
            row.Model.Skin,
            row.Model.Locale,
            row.PrimaryEventName,
            row.WemId,
            newNote,
            source: "manual");

        if (_shell.AuthService.IsSignedIn)
        {
            _ = Task.Run(async () =>
            {
                if (string.IsNullOrWhiteSpace(rec.Note))
                    await _shell.ApiClient.DeleteVoiceNoteAsync(rec.Id);
                else
                    await _shell.ApiClient.UpsertVoiceNotesAsync(new[] { rec });
            });
        }
    }

    [RelayCommand]
    private async Task DeleteVoiceNoteAsync(VoiceLineRowVm? row)
    {
        var targets = new List<VoiceLineRowVm>();
        if (row is not null)
        {
            targets.Add(row);
        }
        else
        {
            targets.AddRange(FilteredVoiceLines.Where(v => v.IsSelectedForBatch && !string.IsNullOrWhiteSpace(v.Note)));
            if (targets.Count == 0 && SelectedVoiceLine is not null)
                targets.Add(SelectedVoiceLine);
        }
        if (targets.Count == 0)
        {
            _shell.ShowToast("未选择备注", "请先勾选或选中至少一条含备注的音频");
            return;
        }

        int deleted = 0;
        var deletedIds = new List<string>();
        foreach (var item in targets)
        {
            if (string.IsNullOrWhiteSpace(item.Note)) continue;
            var rec = _shell.NoteStore.DeleteLocal(item.Model.Champion, item.Model.Locale, item.WemId);
            item.SetNoteSilent("");
            deletedIds.Add(rec.Id);
            deleted++;
        }
        if (deleted == 0)
        {
            _shell.ShowToast("无可用备注可删", "选中行当前没有备注内容");
            return;
        }

        if (_shell.AuthService.IsSignedIn)
        {
            await Task.Run(async () =>
            {
                foreach (var id in deletedIds)
                    await _shell.ApiClient.DeleteVoiceNoteAsync(id);
            });
        }

        AppendLog($"已删除 {deleted} 条音频备注记录");
        _shell.ShowToast("备注已删除", $"共清除 {deleted} 条音频备注记录");
    }

    private async Task OnAuthAccountChangedAsync()
    {
        try
        {
            if (_shell.AuthService.IsSignedIn)
                await _shell.NoteStore.SyncWithCloudAsync();
            var notesMap = _shell.NoteStore.LoadAll();
            foreach (var row in _allVoiceLines)
            {
                var id = AudioNoteStore.BuildNoteId(row.Model.Champion, row.Model.Locale, row.WemId);
                row.SetNoteSilent(notesMap.TryGetValue(id, out var rec) ? rec.Note : "");
            }
            AppendLog($"账号状态变更：已切换为 {_shell.AuthService.ActiveAccountKey} 的音频备注空间 ({notesMap.Count} 条)");
        }
        catch (Exception ex)
        {
            AppendLog($"账号备注刷新异常: {ex.Message}");
        }
    }

    [RelayCommand]
    private Task ExportCurrentSkinBundleAsync()
    {
        if (SelectedChampion?.Champion is not { } champ || SelectedSkin is not { } skin) return Task.CompletedTask;
        return ExportModelBundleCoreAsync(Path.Combine("Champions", champ.Alias), champ.Alias, skin.Node, champ.BaseWadPath);
    }

    [RelayCommand]
    private Task ExportCurrentCompanionBundleAsync()
    {
        if (SelectedCompanion?.LittleLegend is not { } comp || SelectedCompanionVariant is not { } variant) return Task.CompletedTask;
        return ExportModelBundleCoreAsync(Path.Combine("Companions", comp.SpeciesKey), comp.SpeciesKey, variant.Node, comp.CompanionsWadPath);
    }

    private Task ExportModelBundleCoreAsync(string entitySubFolder, string entityAlias, ChampionSkinNode skin, string baseWadPath)
    {
        return RunBusyAsync($"正在导出 {entityAlias} {skin.GetDisplayLabel(ShowChineseNames)} 完整资源包...", async () =>
        {
            var skinDir = WadScanner.SafeCombineUnderRoot(ExportOutputDir, Path.Combine(entitySubFolder, $"Skin_{skin.SkinIndex}"));
            Directory.CreateDirectory(skinDir);

            await Task.Run(() =>
            {
                using var wad = ReadOnlyWadArchive.Open(baseWadPath);
                byte[]? mainPng = null;
                var submeshPngs = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
                var pathToPng = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

                foreach (var texPath in skin.TexturePaths)
                {
                    if (!wad.TryGetBytesByPathOrHash(texPath, out var tBytes)) continue;
                    try
                    {
                        var decoded = TextureService.Decode(tBytes, GuessTexExt(texPath, tBytes));
                        var pngBytes = PngWriter.EncodeRgbaToPngBytes(decoded.Width, decoded.Height, decoded.Rgba);
                        pathToPng[texPath] = pngBytes;
                        if (mainPng is null && !PropertyBinDocument.IsUiPortraitTexture(texPath))
                            mainPng = pngBytes;
                        var stem = texPath.StartsWith("wadhash://", StringComparison.OrdinalIgnoreCase)
                            ? texPath["wadhash://".Length..]
                            : Path.GetFileNameWithoutExtension(texPath);
                        File.WriteAllBytes(Path.Combine(skinDir, $"{stem}.png"), pngBytes);
                    }
                    catch { }
                }

                if (skin.SubmeshTextures is not null)
                {
                    foreach (var (sub, tp) in skin.SubmeshTextures)
                    {
                        if (pathToPng.TryGetValue(tp, out var pb))
                            submeshPngs[sub] = pb;
                    }
                }

                RigSkeleton? rig = null;
                if (!string.IsNullOrEmpty(skin.SkeletonPath) && wad.TryGetBytesByPath(skin.SkeletonPath, out var sklBytes))
                {
                    try { rig = RigSkeleton.Parse(sklBytes, entityAlias); } catch { }
                }

                var anims = new List<(string Name, IAnimationEvaluator Clip)>();
                if (skin.AnimationPaths is not null)
                {
                    foreach (var ap in skin.AnimationPaths
                                 .OrderBy(ap => AnimationPriorityScore(ap, entityAlias))
                                 .ThenBy(ap => ap, StringComparer.OrdinalIgnoreCase)
                                 .Take(8))
                    {
                        if (wad.TryGetBytesByPath(ap, out var aBytes))
                        {
                            try
                            {
                                var name = Path.GetFileNameWithoutExtension(ap);
                                anims.Add((name, AnimationLoader.Parse(aBytes, name, ap)));
                            }
                            catch { }
                        }
                    }
                }

                if (!string.IsNullOrEmpty(skin.SimpleSkinPath) && wad.TryGetBytesByPath(skin.SimpleSkinPath, out var sknBytes))
                {
                    var model = ModelService.Decode(sknBytes, "skn");
                    ModelService.ExportGlb(
                        model,
                        Path.Combine(skinDir, $"{entityAlias}_skin{skin.SkinIndex}.glb"),
                        mainPng,
                        submeshPngs,
                        rig,
                        anims,
                        skin.InitialHiddenSubmeshes);
                    ModelService.ExportObj(model, Path.Combine(skinDir, $"{entityAlias}_skin{skin.SkinIndex}.obj"));
                }

                if (wad.TryGetBytesByPath(skin.BinPath, out var binBytes))
                {
                    var txt = PropertyBinDocument.Parse(binBytes).ToRitobinText(_names);
                    File.WriteAllText(Path.Combine(skinDir, $"skin{skin.SkinIndex}.py"), txt);
                }
            });

            AppendLog($"导出完整模型包完成 (含骨骼/动画/多材质): {skinDir}");
            _shell.ShowToast("资源导出成功", skinDir);
        });
    }

    [RelayCommand]
    private async Task PlayVoiceLineAsync(VoiceLineRowVm? row)
    {
        row ??= SelectedVoiceLine;
        if (row is null) return;

        try
        {
            var vgm = AudioTranscoder.FindVgmstream(_shell.Settings);
            if (string.IsNullOrEmpty(vgm))
                vgm = await AudioTranscoder.EnsureVgmstreamAsync(_shell.Settings, new Progress<string>(m => BusyMessage = m));

            var wavCache = Path.Combine(_shell.Settings.CacheDirectory, "audio", $"{row.Model.Champion}_{row.Model.Locale}_{row.WemId}.wav");
            if (!File.Exists(wavCache))
            {
                await Task.Run(() =>
                {
                    using var wad = ReadOnlyWadArchive.Open(row.Model.SourceWadPath);
                    var containerBytes = wad.TryGetBytesByPath(row.Model.ContainerEntryPath, out var b)
                        ? b
                        : throw new FileNotFoundException(row.Model.ContainerEntryPath);
                    var container = WwiseContainer.Parse(containerBytes);
                    var stream = container.Streams.First(s => s.WemId == row.WemId);
                    var wemBytes = container.ExtractStreamBytes(stream);
                    AudioTranscoder.DecodeWemToWav(vgm, wemBytes, wavCache);
                });
            }

            StopAudio();
            _audioReader = new AudioFileReader(wavCache);
            _waveOut = new WaveOut();
            _waveOut.Init(_audioReader);
            _waveOut.PlaybackStopped += (_, _) => Application.Current.Dispatcher.Invoke(() => NowPlayingLabel = "播放结束");
            _waveOut.Play();
            NowPlayingLabel = $"正在播放: {row.PrimaryEventName} ({row.WemId}.wem)";
        }
        catch (Exception ex)
        {
            _shell.ShowToast("音频播放失败", ex.Message);
        }
    }

    [RelayCommand]
    private void StopAudio()
    {
        try { _waveOut?.Stop(); } catch { }
        _waveOut?.Dispose(); _waveOut = null;
        _audioReader?.Dispose(); _audioReader = null;
        NowPlayingLabel = "已停止";
    }

    [RelayCommand]
    private async Task TranscribeSelectedVoiceAsync()
    {
        var targets = FilteredVoiceLines.Where(v => v.IsSelectedForBatch).ToList();
        if (targets.Count == 0 && SelectedVoiceLine is not null)
            targets.Add(SelectedVoiceLine);
        if (targets.Count == 0)
        {
            _shell.ShowToast("未选择语音", "请先勾选或选中至少一条语音");
            return;
        }
        await RunSpeechToTextBatchAsync(targets);
    }

    [RelayCommand]
    private async Task TranscribeAllFilteredAsync()
    {
        var targets = FilteredVoiceLines.ToList();
        if (targets.Count == 0) return;
        await RunSpeechToTextBatchAsync(targets);
    }

    private async Task RunSpeechToTextBatchAsync(IReadOnlyList<VoiceLineRowVm> targets)
    {
        _shell.Settings.Current.WhisperModel = SelectedWhisperModel;
        _shell.Settings.Current.WhisperDevice = SelectedWhisperDevice;
        _shell.Settings.Save();

        await RunBusyAsync($"正在准备 faster-whisper ({SelectedWhisperModel}/{SelectedWhisperDevice})...", async () =>
        {
            var vgm = AudioTranscoder.FindVgmstream(_shell.Settings);
            if (string.IsNullOrEmpty(vgm))
                vgm = await AudioTranscoder.EnsureVgmstreamAsync(_shell.Settings, new Progress<string>(m => BusyMessage = m), _opCts!.Token);

            var lang = SelectedVoiceLocale.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? "zh" : "en";
            int done = 0;
            var notesToPush = new List<RemoteVoiceNoteRecord>();

            foreach (var row in targets)
            {
                _opCts!.Token.ThrowIfCancellationRequested();
                done++;
                BusyMessage = $"[{done}/{targets.Count}] 转文字 {row.PrimaryEventName}...";
                ProgressPercent = done * 100.0 / targets.Count;

                try
                {
                    var wavPath = Path.Combine(_shell.Settings.CacheDirectory, "audio", $"{row.Model.Champion}_{row.Model.Locale}_{row.WemId}.wav");
                    if (!File.Exists(wavPath))
                    {
                        await Task.Run(() =>
                        {
                            using var wad = ReadOnlyWadArchive.Open(row.Model.SourceWadPath);
                            wad.TryGetBytesByPath(row.Model.ContainerEntryPath, out var cb);
                            var c = WwiseContainer.Parse(cb);
                            var s = c.Streams.First(x => x.WemId == row.WemId);
                            AudioTranscoder.DecodeWemToWav(vgm, c.ExtractStreamBytes(s), wavPath, _opCts.Token);
                        }, _opCts.Token);
                    }

                    var res = await _whisper.TranscribeAsync(wavPath, lang, SelectedWhisperModel, SelectedWhisperDevice, ct: _opCts.Token);
                    var cleanText = string.IsNullOrWhiteSpace(res.Text) ? "(无语音内容)" : res.Text.Trim();

                    Application.Current.Dispatcher.Invoke(() =>
                    {
                        row.Transcript = cleanText;
                        row.DetectedLanguage = res.Language;
                        row.TranscriptStatus = $"完成 ({res.Duration:F1}s)";
                        if (cleanText != "(无语音内容)")
                            row.SetNoteSilent(cleanText);
                    });

                    if (cleanText != "(无语音内容)")
                    {
                        notesToPush.Add(_shell.NoteStore.UpsertLocal(
                            row.Model.Champion,
                            row.Model.Skin,
                            row.Model.Locale,
                            row.PrimaryEventName,
                            row.WemId,
                            cleanText,
                            source: "whisper"));
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Application.Current.Dispatcher.Invoke(() => row.TranscriptStatus = "失败: " + ex.Message);
                }
            }

            if (notesToPush.Count > 0 && _shell.AuthService.IsSignedIn)
            {
                await _shell.ApiClient.UpsertVoiceNotesAsync(notesToPush, _opCts!.Token);
            }

            AppendLog($"faster-whisper 语音转文字完成：{done} 条（已自动写入备注并绑定至账号）");
        });
    }

    [RelayCommand]
    private async Task ExportVoiceLinesAsync()
    {
        var targets = FilteredVoiceLines.Where(v => v.IsSelectedForBatch).ToList();
        if (targets.Count == 0) targets = FilteredVoiceLines.ToList();
        if (targets.Count == 0) return;

        await RunBusyAsync($"正在导出 {targets.Count} 条语音与备注文本...", async () =>
        {
            var vgm = AudioTranscoder.FindVgmstream(_shell.Settings);
            if (VoiceExportFormat != AudioOutputFormat.KeepWem && string.IsNullOrEmpty(vgm))
                vgm = await AudioTranscoder.EnsureVgmstreamAsync(_shell.Settings, new Progress<string>(m => BusyMessage = m), _opCts!.Token);

            var outRoot = WadScanner.SafeCombineUnderRoot(ExportOutputDir,
                Path.Combine("Voices", targets[0].Model.Champion, targets[0].Model.Locale));
            Directory.CreateDirectory(outRoot);

            var manifest = new List<object>();
            int done = 0;

            await Task.Run(() =>
            {
                var containerCache = new Dictionary<string, WwiseContainer>(StringComparer.OrdinalIgnoreCase);
                foreach (var row in targets)
                {
                    _opCts!.Token.ThrowIfCancellationRequested();
                    done++;
                    BusyMessage = $"[{done}/{targets.Count}] 导出 {row.Model.SemanticExportName}";
                    ProgressPercent = done * 100.0 / targets.Count;

                    var cacheKey = $"{row.Model.SourceWadPath}|{row.Model.ContainerEntryPath}";
                    if (!containerCache.TryGetValue(cacheKey, out var container))
                    {
                        using var wad = ReadOnlyWadArchive.Open(row.Model.SourceWadPath);
                        wad.TryGetBytesByPath(row.Model.ContainerEntryPath, out var cb);
                        container = WwiseContainer.Parse(cb);
                        containerCache[cacheKey] = container;
                    }
                    var stream = container.Streams.First(s => s.WemId == row.WemId);
                    var wemBytes = container.ExtractStreamBytes(stream);

                    var subDir = Path.Combine(outRoot, WadScanner.SanitizeSegment(row.SemanticGroup));
                    var baseNoExt = Path.Combine(subDir, row.Model.SemanticExportName);
                    var exportedPath = AudioTranscoder.ExportAudioStream(vgm, wemBytes, baseNoExt, VoiceExportFormat, _opCts.Token);

                    var textToWrite = !string.IsNullOrWhiteSpace(row.Note) ? row.Note : row.Transcript;
                    if (!string.IsNullOrWhiteSpace(textToWrite) && textToWrite != "(无语音内容)")
                        File.WriteAllText(baseNoExt + ".txt", textToWrite + Environment.NewLine);

                    manifest.Add(new
                    {
                        wemId = row.WemId,
                        group = row.SemanticGroup,
                        events = row.Model.EventNames,
                        file = Path.GetRelativePath(outRoot, exportedPath),
                        note = row.Note,
                        transcript = row.Transcript
                    });
                }
                File.WriteAllText(Path.Combine(outRoot, "voice_manifest.json"),
                    JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
            }, _opCts!.Token);

            AppendLog($"语音与备注导出完成：{targets.Count} 条 -> {outRoot}");
            _shell.ShowToast("语音导出成功", outRoot);
        });
    }

    [RelayCommand]
    private async Task SyncTranscriptsToCloudAsync()
    {
        if (!_shell.AuthService.IsSignedIn)
        {
            _shell.ShowToast("需要登录 Holos", "请点击右上角个人中心登录 Holos，以将备注与文本同步到云端账号。");
            return;
        }

        await RunBusyAsync("正在双向同步账号音频备注与文本...", async () =>
        {
            var (pushed, pulled, total) = await _shell.NoteStore.SyncWithCloudAsync(_opCts!.Token);
            var notesMap = _shell.NoteStore.LoadAll();
            Application.Current.Dispatcher.Invoke(() =>
            {
                foreach (var row in _allVoiceLines)
                {
                    var id = AudioNoteStore.BuildNoteId(row.Model.Champion, row.Model.Locale, row.WemId);
                    if (notesMap.TryGetValue(id, out var rec))
                        row.SetNoteSilent(rec.Note);
                }
            });

            // Also share completed Whisper lines to public library if present
            int pubOk = 0;
            foreach (var row in _allVoiceLines.Where(x => !string.IsNullOrWhiteSpace(x.Transcript) && x.Transcript != "(无语音内容)"))
            {
                var rec = new RemoteTranscriptRecord
                {
                    Id = AudioNoteStore.BuildNoteId(row.Model.Champion, row.Model.Locale, row.WemId),
                    Champion = row.Model.Champion,
                    Skin = row.Model.Skin,
                    Locale = row.Model.Locale,
                    EventName = row.PrimaryEventName,
                    WemId = row.WemId.ToString(),
                    Text = row.Transcript,
                    Language = row.DetectedLanguage,
                    Model = SelectedWhisperModel,
                    Shared = true
                };
                if (await _shell.ApiClient.PutTranscriptAsync(rec, _opCts!.Token)) pubOk++;
            }

            AppendLog($"账号备注同步完成：共 {total} 条（上传 {pushed}，拉取 {pulled}，公共台词 {pubOk}）");
            _shell.ShowToast("账号同步成功", $"账号备注共 {total} 条 · 上传 {pushed} / 拉取 {pulled}");
        });
    }

    [RelayCommand]
    private async Task PullCloudTranscriptsAsync()
    {
        var champAlias = SelectedChampion?.Champion?.Alias;
        if (string.IsNullOrEmpty(champAlias)) return;
        var items = await _shell.ApiClient.SearchPublicTranscriptsAsync(champAlias, SelectedVoiceLocale);
        if (items.Count == 0)
        {
            _shell.ShowToast("云端暂无匹配文本", $"{champAlias} [{SelectedVoiceLocale}]");
            return;
        }
        var map = items.ToDictionary(i => i.WemId, i => i.Text, StringComparer.OrdinalIgnoreCase);
        int filled = 0;
        foreach (var row in _allVoiceLines)
        {
            if (map.TryGetValue(row.WemId.ToString(), out var text))
            {
                row.Transcript = text;
                row.TranscriptStatus = "云端匹配";
                if (string.IsNullOrWhiteSpace(row.Note))
                {
                    row.SetNoteSilent(text);
                    _shell.NoteStore.UpsertLocal(row.Model.Champion, row.Model.Skin, row.Model.Locale, row.PrimaryEventName, row.WemId, text, "cloud");
                }
                filled++;
            }
        }
        _shell.ShowToast("云端文本匹配完成", $"已回填 {filled} 条文本");
    }

    // Multi-source Resources (Game\DATA & LeagueClient\Plugins)
    private async Task LoadEncyclopediaCategoryAsync(EncyclopediaCategoryTab tab)
    {
        var nextCts = new CancellationTokenSource();
        var prevCts = Interlocked.Exchange(ref _thumbCts, nextCts);
        if (prevCts is not null)
        {
            try { prevCts.Cancel(); } catch { }
            try { prevCts.Dispose(); } catch { }
        }

        if (tab.Key == "bgm")
        {
            try
            {
                _bgmTracksCache ??= await Task.Run(() => LeagueClientDataService.LoadBgmCatalog(GameDataPath, _names));
                Application.Current.Dispatcher.Invoke(() =>
                {
                    _allEncyclopediaRows.Clear();
                    foreach (var b in _bgmTracksCache)
                    {
                        var rec = new ClientEncyclopediaRecord(
                            "背景音乐",
                            b.Id,
                            b.Title,
                            $"{b.CategoryTag} · {b.SizeLabel}",
                            b.UsageScenario,
                            null,
                            JsonSerializer.Serialize(b, PrettyJsonOpts),
                            CategoryKey: "bgm");
                        _allEncyclopediaRows.Add(new EncyclopediaRowVm(rec, b));
                    }
                    EncyclopediaSummary = $"{tab.Label} · 共 {_allEncyclopediaRows.Count:N0} 轨（覆盖客户端大厅 / BP / 云顶 / 局内地图音乐）";
                    ApplyEncyclopediaFilter();
                    SelectedEncyclopediaItem = FilteredEncyclopediaItems.FirstOrDefault();
                });
            }
            catch (Exception ex)
            {
                EncyclopediaSummary = $"读取背景音乐失败: {ex.Message}";
            }
            return;
        }

        if (_clientData is not { HasData: true })
        {
            EncyclopediaSummary = "未检测到 LeagueClient\\Plugins\\rcp-be-lol-game-data（请勾选包含客户端插件并选择游戏根目录或 Plugins 目录重新扫描）";
            _allEncyclopediaRows.Clear();
            FilteredEncyclopediaItems.Clear();
            return;
        }

        try
        {
            var items = await Task.Run(() => _clientData.LoadCategory(tab.Key));
            Application.Current.Dispatcher.Invoke(() =>
            {
                _allEncyclopediaRows.Clear();
                foreach (var it in items)
                    _allEncyclopediaRows.Add(new EncyclopediaRowVm(it));
                EncyclopediaSummary = $"{tab.Label} · 共 {items.Count:N0} 项";
                ApplyEncyclopediaFilter();
                SelectedEncyclopediaItem = FilteredEncyclopediaItems.FirstOrDefault();
            });
        }
        catch (Exception ex)
        {
            EncyclopediaSummary = $"读取 {tab.Label} 失败: {ex.Message}";
        }
    }

    public void RequestEncyclopediaThumb(EncyclopediaRowVm row)
    {
        if (row.ThumbRequested || row.ThumbImage is not null || row.IsBgm) return;
        var assetPath = row.Record.IconAssetPath;
        if (_clientData is null || string.IsNullOrWhiteSpace(assetPath)) return;
        row.ThumbRequested = true;

        if (_thumbCache.TryGetValue(assetPath, out var cached))
        {
            row.ThumbImage = cached;
            return;
        }

        var activeCts = Volatile.Read(ref _thumbCts);
        CancellationToken ct;
        if (activeCts is null)
            ct = CancellationToken.None;
        else
        {
            try { ct = activeCts.Token; }
            catch (ObjectDisposedException) { return; }
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await _thumbGate.WaitAsync(ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            try
            {
                if (ct.IsCancellationRequested || _clientData is not { HasData: true }) return;
                var bytes = _clientData.TryReadGameDataAsset(assetPath, out _);
                if (bytes is null || bytes.Length == 0 || ct.IsCancellationRequested) return;
                var bmp = DecodeThumbBitmap(bytes, Path.GetExtension(assetPath), decodeWidth: 88);
                if (bmp is not null)
                {
                    _thumbCache[assetPath] = bmp;
                    if (!ct.IsCancellationRequested)
                        _ = Application.Current.Dispatcher.BeginInvoke(() => row.ThumbImage = bmp);
                }
            }
            catch { }
            finally
            {
                try { _thumbGate.Release(); } catch { }
            }
        });
    }

    private async Task ShowEncyclopediaDetailAsync(EncyclopediaRowVm row)
    {
        RequestEncyclopediaThumb(row);
        var nextDetailCts = new CancellationTokenSource();
        var prevDetailCts = Interlocked.Exchange(ref _champDetailCts, nextDetailCts);
        if (prevDetailCts is not null)
        {
            try { prevDetailCts.Cancel(); } catch { }
            try { prevDetailCts.Dispose(); } catch { }
        }
        var ct = nextDetailCts.Token;

        if (row.IsBgm && row.BgmTrack is { } bgm)
        {
            IsChampionDetailMode = false;
            IsBgmDetailMode = true;
            IsStandardDetailMode = false;
            SelectedChampionRichDetail = null;
            SelectedBgmTrack = bgm;
            return;
        }

        if (row.Record.CategoryKey == "champions" && row.Record.NumericId is int champId && _clientData is { HasData: true })
        {
            if (!_richProfileCache.TryGetValue(champId, out var profile))
            {
                profile = await Task.Run(() => _clientData.LoadRichChampionProfile(champId));
                if (profile is not null) _richProfileCache[champId] = profile;
            }
            if (ct.IsCancellationRequested) return;

            if (profile is not null)
            {
                var detailVm = new ChampionDetailVm(profile);
                IsChampionDetailMode = true;
                IsBgmDetailMode = false;
                IsStandardDetailMode = false;
                SelectedBgmTrack = null;
                SelectedChampionRichDetail = detailVm;
                _ = HydrateChampionDetailImagesAsync(detailVm, ct);
                return;
            }
        }

        IsChampionDetailMode = false;
        IsBgmDetailMode = false;
        IsStandardDetailMode = true;
        SelectedChampionRichDetail = null;
        SelectedBgmTrack = null;

        EncyclopediaDetailTitle = $"{row.Name}  (ID: {row.Id})";
        EncyclopediaDetailSubTitle = row.SubTitle;
        EncyclopediaDetailDesc = string.IsNullOrWhiteSpace(row.Description) ? "暂无文本描述" : row.Description;
        EncyclopediaDetailJson = row.Record.RawJson;

        if (_clientData is null || string.IsNullOrWhiteSpace(row.Record.IconAssetPath))
        {
            EncyclopediaPreviewIcon = null;
            return;
        }

        var iconBytes = await Task.Run(() => _clientData.TryReadGameDataAsset(row.Record.IconAssetPath, out _));
        if (ct.IsCancellationRequested) return;
        EncyclopediaPreviewIcon = iconBytes is { Length: > 0 }
            ? DecodeThumbBitmap(iconBytes, Path.GetExtension(row.Record.IconAssetPath), decodeWidth: 0)
            : null;
    }

    private async Task HydrateChampionDetailImagesAsync(ChampionDetailVm vm, CancellationToken ct)
    {
        if (_clientData is not { HasData: true }) return;

        ImageSource? LoadClientImg(string? path, int decodeWidth)
        {
            if (string.IsNullOrWhiteSpace(path) || ct.IsCancellationRequested) return null;
            var cacheKey = $"{path}#{decodeWidth}";
            if (_thumbCache.TryGetValue(cacheKey, out var hit)) return hit;
            var bytes = _clientData?.TryReadGameDataAsset(path, out _);
            if (bytes is null || bytes.Length == 0) return null;
            var bmp = DecodeThumbBitmap(bytes, Path.GetExtension(path), decodeWidth);
            if (bmp is not null) _thumbCache[cacheKey] = bmp;
            return bmp;
        }

        await Task.Run(() =>
        {
            if (ct.IsCancellationRequested) return;
            var portrait = LoadClientImg(vm.Profile.SquarePortraitPath, 160);
            if (portrait is not null)
                Application.Current.Dispatcher.BeginInvoke(() => vm.PortraitImage = portrait);

            if (vm.Passive is not null)
            {
                var pi = LoadClientImg(vm.Passive.Info.AbilityIconPath, 72);
                if (pi is not null) Application.Current.Dispatcher.BeginInvoke(() => vm.Passive.IconImage = pi);
            }
            foreach (var sp in vm.Spells)
            {
                if (ct.IsCancellationRequested) return;
                var si = LoadClientImg(sp.Info.AbilityIconPath, 72);
                if (si is not null) Application.Current.Dispatcher.BeginInvoke(() => sp.IconImage = si);
            }

            // Show ONLY the vertical loading portrait (loadScreenPath) per design spec
            foreach (var sk in vm.Skins)
            {
                if (ct.IsCancellationRequested) return;
                var vert = LoadClientImg(sk.Meta.LoadScreenPath, 220) ?? LoadClientImg(sk.Meta.TilePath, 180);
                if (vert is not null)
                    Application.Current.Dispatcher.BeginInvoke(() => sk.VerticalPortrait = vert);

                foreach (var ch in sk.Chromas)
                {
                    if (ct.IsCancellationRequested) return;
                    var ci = LoadClientImg(ch.Meta.ChromaPath, 80);
                    if (ci is not null)
                        Application.Current.Dispatcher.BeginInvoke(() => ch.PreviewImage = ci);
                }
            }
        }, ct);
    }

    [RelayCommand]
    private async Task PlaySelectedBgmAsync()
    {
        var bgm = SelectedBgmTrack;
        if (bgm is null) return;
        try
        {
            var vgm = AudioTranscoder.FindVgmstream(_shell.Settings);
            if (string.IsNullOrEmpty(vgm))
                vgm = await AudioTranscoder.EnsureVgmstreamAsync(_shell.Settings, new Progress<string>(m => BusyMessage = m));

            var wavCache = Path.Combine(_shell.Settings.CacheDirectory, "bgm", $"{WadScanner.SanitizeSegment(bgm.Id)}.wav");
            if (!File.Exists(wavCache))
            {
                await Task.Run(() =>
                {
                    using var wad = ReadOnlyWadArchive.Open(bgm.SourceWadPath);
                    byte[] rawAudio;
                    if (bgm.Extension.Equals("wem", StringComparison.OrdinalIgnoreCase))
                    {
                        var containerPath = bgm.WpkOrBnkPath ?? bgm.InternalPath;
                        var containerBytes = wad.TryGetBytesByPath(containerPath, out var cb) ? cb
                            : (wad.TryGetBytes(bgm.EntryHash, out var hb) ? hb : throw new FileNotFoundException(containerPath));
                        var container = WwiseContainer.Parse(containerBytes);
                        var stream = container.Streams.First(s => s.WemId == bgm.StreamId);
                        rawAudio = container.ExtractStreamBytes(stream);
                    }
                    else
                    {
                        if (!wad.TryGetBytes(bgm.EntryHash, out rawAudio))
                            throw new FileNotFoundException(bgm.InternalPath);
                    }
                    AudioTranscoder.DecodeAudioToWav(vgm, rawAudio, bgm.Extension, wavCache);
                });
            }

            StopAudio();
            _audioReader = new AudioFileReader(wavCache);
            _waveOut = new WaveOut();
            _waveOut.Init(_audioReader);
            _waveOut.PlaybackStopped += (_, _) => Application.Current.Dispatcher.Invoke(() =>
            {
                NowPlayingLabel = "播放结束";
                BgmPlaybackStatus = "播放结束";
            });
            _waveOut.Play();
            NowPlayingLabel = $"正在播放 BGM: {bgm.Title}";
            BgmPlaybackStatus = $"正在播放 ({bgm.CategoryTag}) · {bgm.SizeLabel}";
        }
        catch (Exception ex)
        {
            BgmPlaybackStatus = $"播放失败: {ex.Message}";
            _shell.ShowToast("背景音乐播放失败", ex.Message);
        }
    }

    [RelayCommand]
    private async Task ExportSelectedBgmAsync()
    {
        var bgm = SelectedBgmTrack;
        if (bgm is null) return;
        await RunBusyAsync($"正在导出背景音乐 {bgm.Title}...", async () =>
        {
            var dir = WadScanner.SafeCombineUnderRoot(ExportOutputDir, Path.Combine("Audio", "BGM"));
            Directory.CreateDirectory(dir);
            var vgm = AudioTranscoder.FindVgmstream(_shell.Settings)
                      ?? await AudioTranscoder.EnsureVgmstreamAsync(_shell.Settings, new Progress<string>(m => BusyMessage = m));
            var safeTitle = WadScanner.SanitizeSegment($"{bgm.CategoryTag}_{bgm.Title}_{bgm.Id}");

            string outFile = await Task.Run(() =>
            {
                using var wad = ReadOnlyWadArchive.Open(bgm.SourceWadPath);
                byte[] rawAudio;
                if (bgm.Extension.Equals("wem", StringComparison.OrdinalIgnoreCase))
                {
                    var containerPath = bgm.WpkOrBnkPath ?? bgm.InternalPath;
                    var cb = wad.TryGetBytesByPath(containerPath, out var b) ? b : wad.ReadBytes(bgm.EntryHash);
                    var container = WwiseContainer.Parse(cb);
                    var stream = container.Streams.First(s => s.WemId == bgm.StreamId);
                    rawAudio = container.ExtractStreamBytes(stream);
                }
                else
                {
                    rawAudio = wad.ReadBytes(bgm.EntryHash);
                }

                var wavPath = Path.Combine(dir, $"{safeTitle}.wav");
                AudioTranscoder.DecodeAudioToWav(vgm, rawAudio, bgm.Extension, wavPath);
                if (VoiceExportFormat == AudioOutputFormat.Mp3)
                {
                    var mp3Path = Path.Combine(dir, $"{safeTitle}.mp3");
                    AudioTranscoder.ConvertWavToMp3(wavPath, mp3Path);
                    return mp3Path;
                }
                return wavPath;
            });

            AppendLog($"导出背景音乐完成: {outFile}");
            _shell.ShowToast("背景音乐导出成功", outFile);
        });
    }

    [RelayCommand]
    private async Task ExportSelectedEncyclopediaItemAsync()
    {
        if (SelectedEncyclopediaItem is null) return;
        if (SelectedEncyclopediaItem.IsBgm)
        {
            await ExportSelectedBgmAsync();
            return;
        }
        var row = SelectedEncyclopediaItem;
        var dir = WadScanner.SafeCombineUnderRoot(ExportOutputDir, Path.Combine("Resources", row.Record.Category));
        Directory.CreateDirectory(dir);
        var stem = WadScanner.SanitizeSegment($"{row.Id}_{row.Name}");
        File.WriteAllText(Path.Combine(dir, $"{stem}.json"), row.Record.RawJson);
        if (_clientData is not null && !string.IsNullOrWhiteSpace(row.Record.IconAssetPath))
        {
            var icon = _clientData.TryReadGameDataAsset(row.Record.IconAssetPath, out _);
            if (icon is not null)
            {
                var ext = Path.GetExtension(row.Record.IconAssetPath);
                if (string.Equals(ext, ".tex", StringComparison.OrdinalIgnoreCase) || string.Equals(ext, ".dds", StringComparison.OrdinalIgnoreCase))
                {
                    var dec = TextureService.Decode(icon, ext);
                    PngWriter.WriteRgbaToFile(dec.Width, dec.Height, dec.Rgba, Path.Combine(dir, $"{stem}.png"));
                }
                else
                {
                    File.WriteAllBytes(Path.Combine(dir, $"{stem}{ext}"), icon);
                }
            }
        }
        AppendLog($"导出资源完成: {dir}\\{stem}");
        _shell.ShowToast("资源导出完成", dir);
    }

    [RelayCommand]
    private async Task ExportCategoryEncyclopediaAsync()
    {
        if (SelectedEncyclopediaCategory is null || _allEncyclopediaRows.Count == 0) return;
        var tab = SelectedEncyclopediaCategory;
        var rows = FilteredEncyclopediaItems.ToList();

        if (tab.Key == "bgm")
        {
            await RunBusyAsync($"正在批量导出背景音乐 ({rows.Count} 轨)...", async () =>
            {
                var outDir = WadScanner.SafeCombineUnderRoot(ExportOutputDir, Path.Combine("Resources", "背景音乐"));
                Directory.CreateDirectory(outDir);
                var vgm = AudioTranscoder.FindVgmstream(_shell.Settings)
                          ?? await AudioTranscoder.EnsureVgmstreamAsync(_shell.Settings, new Progress<string>(m => BusyMessage = m), _opCts!.Token);

                await Task.Run(() =>
                {
                    var manifest = new List<object>(rows.Count);
                    int done = 0;
                    foreach (var r in rows)
                    {
                        _opCts!.Token.ThrowIfCancellationRequested();
                        done++;
                        var bgm = r.BgmTrack;
                        if (bgm is null) continue;
                        if (done % 5 == 0 || done == rows.Count)
                        {
                            BusyMessage = $"[{done}/{rows.Count}] {bgm.Title}";
                            ProgressPercent = done * 100.0 / rows.Count;
                        }
                        try
                        {
                            using var wad = ReadOnlyWadArchive.Open(bgm.SourceWadPath);
                            byte[] rawAudio;
                            if (bgm.Extension.Equals("wem", StringComparison.OrdinalIgnoreCase))
                            {
                                var cp = bgm.WpkOrBnkPath ?? bgm.InternalPath;
                                var cb = wad.TryGetBytesByPath(cp, out var b) ? b : wad.ReadBytes(bgm.EntryHash);
                                var container = WwiseContainer.Parse(cb);
                                rawAudio = container.ExtractStreamBytes(container.Streams.First(s => s.WemId == bgm.StreamId));
                            }
                            else
                            {
                                rawAudio = wad.ReadBytes(bgm.EntryHash);
                            }
                            var safeName = WadScanner.SanitizeSegment($"{done:D3}_{bgm.CategoryTag}_{bgm.Title}");
                            var outAudio = Path.Combine(outDir, $"{safeName}.wav");
                            AudioTranscoder.DecodeAudioToWav(vgm, rawAudio, bgm.Extension, outAudio, _opCts!.Token);
                            if (VoiceExportFormat == AudioOutputFormat.Mp3)
                            {
                                var mp3 = Path.Combine(outDir, $"{safeName}.mp3");
                                AudioTranscoder.ConvertWavToMp3(outAudio, mp3);
                                File.Delete(outAudio);
                                outAudio = mp3;
                            }
                            manifest.Add(new { bgm.Title, bgm.CategoryTag, bgm.UsageScenario, bgm.InternalPath, file = Path.GetFileName(outAudio) });
                        }
                        catch { }
                    }
                    File.WriteAllText(Path.Combine(outDir, "bgm_manifest.json"), JsonSerializer.Serialize(manifest, PrettyJsonOpts));
                }, _opCts!.Token);

                AppendLog($"批量导出背景音乐 {rows.Count} 轨 -> {outDir}");
                _shell.ShowToast("背景音乐批量导出完成", outDir);
            });
            return;
        }

        if (_clientData is not { HasData: true }) return;

        await RunBusyAsync($"正在批量导出 {tab.Label} ({rows.Count} 项)...", async () =>
        {
            var outDir = WadScanner.SafeCombineUnderRoot(ExportOutputDir, Path.Combine("Resources", tab.Label));
            var iconsDir = Path.Combine(outDir, "icons");
            Directory.CreateDirectory(iconsDir);

            await Task.Run(() =>
            {
                var summaryList = new List<object>(rows.Count);
                int done = 0;
                foreach (var r in rows)
                {
                    _opCts!.Token.ThrowIfCancellationRequested();
                    done++;
                    if (done % 25 == 0 || done == rows.Count)
                    {
                        BusyMessage = $"[{done}/{rows.Count}] {r.Name}";
                        ProgressPercent = done * 100.0 / rows.Count;
                    }
                    string? savedIcon = null;
                    if (!string.IsNullOrWhiteSpace(r.Record.IconAssetPath))
                    {
                        var bytes = _clientData.TryReadGameDataAsset(r.Record.IconAssetPath, out _);
                        if (bytes is not null)
                        {
                            var ext = Path.GetExtension(r.Record.IconAssetPath);
                            if (string.IsNullOrEmpty(ext)) ext = ".png";
                            var iconFile = WadScanner.SanitizeSegment($"{r.Id}_{r.Name}") + ext;
                            File.WriteAllBytes(Path.Combine(iconsDir, iconFile), bytes);
                            savedIcon = "icons/" + iconFile;
                        }
                    }
                    summaryList.Add(new { r.Id, r.Name, r.SubTitle, r.Description, iconFile = savedIcon });
                }
                File.WriteAllText(Path.Combine(outDir, $"{tab.Key}.json"),
                    JsonSerializer.Serialize(summaryList, PrettyJsonOpts));
            }, _opCts!.Token);

            AppendLog($"批量导出多源资源 [{tab.Label}] {rows.Count} 项 -> {outDir}");
            _shell.ShowToast("多源资源导出完成", outDir);
        });
    }

    // WAD Explorer
    private async Task LoadWadEntriesAsync(WadNodeRow wadRow)
    {
        try
        {
            var entries = await Task.Run(() =>
            {
                using var wad = ReadOnlyWadArchive.Open(wadRow.Summary.FullPath);
                return wad.ReadEntries(_names).OrderBy(e => e.Path ?? PathHashing.ToHex(e.Hash), StringComparer.OrdinalIgnoreCase).ToList();
            });
            _currentWadAllEntries.Clear();
            _currentWadAllEntries.AddRange(entries);
            ApplyWadEntryFilter();
        }
        catch (Exception ex)
        {
            AppendLog($"读取 WAD 失败: {ex.Message}");
        }
    }

    private async Task PreviewWadEntryAsync(WadSummaryItem wadSum, WadEntryItem entry)
    {
        try
        {
            var bytes = await Task.Run(() =>
            {
                using var wad = ReadOnlyWadArchive.Open(wadSum.FullPath);
                return wad.ReadBytes(entry.Hash);
            });

            var ext = entry.Extension;
            WadPreviewMeta = $"{entry.DisplayName} · {WadSummaryItem.FormatBytes(bytes.Length)} · {entry.StorageType}";

            if (ext is "tex" or "dds" or "tga")
            {
                var img = await Task.Run(() => TextureService.Decode(bytes, ext));
                WadPreviewImage = CreateBitmap(img);
                WadPreviewMeta += $" · {img.Summary}";
                ShowWadImagePreview = true;
                ShowWadModelPreview = false;
                ShowWadTextPreview = false;
            }
            else if (ext is "png" or "jpg" or "jpeg")
            {
                WadPreviewImage = LoadStandardBitmap(bytes);
                ShowWadImagePreview = true;
                ShowWadModelPreview = false;
                ShowWadTextPreview = false;
            }
            else if (ext is "skn" or "scb" or "sco")
            {
                SkinScenePayload payload = await Task.Run(() =>
                {
                    var model = ModelService.Decode(bytes, ext);
                    RigSkeleton? rig = null;
                    DecodedTexture? tex = null;
                    var texChoices = new List<TextureChoice>();
                    var animChoices = new List<AnimationChoice>();

                    using var wad = ReadOnlyWadArchive.Open(wadSum.FullPath);
                    if (!string.IsNullOrEmpty(entry.Path))
                    {
                        var sklCandidate = Path.ChangeExtension(entry.Path, ".skl");
                        if (wad.TryGetBytesByPath(sklCandidate, out var sklBytes))
                        {
                            try { rig = RigSkeleton.Parse(sklBytes, Path.GetFileNameWithoutExtension(sklCandidate)); } catch { }
                        }
                        var folder = Path.GetDirectoryName(entry.Path)?.Replace('\\', '/') ?? "";
                        var sameFolder = _currentWadAllEntries
                            .Where(e => e.Path is not null && e.Path.StartsWith(folder, StringComparison.OrdinalIgnoreCase))
                            .ToList();

                        foreach (var te in sameFolder.Where(x => x.Extension is "tex" or "dds" && !x.Path!.Contains("/particles/", StringComparison.OrdinalIgnoreCase)).Take(40))
                        {
                            texChoices.Add(new TextureChoice(te.DisplayName, te.Path!));
                            if (tex is null && wad.TryGetBytesByPath(te.Path!, out var tb))
                            {
                                try { tex = TextureService.Decode(tb, te.Extension); } catch { }
                            }
                        }
                        var animRoot = folder + "/animations";
                        foreach (var ae in _currentWadAllEntries.Where(x => x.Extension == "anm" && x.Path is not null && x.Path.StartsWith(animRoot, StringComparison.OrdinalIgnoreCase)).Take(80))
                            animChoices.Add(new AnimationChoice(FormatAnimDisplayName(ae.Path!), ae.Path!));
                    }

                    DecodedTexture? LoadWadTex(string p)
                    {
                        using var w = ReadOnlyWadArchive.Open(wadSum.FullPath);
                        return w.TryGetBytesByPath(p, out var raw) ? TextureService.Decode(raw, Path.GetExtension(p)) : null;
                    }
                    IAnimationEvaluator? LoadWadAnim(string p)
                    {
                        using var w = ReadOnlyWadArchive.Open(wadSum.FullPath);
                        return w.TryGetBytesByPath(p, out var raw) ? AnimationLoader.Parse(raw, Path.GetFileNameWithoutExtension(p), p) : null;
                    }

                    return new SkinScenePayload(
                        Target: SceneTarget.WadExplorer,
                        Model: model,
                        DefaultTexture: tex,
                        SubmeshTextures: null,
                        SubmeshTexturePaths: null,
                        InitialHiddenSubmeshes: null,
                        Rig: rig,
                        AvailableTextures: texChoices,
                        TextureLoader: LoadWadTex,
                        AnimationChoices: animChoices,
                        AnimationLoader: LoadWadAnim);
                });

                SkinSceneUpdated?.Invoke(payload);
                ShowWadImagePreview = false;
                ShowWadModelPreview = true;
                ShowWadTextPreview = false;
            }
            else if (ext == "skl")
            {
                var sk = await Task.Run(() => ModelService.DecodeSkeleton(bytes, entry.DisplayName));
                WadPreviewText = $"骨骼名: {sk.Name}\n关节数量: {sk.JointCount}\n受影响骨骼数: {sk.InfluenceCount}\n\n" +
                                 string.Join("\n", sk.JointNames.Select((n, idx) => $"[{idx:D3}] {n}"));
                ShowWadImagePreview = false;
                ShowWadModelPreview = false;
                ShowWadTextPreview = true;
            }
            else if (ext == "bin")
            {
                var text = await Task.Run(() => PropertyBinDocument.Parse(bytes).ToRitobinText(_names, 2000));
                WadPreviewText = text;
                ShowWadImagePreview = false;
                ShowWadModelPreview = false;
                ShowWadTextPreview = true;
            }
            else if (ext is "bnk" or "wpk")
            {
                var container = WwiseContainer.Parse(bytes);
                var lines = container.Streams.Take(300).Select(s => $"[{s.Index:D3}] {s.FileName,-20} {s.CodecName,-14} {WadSummaryItem.FormatBytes(s.Length)}");
                WadPreviewText = $"容器格式: {container.ContainerFormat.ToUpperInvariant()} · 共 {container.Streams.Count} 条流\n\n" + string.Join("\n", lines);
                ShowWadImagePreview = false;
                ShowWadModelPreview = false;
                ShowWadTextPreview = true;
            }
            else
            {
                WadPreviewText = LooksLikeText(bytes)
                    ? System.Text.Encoding.UTF8.GetString(bytes, 0, Math.Min(bytes.Length, 128 * 1024))
                    : FormatHexDump(bytes, 4096);
                ShowWadImagePreview = false;
                ShowWadModelPreview = false;
                ShowWadTextPreview = true;
            }
        }
        catch (Exception ex)
        {
            WadPreviewText = $"预览失败: {ex.Message}";
            ShowWadImagePreview = false;
            ShowWadModelPreview = false;
            ShowWadTextPreview = true;
        }
    }

    [RelayCommand]
    private async Task ExtractFilteredWadEntriesAsync()
    {
        if (SelectedWad is null || FilteredWadEntries.Count == 0) return;
        var wadSummary = SelectedWad.Summary;
        var items = FilteredWadEntries.Select(x => x.Entry).ToList();

        await RunBusyAsync($"正在提取 {items.Count} 个条目...", async () =>
        {
            var opts = new ExtractionJobOptions(
                Path.Combine(ExportOutputDir, Path.GetFileNameWithoutExtension(wadSummary.FileName)),
                ExportConvertTextures,
                VoiceExportFormat,
                ExportConvertBin,
                ExportModelsGlb,
                ExportOverwrite);

            var progress = new Progress<(int Done, int Total, string Current)>(p =>
            {
                BusyMessage = $"[{p.Done}/{p.Total}] {p.Current}";
                ProgressPercent = p.Done * 100.0 / Math.Max(1, p.Total);
            });

            var res = await Task.Run(() =>
            {
                using var wad = ReadOnlyWadArchive.Open(wadSummary.FullPath);
                return ExtractionEngine.ExtractWadEntries(wad, items, _names, opts, progress, _opCts!.Token);
            }, _opCts!.Token);

            AppendLog($"提取完成：成功 {res.WrittenFiles}，跳过 {res.SkippedEntries}，失败 {res.FailedEntries}");
            _shell.ShowToast("WAD 提取完成", $"已写入 {res.WrittenFiles} 个文件至 {opts.OutputDirectory}");
        });
    }

    [RelayCommand]
    private async Task SaveCloudPresetAsync()
    {
        if (!_shell.AuthService.IsSignedIn)
        {
            _shell.ShowToast("需要登录 Holos", "请点击右上角个人中心登录 Holos 账号再保存云端预设");
            return;
        }
        var ok = await _shell.ApiClient.PutPresetAsync(
            "preset_" + DateTime.UtcNow.ToString("yyyyMMddHHmmss"),
            PresetName,
            new
            {
                ExportConvertTextures,
                ExportConvertBin,
                ExportModelsGlb,
                VoiceExportFormat = VoiceExportFormat.ToString(),
                SelectedWhisperModel
            });
        _shell.ShowToast(ok ? "云端预设已保存" : "保存失败", PresetName);
        if (ok) await LoadCloudPresetsAsync();
    }

    [RelayCommand]
    private async Task LoadCloudPresetsAsync()
    {
        var items = await _shell.ApiClient.ListPresetsAsync();
        Application.Current.Dispatcher.Invoke(() =>
        {
            CloudPresets.Clear();
            foreach (var p in items) CloudPresets.Add(p);
        });
    }

    [RelayCommand]
    private void CancelOperation() => _opCts?.Cancel();

    private void ApplyChampionFilter()
    {
        var q = ChampionSearch.Trim();
        FilteredChampions.Clear();
        foreach (var row in Champions)
        {
            var c = row.Champion;
            if (c is null) continue;
            if (string.IsNullOrEmpty(q) ||
                c.Alias.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrEmpty(c.ChineseName) && c.ChineseName.Contains(q, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrEmpty(c.ChineseTitle) && c.ChineseTitle.Contains(q, StringComparison.OrdinalIgnoreCase)))
            {
                FilteredChampions.Add(row);
            }
        }
    }

    private void ApplyCompanionFilter()
    {
        var q = CompanionSearch.Trim();
        FilteredLittleLegends.Clear();
        foreach (var row in LittleLegends)
        {
            var ll = row.LittleLegend;
            if (ll is null) continue;
            if (string.IsNullOrEmpty(q) ||
                ll.SpeciesKey.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                ll.EnglishName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                ll.ChineseSpeciesName.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                FilteredLittleLegends.Add(row);
            }
        }
    }

    private void ApplyVoiceFilter()
    {
        var q = VoiceSearchText.Trim();
        var grp = SelectedSemanticGroup;
        FilteredVoiceLines.Clear();
        foreach (var v in _allVoiceLines)
        {
            if (grp != "全部" && !string.Equals(v.SemanticGroup, grp, StringComparison.OrdinalIgnoreCase)) continue;
            if (!string.IsNullOrEmpty(q) &&
                !v.PrimaryEventName.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !v.WemId.ToString().Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !v.Note.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !v.Transcript.Contains(q, StringComparison.OrdinalIgnoreCase))
                continue;
            FilteredVoiceLines.Add(v);
        }
    }

    private void ApplyEncyclopediaFilter()
    {
        var q = EncyclopediaSearch.Trim();
        FilteredEncyclopediaItems.Clear();
        int cap = 0;
        foreach (var row in _allEncyclopediaRows)
        {
            if (!string.IsNullOrEmpty(q) &&
                !row.Name.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !row.Id.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !row.SubTitle.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !row.Description.Contains(q, StringComparison.OrdinalIgnoreCase))
                continue;
            FilteredEncyclopediaItems.Add(row);
            if (++cap >= 2000) break;
        }
    }

    private void RefreshWadFilterView()
    {
        var q = WadSearchText.Trim();
        Wads.Clear();
        foreach (var w in _allWads)
        {
            if (string.IsNullOrEmpty(q) || w.DisplayLabel.Contains(q, StringComparison.OrdinalIgnoreCase))
                Wads.Add(w);
        }
    }

    private void ApplyWadEntryFilter()
    {
        var q = EntrySearchText.Trim();
        var ext = EntryExtensionFilter;
        FilteredWadEntries.Clear();
        int cap = 0;
        foreach (var e in _currentWadAllEntries)
        {
            if (ext != "全部" && !string.Equals(e.Extension, ext, StringComparison.OrdinalIgnoreCase)) continue;
            var label = e.Path ?? PathHashing.ToHex(e.Hash);
            if (!string.IsNullOrEmpty(q) && !label.Contains(q, StringComparison.OrdinalIgnoreCase)) continue;
            FilteredWadEntries.Add(new WadEntryRow(e, label, string.IsNullOrEmpty(e.Extension) ? "-" : e.Extension, WadSummaryItem.FormatBytes(e.UncompressedSize), e.Category));
            if (++cap >= 2000) break;
        }
    }

    private static int AnimationPriorityScore(string path, string? entityAlias = null)
    {
        var c = StripAnimPrefixes(Path.GetFileNameWithoutExtension(path), entityAlias).ToLowerInvariant();
        bool isTransitionOrDeath = c.Contains("death", StringComparison.Ordinal) ||
                                   c.Contains("toidle", StringComparison.Ordinal) ||
                                   c.Contains("to_idle", StringComparison.Ordinal) ||
                                   c.Contains("idlein", StringComparison.Ordinal) ||
                                   c.Contains("idleout", StringComparison.Ordinal) ||
                                   c.StartsWith("to_", StringComparison.Ordinal);

        if (c.Contains("death", StringComparison.Ordinal)) return 70;
        if (c is "idle" or "idle1" or "idle01" or "idle_01" or "idle_base" or "idle1_base") return 0;
        if (c.StartsWith("idle", StringComparison.Ordinal) && !isTransitionOrDeath) return 1;
        if (c.Contains("_idle", StringComparison.Ordinal) && !isTransitionOrDeath &&
            !c.Contains("recall", StringComparison.Ordinal) && !c.Contains("joke", StringComparison.Ordinal) &&
            !c.Contains("dance", StringComparison.Ordinal) && !c.Contains("taunt", StringComparison.Ordinal) &&
            !c.Contains("laugh", StringComparison.Ordinal) && !c.Contains("respawn", StringComparison.Ordinal))
            return 2;
        if (c.Contains("idle", StringComparison.Ordinal) && isTransitionOrDeath) return 15;
        if (c.StartsWith("run", StringComparison.Ordinal) || c.Contains("_run", StringComparison.Ordinal)) return 20;
        if (c.StartsWith("attack", StringComparison.Ordinal) || c.Contains("attack", StringComparison.Ordinal)) return 30;
        if (c.StartsWith("spell", StringComparison.Ordinal) || c.Contains("spell", StringComparison.Ordinal)) return 40;
        if (c.Contains("recall", StringComparison.Ordinal) || c.Contains("dance", StringComparison.Ordinal)) return 50;
        if (c.Contains("laugh", StringComparison.Ordinal) || c.Contains("joke", StringComparison.Ordinal) || c.Contains("taunt", StringComparison.Ordinal)) return 60;
        return 80;
    }

    private static string FormatAnimDisplayName(string path, string? entityAlias = null) =>
        StripAnimPrefixes(Path.GetFileNameWithoutExtension(path), entityAlias);

    private static string StripAnimPrefixes(string fileName, string? entityAlias)
    {
        var s = fileName.Trim();
        if (!string.IsNullOrWhiteSpace(entityAlias))
        {
            if (s.StartsWith(entityAlias + "_", StringComparison.OrdinalIgnoreCase))
            {
                s = s[(entityAlias.Length + 1)..];
            }
            else if (entityAlias.StartsWith("pet", StringComparison.OrdinalIgnoreCase) && entityAlias.Length > 4)
            {
                var noPet = entityAlias[3..];
                if (s.StartsWith(noPet + "_", StringComparison.OrdinalIgnoreCase))
                    s = s[(noPet.Length + 1)..];
            }
        }

        for (int pass = 0; pass < 3; pass++)
        {
            var l = s.ToLowerInvariant();
            if (l.StartsWith("base_", StringComparison.Ordinal)) { s = s[5..]; continue; }
            if (l.StartsWith("main_", StringComparison.Ordinal)) { s = s[5..]; continue; }
            if (l.StartsWith("classic_", StringComparison.Ordinal)) { s = s[8..]; continue; }
            if (l.StartsWith("skin", StringComparison.Ordinal) || l.StartsWith("tier", StringComparison.Ordinal))
            {
                int under = l.IndexOf('_');
                if (under is > 4 and <= 8 && int.TryParse(l[4..under], out _))
                {
                    s = s[(under + 1)..];
                    continue;
                }
            }
            break;
        }
        return s;
    }

    private async Task RunBusyAsync(string initialMessage, Func<Task> action)
    {
        if (IsBusy) return;
        _opCts?.Dispose();
        _opCts = new CancellationTokenSource();
        IsBusy = true;
        BusyMessage = initialMessage;
        ProgressPercent = 0;
        _shell.NotifyStatus(initialMessage);
        try
        {
            await action();
        }
        catch (OperationCanceledException)
        {
            AppendLog("操作已取消");
        }
        catch (Exception ex)
        {
            AppendLog($"错误: {ex.Message}");
            _shell.ShowToast("操作未完成", ex.Message);
        }
        finally
        {
            IsBusy = false;
            BusyMessage = "";
            ProgressPercent = 0;
            _shell.NotifyStatus("就绪");
        }
    }

    private void AppendLog(string msg)
    {
        var line = $"[{DateTime.Now:HH:mm:ss}] {msg}";
        Application.Current.Dispatcher.BeginInvoke(() =>
        {
            ExportLogs.Insert(0, line);
            while (ExportLogs.Count > 300) ExportLogs.RemoveAt(ExportLogs.Count - 1);
        });
    }

    private static BitmapSource CreateBitmap(DecodedTexture tex)
    {
        var bgra = new byte[tex.Rgba.Length];
        for (int i = 0; i < tex.Rgba.Length; i += 4)
        {
            bgra[i] = tex.Rgba[i + 2];
            bgra[i + 1] = tex.Rgba[i + 1];
            bgra[i + 2] = tex.Rgba[i];
            bgra[i + 3] = tex.Rgba[i + 3];
        }
        var bmp = BitmapSource.Create(tex.Width, tex.Height, 96, 96, PixelFormats.Bgra32, null, bgra, tex.Stride);
        bmp.Freeze();
        return bmp;
    }

    private async Task QueueEntityAvatarsAsync(IReadOnlyList<CatalogEntityRowVm> rows)
    {
        await Task.Run(() =>
        {
            using var wadCache = new DictionaryWadPool();
            foreach (var row in rows)
            {
                if (row.AvatarImage is not null) continue;
                ImageSource? bmp = null;

                if (row.Champion is { } c)
                {
                    var assetPath = c.SquarePortraitAssetPath ?? (c.ChampionId > 0 ? $"/lol-game-data/assets/v1/champion-icons/{c.ChampionId}.png" : null);
                    if (!string.IsNullOrWhiteSpace(assetPath) && _clientData is { HasData: true })
                    {
                        if (_thumbCache.TryGetValue(assetPath, out var cached))
                            bmp = cached;
                        else
                        {
                            var bytes = _clientData.TryReadGameDataAsset(assetPath, out _);
                            if (bytes is { Length: > 0 })
                            {
                                bmp = DecodeThumbBitmap(bytes, Path.GetExtension(assetPath), 84);
                                if (bmp is not null) _thumbCache[assetPath] = bmp;
                            }
                        }
                    }
                    if (bmp is null && File.Exists(c.BaseWadPath))
                        bmp = TryLoadWadFallbackAvatar(wadCache.Get(c.BaseWadPath), $"assets/characters/{c.Alias.ToLowerInvariant()}/hud/{c.Alias.ToLowerInvariant()}_circle.tex");
                }
                else if (row.LittleLegend is { } ll)
                {
                    if (!string.IsNullOrWhiteSpace(ll.IconAssetPath) && _clientData is { HasData: true })
                    {
                        if (_thumbCache.TryGetValue(ll.IconAssetPath, out var cached))
                            bmp = cached;
                        else
                        {
                            var bytes = _clientData.TryReadGameDataAsset(ll.IconAssetPath, out _);
                            if (bytes is { Length: > 0 })
                            {
                                bmp = DecodeThumbBitmap(bytes, Path.GetExtension(ll.IconAssetPath), 84);
                                if (bmp is not null) _thumbCache[ll.IconAssetPath] = bmp;
                            }
                        }
                    }
                    if (bmp is null && !string.IsNullOrWhiteSpace(ll.IconWadPath) && File.Exists(ll.CompanionsWadPath))
                        bmp = TryLoadWadFallbackAvatar(wadCache.Get(ll.CompanionsWadPath), ll.IconWadPath);
                }

                if (bmp is not null)
                    Application.Current.Dispatcher.BeginInvoke(() => row.AvatarImage = bmp);
            }
        });
    }

    private async Task QueueSkinAvatarsAsync(IReadOnlyList<SkinNodeRowVm> rows, string wadPath)
    {
        await Task.Run(() =>
        {
            ReadOnlyWadArchive? wad = null;
            try
            {
                foreach (var row in rows)
                {
                    if (row.AvatarImage is not null) continue;
                    ImageSource? bmp = null;

                    if (!string.IsNullOrWhiteSpace(row.Node.IconAssetPath) && _clientData is { HasData: true })
                    {
                        var cacheKey = $"{row.Node.IconAssetPath}#skin84";
                        if (_thumbCache.TryGetValue(cacheKey, out var cached))
                        {
                            bmp = cached;
                        }
                        else
                        {
                            var bytes = _clientData.TryReadGameDataAsset(row.Node.IconAssetPath, out _);
                            if (bytes is { Length: > 0 })
                            {
                                bmp = DecodeThumbBitmap(bytes, Path.GetExtension(row.Node.IconAssetPath), 84);
                                if (bmp is not null) _thumbCache[cacheKey] = bmp;
                            }
                        }
                    }

                    if (bmp is null && !string.IsNullOrWhiteSpace(row.Node.IconWadPath) && File.Exists(wadPath))
                    {
                        wad ??= ReadOnlyWadArchive.Open(wadPath);
                        bmp = TryLoadWadFallbackAvatar(wad, row.Node.IconWadPath);
                    }

                    if (bmp is not null)
                        Application.Current.Dispatcher.BeginInvoke(() => row.AvatarImage = bmp);
                }
            }
            finally
            {
                wad?.Dispose();
            }
        });
    }

    private static ImageSource? TryLoadWadFallbackAvatar(ReadOnlyWadArchive? wad, string? path)
    {
        if (wad is null || string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            if (!wad.TryGetBytesByPathOrHash(path, out var raw) || raw.Length == 0) return null;
            var ext = GuessTexExt(path, raw);
            if (ext is "tex" or "dds" or "tga")
                return CreateBitmap(TextureService.Decode(raw, ext));
            return LoadStandardBitmap(raw, 84);
        }
        catch
        {
            return null;
        }
    }

    private static ImageSource? DecodeThumbBitmap(byte[] bytes, string extWithDot, int decodeWidth)
    {
        try
        {
            var ext = extWithDot.TrimStart('.').ToLowerInvariant();
            if (ext is "tex" or "dds" or "tga")
                return CreateBitmap(TextureService.Decode(bytes, ext));
            return LoadStandardBitmap(bytes, decodeWidth);
        }
        catch
        {
            return null;
        }
    }

    private sealed class DictionaryWadPool : IDisposable
    {
        private readonly Dictionary<string, ReadOnlyWadArchive> _map = new(StringComparer.OrdinalIgnoreCase);
        public ReadOnlyWadArchive? Get(string path)
        {
            if (_map.TryGetValue(path, out var w)) return w;
            if (!File.Exists(path)) return null;
            w = ReadOnlyWadArchive.Open(path);
            _map[path] = w;
            return w;
        }
        public void Dispose()
        {
            foreach (var w in _map.Values) w.Dispose();
            _map.Clear();
        }
    }

    private static BitmapImage LoadStandardBitmap(byte[] bytes, int decodePixelWidth = 0)
    {
        var bmp = new BitmapImage();
        using var ms = new MemoryStream(bytes);
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        if (decodePixelWidth > 0)
            bmp.DecodePixelWidth = decodePixelWidth;
        bmp.StreamSource = ms;
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }

    private static bool LooksLikeText(byte[] bytes)
    {
        int len = Math.Min(bytes.Length, 1024);
        if (len == 0) return true;
        int bad = 0;
        for (int i = 0; i < len; i++)
        {
            byte b = bytes[i];
            if (b == 0) return false;
            if (b < 0x09 || (b is > 0x0D and < 0x20)) bad++;
        }
        return bad < len / 20;
    }

    private static string FormatHexDump(byte[] bytes, int maxBytes)
    {
        int count = Math.Min(bytes.Length, maxBytes);
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < count; i += 16)
        {
            sb.Append($"{i:X8}  ");
            for (int j = 0; j < 16; j++)
                sb.Append(i + j < count ? $"{bytes[i + j]:X2} " : "   ");
            sb.Append(" ");
            for (int j = 0; j < 16 && i + j < count; j++)
            {
                byte b = bytes[i + j];
                sb.Append(b is >= 32 and < 127 ? (char)b : '.');
            }
            sb.AppendLine();
        }
        return sb.ToString();
    }

    public void Dispose()
    {
        _shell.AuthService.AuthStateChanged -= _authChangedHandler;
        StopAudio();
        _clientData?.Dispose();
        _champDetailCts?.Cancel();
        _champDetailCts?.Dispose();
        _thumbCts?.Cancel();
        _thumbCts?.Dispose();
        _thumbGate.Dispose();
        _opCts?.Cancel();
        _opCts?.Dispose();
        _whisper.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }
}
