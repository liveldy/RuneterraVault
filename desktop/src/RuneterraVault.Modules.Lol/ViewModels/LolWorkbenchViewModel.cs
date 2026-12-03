using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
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

namespace RuneterraVault.Modules.Lol.ViewModels;

public sealed partial class LolWorkbenchViewModel : ObservableObject, IDisposable
{
    private readonly VaultShellContext _shell;
    private readonly HashTableService _hashService;
    private readonly FasterWhisperService _whisper;
    private NameTable _names = NameTable.Empty;
    private IWavePlayer? _waveOut;
    private AudioFileReader? _audioReader;
    private CancellationTokenSource? _opCts;
    private readonly List<WadEntryItem> _currentWadAllEntries = new();
    private readonly List<VoiceLineRowVm> _allVoiceLines = new();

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
    }

    public event Action<DecodedModel?, DecodedTexture?>? PreviewModelUpdated;

    // Navigation inside LoL module (0: Catalog, 1: Voice & Whisper, 2: WAD Explorer, 3: Batch Export)
    [ObservableProperty] private int _activeTabIndex;

    // Common Source & Hash State
    [ObservableProperty] private string _gameDataPath;
    [ObservableProperty] private bool _includeClientPlugins;
    [ObservableProperty] private string _hashStatus = "未加载哈希表";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _busyMessage = "";
    [ObservableProperty] private double _progressPercent;

    // Champion Catalog
    public ObservableCollection<ChampionCatalogItem> Champions { get; } = new();
    public ObservableCollection<ChampionCatalogItem> FilteredChampions { get; } = new();
    public ObservableCollection<ChampionSkinNode> SelectedChampionSkins { get; } = new();
    [ObservableProperty] private string _championSearch = "";
    [ObservableProperty] private ChampionCatalogItem? _selectedChampion;
    [ObservableProperty] private ChampionSkinNode? _selectedSkin;
    [ObservableProperty] private ImageSource? _catalogSkinTexture;
    [ObservableProperty] private string _catalogSkinSummary = "";
    [ObservableProperty] private string _catalogBinText = "";

    // Voice & Whisper Studio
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
        { "全部", "tex", "dds", "skn", "skl", "bin", "bnk", "wpk", "json", "txt" };

    // Batch Export & Presets
    [ObservableProperty] private string _exportOutputDir;
    [ObservableProperty] private bool _exportConvertTextures = true;
    [ObservableProperty] private bool _exportConvertBin = true;
    [ObservableProperty] private bool _exportModelsGlb = true;
    [ObservableProperty] private bool _exportOverwrite = true;
    [ObservableProperty] private string _presetName = "英雄全量提取";
    public ObservableCollection<string> ExportLogs { get; } = new();
    public ObservableCollection<RemotePresetRecord> CloudPresets { get; } = new();

    public async Task InitializeAsync()
    {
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

    partial void OnChampionSearchChanged(string value) => ApplyChampionFilter();
    partial void OnVoiceSearchTextChanged(string value) => ApplyVoiceFilter();
    partial void OnSelectedSemanticGroupChanged(string value) => ApplyVoiceFilter();
    partial void OnWadSearchTextChanged(string value) => RefreshWadFilterView();
    partial void OnEntrySearchTextChanged(string value) => ApplyWadEntryFilter();
    partial void OnEntryExtensionFilterChanged(string value) => ApplyWadEntryFilter();

    partial void OnSelectedChampionChanged(ChampionCatalogItem? value)
    {
        if (value is null) return;
        _ = LoadChampionDetailsAsync(value);
    }

    partial void OnSelectedSkinChanged(ChampionSkinNode? value)
    {
        if (value is null || SelectedChampion is null) return;
        _ = LoadSkinPreviewAsync(SelectedChampion, value);
    }

    partial void OnSelectedVoiceLocaleChanged(string value)
    {
        if (SelectedChampion is not null && SelectedSkin is not null)
            _ = LoadVoiceMappingAsync(SelectedChampion, SelectedSkin, value);
    }

    partial void OnIncludeSfxInVoiceChanged(bool value)
    {
        if (SelectedChampion is not null && SelectedSkin is not null)
            _ = LoadVoiceMappingAsync(SelectedChampion, SelectedSkin, SelectedVoiceLocale);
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

    [RelayCommand]
    private void BrowseGameData()
    {
        var dlg = new OpenFolderDialog
        {
            Title = "选择英雄联盟 Game\\DATA 或安装根目录",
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

        await RunBusyAsync("正在扫描游戏资源归档...", async () =>
        {
            var champs = await Task.Run(() => ChampionCatalogService.DiscoverChampions(GameDataPath));
            var wads = await Task.Run(() => WadScanner.ScanWads(GameDataPath, IncludeClientPlugins));

            Application.Current.Dispatcher.Invoke(() =>
            {
                Champions.Clear();
                foreach (var c in champs) Champions.Add(c);
                ApplyChampionFilter();

                _allWads.Clear();
                foreach (var w in wads)
                {
                    _allWads.Add(new WadNodeRow(w, w.RelativePath, $"{w.SizeLabel} · {w.EntryCount:N0} 项"));
                }
                RefreshWadFilterView();
                if (Champions.Count > 0 && SelectedChampion is null)
                    SelectedChampion = Champions[0];
            });
            AppendLog($"扫描完成：{champs.Count} 位英雄，{wads.Count} 个 WAD 归档");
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

    private async Task LoadChampionDetailsAsync(ChampionCatalogItem champ)
    {
        try
        {
            var skins = await Task.Run(() => ChampionCatalogService.LoadChampionSkins(champ, _names));
            Application.Current.Dispatcher.Invoke(() =>
            {
                SelectedChampionSkins.Clear();
                foreach (var s in skins) SelectedChampionSkins.Add(s);
                SelectedSkin = skins.FirstOrDefault();
            });
        }
        catch (Exception ex)
        {
            AppendLog($"加载英雄 {champ.Alias} 失败: {ex.Message}");
        }
    }

    private async Task LoadSkinPreviewAsync(ChampionCatalogItem champ, ChampionSkinNode skin)
    {
        await Task.Run(() =>
        {
            try
            {
                using var wad = ReadOnlyWadArchive.Open(champ.BaseWadPath);
                DecodedModel? model = null;
                if (!string.IsNullOrEmpty(skin.SimpleSkinPath) && wad.TryGetBytesByPath(skin.SimpleSkinPath, out var sknBytes))
                {
                    model = ModelService.Decode(sknBytes, "skn");
                }

                DecodedTexture? mainTex = null;
                var candidateTex = skin.TexturePaths.FirstOrDefault(t => !t.Contains("loadscreen", StringComparison.OrdinalIgnoreCase))
                                   ?? skin.TexturePaths.FirstOrDefault();
                if (!string.IsNullOrEmpty(candidateTex) && wad.TryGetBytesByPath(candidateTex, out var texBytes))
                {
                    mainTex = TextureService.Decode(texBytes, Path.GetExtension(candidateTex));
                }

                string binText = "";
                if (wad.TryGetBytesByPath(skin.BinPath, out var binBytes))
                {
                    binText = PropertyBinDocument.Parse(binBytes).ToRitobinText(_names, 1200);
                }

                Application.Current.Dispatcher.Invoke(() =>
                {
                    CatalogSkinSummary = $"{champ.Alias} · {skin.Label} | 模型: {model?.Summary ?? "无"} | 贴图: {skin.TexturePaths.Count} 张 | 音频事件: {skin.EventCount}";
                    CatalogBinText = binText;
                    CatalogSkinTexture = mainTex is not null ? CreateBitmap(mainTex) : null;
                    PreviewModelUpdated?.Invoke(model, mainTex);
                });
            }
            catch (Exception ex)
            {
                AppendLog($"预览皮肤失败: {ex.Message}");
            }
        });

        await LoadVoiceMappingAsync(champ, skin, SelectedVoiceLocale);
    }

    private async Task LoadVoiceMappingAsync(ChampionCatalogItem champ, ChampionSkinNode skin, string locale)
    {
        try
        {
            var report = await Task.Run(() =>
                ChampionCatalogService.MapChampionVoice(champ, skin, locale, _names, IncludeSfxInVoice));

            Application.Current.Dispatcher.Invoke(() =>
            {
                _allVoiceLines.Clear();
                foreach (var line in report.Lines)
                    _allVoiceLines.Add(new VoiceLineRowVm(line));

                VoiceMappingSummary = $"{champ.Alias} · {skin.Label} [{locale}] — 共 {report.TotalWems} 条音频，HIRC+BIN 精准映射 {report.MappedWems} 条 ({report.CoveragePercent:F1}%)";
                ApplyVoiceFilter();
            });
        }
        catch (Exception ex)
        {
            VoiceMappingSummary = $"映射解析失败: {ex.Message}";
            AppendLog($"语音映射失败: {ex.Message}");
        }
    }

    [RelayCommand]
    private async Task ExportCurrentSkinBundleAsync()
    {
        if (SelectedChampion is null || SelectedSkin is null) return;
        var champ = SelectedChampion;
        var skin = SelectedSkin;

        await RunBusyAsync($"正在导出 {champ.Alias} {skin.Label} 资源...", async () =>
        {
            var skinDir = WadScanner.SafeCombineUnderRoot(ExportOutputDir, Path.Combine("Champions", champ.Alias, $"Skin_{skin.SkinIndex}"));
            Directory.CreateDirectory(skinDir);

            await Task.Run(() =>
            {
                using var wad = ReadOnlyWadArchive.Open(champ.BaseWadPath);
                byte[]? mainPng = null;
                foreach (var texPath in skin.TexturePaths)
                {
                    if (!wad.TryGetBytesByPath(texPath, out var tBytes)) continue;
                    var decoded = TextureService.Decode(tBytes, Path.GetExtension(texPath));
                    var pngBytes = PngWriter.EncodeRgbaToPngBytes(decoded.Width, decoded.Height, decoded.Rgba);
                    if (mainPng is null && !texPath.Contains("loadscreen", StringComparison.OrdinalIgnoreCase))
                        mainPng = pngBytes;
                    var outFile = Path.Combine(skinDir, Path.GetFileNameWithoutExtension(texPath) + ".png");
                    File.WriteAllBytes(outFile, pngBytes);
                }

                if (!string.IsNullOrEmpty(skin.SimpleSkinPath) && wad.TryGetBytesByPath(skin.SimpleSkinPath, out var sknBytes))
                {
                    var model = ModelService.Decode(sknBytes, "skn");
                    ModelService.ExportGlb(model, Path.Combine(skinDir, $"{champ.Alias}_skin{skin.SkinIndex}.glb"), mainPng);
                    ModelService.ExportObj(model, Path.Combine(skinDir, $"{champ.Alias}_skin{skin.SkinIndex}.obj"));
                }

                if (wad.TryGetBytesByPath(skin.BinPath, out var binBytes))
                {
                    var txt = PropertyBinDocument.Parse(binBytes).ToRitobinText(_names);
                    File.WriteAllText(Path.Combine(skinDir, $"skin{skin.SkinIndex}.py"), txt);
                }
            });

            AppendLog($"导出皮肤包完成: {skinDir}");
            _shell.ShowToast("皮肤资源导出成功", skinDir);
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
        await RunTranscriptionBatchAsync(targets);
    }

    [RelayCommand]
    private async Task TranscribeAllFilteredAsync()
    {
        var targets = FilteredVoiceLines.ToList();
        if (targets.Count == 0) return;
        await RunTranscriptionBatchAsync(targets);
    }

    private async Task RunTranscriptionBatchAsync(IReadOnlyList<VoiceLineRowVm> targets)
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

            foreach (var row in targets)
            {
                _opCts!.Token.ThrowIfCancellationRequested();
                done++;
                BusyMessage = $"[{done}/{targets.Count}] 转写 {row.PrimaryEventName}...";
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
                    Application.Current.Dispatcher.Invoke(() =>
                    {
                        row.Transcript = string.IsNullOrWhiteSpace(res.Text) ? "(无语音内容)" : res.Text;
                        row.DetectedLanguage = res.Language;
                        row.TranscriptStatus = $"完成 ({res.Duration:F1}s)";
                    });
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Application.Current.Dispatcher.Invoke(() => row.TranscriptStatus = "失败: " + ex.Message);
                }
            }
            AppendLog($"faster-whisper 批量转写完成：{done} 条");
        });
    }

    [RelayCommand]
    private async Task ExportVoiceLinesAsync()
    {
        var targets = FilteredVoiceLines.Where(v => v.IsSelectedForBatch).ToList();
        if (targets.Count == 0) targets = FilteredVoiceLines.ToList();
        if (targets.Count == 0) return;

        await RunBusyAsync($"正在导出 {targets.Count} 条语音及字幕...", async () =>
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

                    if (!string.IsNullOrWhiteSpace(row.Transcript) && row.Transcript != "(无语音内容)")
                    {
                        File.WriteAllText(baseNoExt + ".txt", row.Transcript + Environment.NewLine);
                    }

                    manifest.Add(new
                    {
                        wemId = row.WemId,
                        group = row.SemanticGroup,
                        events = row.Model.EventNames,
                        file = Path.GetRelativePath(outRoot, exportedPath),
                        transcript = row.Transcript
                    });
                }
                File.WriteAllText(Path.Combine(outRoot, "voice_manifest.json"),
                    JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
            }, _opCts!.Token);

            AppendLog($"语音导出完成：{targets.Count} 条 -> {outRoot}");
            _shell.ShowToast("语音导出成功", outRoot);
        });
    }

    [RelayCommand]
    private async Task SyncTranscriptsToCloudAsync()
    {
        if (!_shell.AuthService.IsSignedIn)
        {
            _shell.ShowToast("需要登录 Holos", "请先点击右上角登录 Holos 账号以同步转写台词至云端。");
            return;
        }
        var items = _allVoiceLines.Where(x => !string.IsNullOrWhiteSpace(x.Transcript) && x.Transcript != "(无语音内容)").ToList();
        if (items.Count == 0)
        {
            _shell.ShowToast("无转写内容", "请先使用 faster-whisper 转写至少一条语音。");
            return;
        }

        await RunBusyAsync($"正在上传 {items.Count} 条转写台词至服务器...", async () =>
        {
            int ok = 0;
            foreach (var row in items)
            {
                var rec = new RemoteTranscriptRecord
                {
                    Id = $"{row.Model.Champion}_{row.Model.Locale}_{row.WemId}",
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
                if (await _shell.ApiClient.PutTranscriptAsync(rec, _opCts!.Token)) ok++;
            }
            _shell.ShowToast("云端同步完成", $"成功同步 {ok}/{items.Count} 条台词");
        });
    }

    [RelayCommand]
    private async Task PullCloudTranscriptsAsync()
    {
        if (SelectedChampion is null) return;
        var items = await _shell.ApiClient.SearchPublicTranscriptsAsync(SelectedChampion.Alias, SelectedVoiceLocale);
        if (items.Count == 0)
        {
            _shell.ShowToast("云端暂无匹配台词", $"{SelectedChampion.Alias} [{SelectedVoiceLocale}]");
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
                filled++;
            }
        }
        _shell.ShowToast("云端台词匹配完成", $"已回填 {filled} 条台词");
    }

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
                var bmp = new BitmapImage();
                using var ms = new MemoryStream(bytes);
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = ms;
                bmp.EndInit();
                bmp.Freeze();
                WadPreviewImage = bmp;
                ShowWadImagePreview = true;
                ShowWadModelPreview = false;
                ShowWadTextPreview = false;
            }
            else if (ext is "skn" or "scb" or "sco")
            {
                var model = await Task.Run(() => ModelService.Decode(bytes, ext));
                PreviewModelUpdated?.Invoke(model, null);
                ShowWadImagePreview = false;
                ShowWadModelPreview = true;
                ShowWadTextPreview = false;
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
            _shell.ShowToast("需要登录 Holos", "请先登录 Holos 账号再保存云端预设");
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
        foreach (var c in Champions)
        {
            if (string.IsNullOrEmpty(q) || c.Alias.Contains(q, StringComparison.OrdinalIgnoreCase))
                FilteredChampions.Add(c);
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
                !v.Transcript.Contains(q, StringComparison.OrdinalIgnoreCase))
                continue;
            FilteredVoiceLines.Add(v);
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
        StopAudio();
        _opCts?.Cancel();
        _opCts?.Dispose();
        _whisper.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }
}
