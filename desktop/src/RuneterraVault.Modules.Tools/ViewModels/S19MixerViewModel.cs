using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RuneterraVault.Core.Modular;
using RuneterraVault.Core.Services;
using RuneterraVault.Modules.Tools.Controls;
using RuneterraVault.Modules.Tools.Services;

namespace RuneterraVault.Modules.Tools.ViewModels;

public sealed partial class MixerTraitPillVm : ObservableObject
{
    public MixerBandSummary Model { get; }
    public MixerTraitPillVm(MixerBandSummary model) => Model = model;

    public string BandKey => Model.BandKey;
    public string NameZh => Model.TraitNameZh;
    public string GenreZh => Model.GenreZh;
    public string AccentHex => Model.AccentHex;
    public string TierSteps => Model.TierSteps;

    [ObservableProperty] private bool _isActivated;
    [ObservableProperty] private BitmapSource? _icon;

    public Task LoadIconAsync(ToolsImageCache cache) => Task.Run(async () =>
    {
        var bmp = await cache.GetBitmapAsync(Model.TraitIconUrl, 48).ConfigureAwait(false);
        if (bmp is not null)
            await Application.Current.Dispatcher.InvokeAsync(() => Icon = bmp);
    });
}

public sealed partial class MixerTrackRowVm : ObservableObject
{
    private readonly Action<MixerTrackRowVm> _onActiveChanged;
    private readonly Action<MixerTrackRowVm> _onMixParamChanged;
    public MixerUnitTrackDto Model { get; }
    public IReadOnlyList<RollNoteEvent> Events { get; }

    public MixerTrackRowVm(
        MixerUnitTrackDto model,
        Action<MixerTrackRowVm> onActiveChanged,
        Action<MixerTrackRowVm> onMixParamChanged)
    {
        Model = model;
        _onActiveChanged = onActiveChanged;
        _onMixParamChanged = onMixParamChanged;
        _isActive = model.DefaultActive;
        Events = S19NotePatternBuilder.BuildPattern(model.Id, model.BandKey, model.PitchMode, 32);
    }

    public string Id => Model.Id;
    public string ChampionName => Model.ChampionName;
    public string BandKey => Model.BandKey;
    public string TraitNameZh => Model.TraitNameZh;
    public string LayerLabelZh => Model.LayerLabelZh;
    public string InstrumentZh => Model.InstrumentZh;
    public string AccentHex => Model.AccentHex;
    public string PitchMode => Model.PitchMode;

    [ObservableProperty] private string _tierBadge = "铜";
    [ObservableProperty] private bool _isActive;
    [ObservableProperty] private bool _isMuted;
    [ObservableProperty] private double _volume = 0.90;
    [ObservableProperty] private string _stemStatusText = "就绪";
    [ObservableProperty] private BitmapSource? _championIcon;
    [ObservableProperty] private BitmapSource? _traitIcon;

    partial void OnIsActiveChanged(bool value) => _onActiveChanged(this);
    partial void OnIsMutedChanged(bool value) => _onMixParamChanged(this);
    partial void OnVolumeChanged(double value) => _onMixParamChanged(this);

    public StemVariantDto? ResolveStem(string act, string phase, string tier)
    {
        if (Model.Stems.Count == 0) return null;
        return Model.Stems.FirstOrDefault(s =>
                   string.Equals(s.Act, act, StringComparison.OrdinalIgnoreCase) &&
                   string.Equals(s.Phase, phase, StringComparison.OrdinalIgnoreCase) &&
                   string.Equals(s.Tier, tier, StringComparison.OrdinalIgnoreCase))
               ?? Model.Stems.FirstOrDefault(s =>
                   string.Equals(s.Act, act, StringComparison.OrdinalIgnoreCase) &&
                   string.Equals(s.Phase, phase, StringComparison.OrdinalIgnoreCase))
               ?? Model.Stems.FirstOrDefault(s =>
                   string.Equals(s.Act, act, StringComparison.OrdinalIgnoreCase) &&
                   string.Equals(s.Tier, tier, StringComparison.OrdinalIgnoreCase))
               ?? Model.Stems.FirstOrDefault(s =>
                   string.Equals(s.Act, act, StringComparison.OrdinalIgnoreCase))
               ?? Model.Stems.FirstOrDefault(s =>
                   string.Equals(s.Phase, phase, StringComparison.OrdinalIgnoreCase))
               ?? Model.Stems[0];
    }

    public Task LoadIconsAsync(ToolsImageCache cache) => Task.Run(async () =>
    {
        var t1 = cache.GetBitmapAsync(Model.ChampionIcon, 96);
        var t2 = cache.GetBitmapAsync(Model.TraitIconUrl, 36);
        await Task.WhenAll(t1, t2).ConfigureAwait(false);
        await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            if (t1.Result is not null) ChampionIcon = t1.Result;
            if (t2.Result is not null) TraitIcon = t2.Result;
        });
    });

    [RelayCommand]
    private void ToggleActive() => IsActive = !IsActive;

    [RelayCommand]
    private void ToggleMute() => IsMuted = !IsMuted;
}

public sealed partial class S19MixerViewModel : ObservableObject, IDisposable
{
    private readonly VaultShellContext _shell;
    private readonly ToolsImageCache _imgCache;
    private readonly S19AudioMixerEngine _engine = new();
    private readonly DispatcherTimer _uiClock;
    private readonly Dictionary<string, string> _cachedStemPaths = new(StringComparer.OrdinalIgnoreCase);

    private CancellationTokenSource? _syncCts;
    private MixerCatalogResponse? _catalog;
    private bool _initialized;
    private bool _suppressMixSync;
    private bool _isDisposed;
    private int _lastFormattedSecond = -1;
    public bool IsScrubbing { get; set; }

    public S19MixerViewModel(VaultShellContext shell, ToolsImageCache imgCache)
    {
        _shell = shell;
        _imgCache = imgCache;
        TierBadge = "铜";
        _uiClock = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(33)
        };
        _uiClock.Tick += (_, _) => TickTimeline();
    }

    public ObservableCollection<MixerPresetDto> Presets { get; } = new();
    public ObservableCollection<MixerTraitPillVm> TraitPills { get; } = new();
    public ObservableCollection<MixerTrackRowVm> AllTracks { get; } = new();
    public ObservableCollection<MixerTrackRowVm> VisibleTracks { get; } = new();

    [ObservableProperty] private IReadOnlyList<RollLaneDisplayModel> _rollLanes = Array.Empty<RollLaneDisplayModel>();
    [ObservableProperty] private MixerPresetDto? _selectedPreset;
    [ObservableProperty] private string _selectedAct = "Act1";
    [ObservableProperty] private string _selectedPhase = "Battle";
    [ObservableProperty] private string _selectedTier = "Bronze";
    [ObservableProperty] private string _tierBadge = "铜";
    [ObservableProperty] private int _currentBpm = 94;
    [ObservableProperty] private string _musicalKey = "A minor";
    [ObservableProperty] private double _loopSeconds = 81.702;
    [ObservableProperty] private double _positionSeconds;
    [ObservableProperty] private string _timeDisplay = "00:00 / 01:21";
    [ObservableProperty] private double _masterVolume = 0.85;
    [ObservableProperty] private bool _isPlaying;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _showOnlyActiveTracks = true;
    [ObservableProperty] private string _statusBanner = "正在初始化云顶之弈 S19「棱彩音乐盛典」多轨音源...";

    public bool IsAct1 => SelectedAct == "Act1";
    public bool IsAct2 => SelectedAct == "Act2";
    public bool IsBattlePhase => SelectedPhase == "Battle";
    public bool IsPrepPhase => SelectedPhase == "Prep";
    public bool IsBronzeTier => SelectedTier == "Bronze";
    public bool IsSilverTier => SelectedTier == "Silver";
    public bool IsGoldTier => SelectedTier == "Gold";
    public bool IsDarkTheme => !string.Equals(_shell.Settings.Current.Theme, "Light", StringComparison.OrdinalIgnoreCase);

    public string PlayButtonLabel => IsPlaying ? "暂停混音" : "启用播放";

    partial void OnIsPlayingChanged(bool value) => OnPropertyChanged(nameof(PlayButtonLabel));

    partial void OnMasterVolumeChanged(double value) => _engine.MasterVolume = (float)value;

    partial void OnShowOnlyActiveTracksChanged(bool value) => RebuildVisibleTracks();

    public void RefreshThemeBindings() => OnPropertyChanged(nameof(IsDarkTheme));

    public Task EnsureInitializedAsync(CancellationToken ct = default) =>
        _initialized ? Task.CompletedTask : PreloadAsync(ct);

    public async Task PreloadAsync(CancellationToken ct = default)
    {
        if (_initialized) return;
        IsBusy = true;
        try
        {
            var cat = await _shell.ApiClient.GetMixerCatalogAsync(false, ct).ConfigureAwait(false);
            if (cat is null || cat.Tracks.Count == 0)
            {
                await Application.Current.Dispatcher.InvokeAsync(() =>
                    StatusBanner = "未能连接服务端音轨目录，请检查网络或服务端状态。");
                return;
            }
            _catalog = cat;

            var bands = cat.Bands.Select(b => new MixerTraitPillVm(b)).ToList();
            var rows = cat.Tracks.Select(t => new MixerTrackRowVm(t, OnTrackActiveChanged, OnTrackMixParamChanged)).ToList();

            await Application.Current.Dispatcher.InvokeAsync(() =>
            {
                _suppressMixSync = true;
                try
                {
                    Presets.Clear();
                    foreach (var p in cat.Presets) Presets.Add(p);

                    TraitPills.Clear();
                    foreach (var b in bands) TraitPills.Add(b);

                    AllTracks.Clear();
                    foreach (var r in rows) AllTracks.Add(r);

                    SelectedPreset = Presets.FirstOrDefault();
                    ApplyDefaultGuofengState();
                }
                finally
                {
                    _suppressMixSync = false;
                }
            });

            _initialized = true;
            await Task.WhenAll(
                bands.Select(b => b.LoadIconAsync(_imgCache))
                    .Concat(VisibleTracks.Select(r => r.LoadIconsAsync(_imgCache)))).ConfigureAwait(false);
            _ = Task.Run(async () =>
            {
                using var sem = new SemaphoreSlim(6, 6);
                await Task.WhenAll(rows.Except(VisibleTracks).Select(async r =>
                {
                    await sem.WaitAsync(ct).ConfigureAwait(false);
                    try { await r.LoadIconsAsync(_imgCache).ConfigureAwait(false); }
                    finally { sem.Release(); }
                })).ConfigureAwait(false);
            }, ct);
            await TriggerSyncAndCacheActiveStemsAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            await Application.Current.Dispatcher.InvokeAsync(() => IsBusy = false);
        }
    }

    private void ApplyDefaultGuofengState()
    {
        foreach (var pill in TraitPills)
            pill.IsActivated = string.Equals(pill.BandKey, "Guofeng", StringComparison.OrdinalIgnoreCase);
        UpdateTierLabels();
        RebuildVisibleTracks();
    }

    [RelayCommand]
    private void ApplyPreset(MixerPresetDto? preset)
    {
        if (preset is null) return;
        _suppressMixSync = true;
        try
        {
            SelectedPreset = preset;
            SelectedAct = preset.Act;
            SelectedPhase = preset.Phase;
            SelectedTier = preset.Tier;
            var activeSet = preset.TrackIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var activeBands = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in AllTracks)
            {
                r.IsActive = activeSet.Contains(r.Id);
                _engine.UpdateTrackMix(r.Id, r.IsActive, r.IsMuted, (float)r.Volume);
                if (r.IsActive) activeBands.Add(r.BandKey);
            }
            foreach (var b in TraitPills)
                b.IsActivated = activeBands.Contains(b.BandKey);

            UpdateActMetaProps();
            UpdateTierLabels();
            RebuildVisibleTracks();
        }
        finally
        {
            _suppressMixSync = false;
        }
        _ = TriggerSyncAndCacheActiveStemsAsync();
    }

    [RelayCommand]
    private void ToggleTraitPill(MixerTraitPillVm? pill)
    {
        if (pill is null) return;
        _suppressMixSync = true;
        try
        {
            pill.IsActivated = !pill.IsActivated;
            foreach (var t in AllTracks.Where(x => string.Equals(x.BandKey, pill.BandKey, StringComparison.OrdinalIgnoreCase)))
            {
                t.IsActive = pill.IsActivated;
                _engine.UpdateTrackMix(t.Id, t.IsActive, t.IsMuted, (float)t.Volume);
            }
            RebuildVisibleTracks();
        }
        finally
        {
            _suppressMixSync = false;
        }
        _ = TriggerSyncAndCacheActiveStemsAsync();
    }

    [RelayCommand]
    private void SetAct(string act)
    {
        if (SelectedAct == act) return;
        SelectedAct = act;
        UpdateActMetaProps();
        _ = TriggerSyncAndCacheActiveStemsAsync();
    }

    [RelayCommand]
    private void SetPhase(string phase)
    {
        if (SelectedPhase == phase) return;
        SelectedPhase = phase;
        OnPropertyChanged(nameof(IsBattlePhase));
        OnPropertyChanged(nameof(IsPrepPhase));
        _ = TriggerSyncAndCacheActiveStemsAsync();
    }

    [RelayCommand]
    private void SetTier(string tier)
    {
        if (SelectedTier == tier) return;
        SelectedTier = tier;
        UpdateTierLabels();
        _ = TriggerSyncAndCacheActiveStemsAsync();
    }

    [RelayCommand]
    private void TogglePlay()
    {
        if (IsPlaying)
        {
            _engine.Pause();
            _uiClock.Stop();
            IsPlaying = false;
            StatusBanner = $"已暂停混音 · {SelectedAct} {CurrentBpm} BPM · 已启用 {VisibleTracks.Count(x => x.IsActive && !x.IsMuted)} 轨";
            return;
        }

        _engine.Play();
        _uiClock.Start();
        IsPlaying = true;
        StatusBanner = $"正在实时混合播放 S19 分轨 · {SelectedAct} ({CurrentBpm} BPM · {MusicalKey})";
        _ = TriggerSyncAndCacheActiveStemsAsync();
    }

    [RelayCommand]
    private void ResetMix()
    {
        _engine.Pause();
        _engine.Seek(0);
        _uiClock.Stop();
        IsPlaying = false;
        _lastFormattedSecond = 0;
        PositionSeconds = 0;
        ApplyPreset(Presets.FirstOrDefault());
        TimeDisplay = $"00:00 / {FormatTime(LoopSeconds)}";
    }

    public void SeekSeconds(double seconds)
    {
        _engine.Seek(seconds);
        PositionSeconds = _engine.CurrentPositionSeconds;
        _lastFormattedSecond = (int)PositionSeconds;
        TimeDisplay = $"{FormatTime(PositionSeconds)} / {FormatTime(LoopSeconds)}";
    }

    private void OnTrackActiveChanged(MixerTrackRowVm row)
    {
        if (_suppressMixSync) return;
        foreach (var b in TraitPills)
            b.IsActivated = AllTracks.Any(t => string.Equals(t.BandKey, b.BandKey, StringComparison.OrdinalIgnoreCase) && t.IsActive);

        _engine.UpdateTrackMix(row.Id, row.IsActive, row.IsMuted, (float)row.Volume);
        RebuildVisibleTracks();
        if (row.IsActive)
            _ = TriggerSyncAndCacheActiveStemsAsync();
    }

    private void OnTrackMixParamChanged(MixerTrackRowVm row)
    {
        // Fast lock-free gain/mute update: NEVER rebuild VisibleTracks or re-sync stems on mute/volume!
        _engine.UpdateTrackMix(row.Id, row.IsActive, row.IsMuted, (float)row.Volume);
        if (!_suppressMixSync)
            RefreshRollLanes();
    }

    private void UpdateActMetaProps()
    {
        OnPropertyChanged(nameof(IsAct1));
        OnPropertyChanged(nameof(IsAct2));
        if (_catalog?.ActMeta.TryGetValue(SelectedAct, out var info) == true)
        {
            CurrentBpm = info.Bpm;
            MusicalKey = info.Key;
            LoopSeconds = info.LoopSeconds;
        }
        else
        {
            CurrentBpm = SelectedAct == "Act2" ? 124 : 94;
            MusicalKey = SelectedAct == "Act2" ? "Bb minor" : "A minor";
            LoopSeconds = SelectedAct == "Act2" ? 61.935 : 81.702;
        }
        _engine.LoopSeconds = LoopSeconds;
        TimeDisplay = $"{FormatTime(PositionSeconds)} / {FormatTime(LoopSeconds)}";
    }

    private void UpdateTierLabels()
    {
        OnPropertyChanged(nameof(IsBronzeTier));
        OnPropertyChanged(nameof(IsSilverTier));
        OnPropertyChanged(nameof(IsGoldTier));
        var badge = SelectedTier switch
        {
            "Bronze" => "铜",
            "Silver" => "银",
            "Gold" => "金",
            _ => "铜"
        };
        TierBadge = badge;
        foreach (var t in AllTracks)
            t.TierBadge = badge;
    }

    private void RebuildVisibleTracks()
    {
        var active = AllTracks.Where(t => t.IsActive).ToList();
        var list = ShowOnlyActiveTracks && active.Count > 0 ? active : AllTracks.ToList();
        VisibleTracks.Clear();
        foreach (var item in list)
        {
            VisibleTracks.Add(item);
            if (item.ChampionIcon is null || item.TraitIcon is null)
                _ = item.LoadIconsAsync(_imgCache);
        }
        RefreshRollLanes();
    }

    private async Task TriggerSyncAndCacheActiveStemsAsync(CancellationToken externalCt = default)
    {
        CancellationTokenSource? newCts = null;
        try
        {
            var prev = Interlocked.Exchange(ref _syncCts, newCts = externalCt.CanBeCanceled
                ? CancellationTokenSource.CreateLinkedTokenSource(externalCt)
                : new CancellationTokenSource());
            try { prev?.Cancel(); } catch { }
            prev?.Dispose();

            var ct = newCts.Token;
            var activeRows = AllTracks.Where(t => t.IsActive).ToList();
            if (activeRows.Count == 0)
            {
                foreach (var t in AllTracks) _engine.UpdateTrackMix(t.Id, false, t.IsMuted, (float)t.Volume);
                return;
            }

            foreach (var t in AllTracks.Where(x => !x.IsActive))
                _engine.UpdateTrackMix(t.Id, false, t.IsMuted, (float)t.Volume);

            var cdnBase = _catalog?.StemBaseUrl;
            var tasks = activeRows.Select(async row =>
            {
                if (ct.IsCancellationRequested) return;
                var variant = row.ResolveStem(SelectedAct, SelectedPhase, SelectedTier);
                if (variant is null)
                {
                    await Application.Current.Dispatcher.InvokeAsync(() => row.StemStatusText = "合成伴奏");
                    return;
                }
                if (!_cachedStemPaths.TryGetValue(variant.File, out var localPath) || !File.Exists(localPath))
                {
                    await Application.Current.Dispatcher.InvokeAsync(() => row.StemStatusText = "加载音轨...");
                    localPath = await _shell.ApiClient.EnsureMixerStemCachedAsync(variant.AudioPath, variant.File, cdnBase, ct).ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(localPath))
                        _cachedStemPaths[variant.File] = localPath;
                }

                if (ct.IsCancellationRequested) return;

                if (!string.IsNullOrWhiteSpace(localPath))
                {
                    _engine.LoopSeconds = variant.LoopSeconds > 1 ? variant.LoopSeconds : LoopSeconds;
                    await _engine.SetTrackStemAsync(row.Id, localPath, _engine.LoopSeconds, row.IsActive, row.IsMuted, (float)row.Volume, ct).ConfigureAwait(false);
                    if (!ct.IsCancellationRequested)
                        await Application.Current.Dispatcher.InvokeAsync(() => row.StemStatusText = $"{variant.Bpm} BPM · 就绪");
                }
                else
                {
                    await Application.Current.Dispatcher.InvokeAsync(() => row.StemStatusText = "离线谱面");
                }
            });

            await Task.WhenAll(tasks).ConfigureAwait(false);
            if (ct.IsCancellationRequested) return;

            await Application.Current.Dispatcher.InvokeAsync(() =>
            {
                var readyCount = activeRows.Count(x => x.StemStatusText.Contains("就绪"));
                if (!IsPlaying)
                    StatusBanner = $"已装配 {activeRows.Count} 轨 S19 音源（{readyCount}/{activeRows.Count} 轨本地实音就绪 · {CurrentBpm} BPM {MusicalKey}）";
            });
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer preset/act/tier selection
        }
    }

    private void TickTimeline()
    {
        if (_isDisposed || IsScrubbing) return;
        double pos = _engine.CurrentPositionSeconds;
        PositionSeconds = pos;
        int sec = (int)pos;
        if (sec != _lastFormattedSecond)
        {
            _lastFormattedSecond = sec;
            TimeDisplay = $"{FormatTime(pos)} / {FormatTime(LoopSeconds)}";
        }
    }

    private void RefreshRollLanes()
    {
        RollLanes = VisibleTracks.Select(t => new RollLaneDisplayModel(
            t.Id,
            t.IsActive,
            t.IsMuted,
            t.AccentHex,
            t.PitchMode,
            0,
            t.Events)).ToList();
    }

    private static string FormatTime(double sec)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, sec));
        return $"{(int)ts.TotalMinutes:D2}:{ts.Seconds:D2}";
    }

    public void Dispose()
    {
        if (_isDisposed) return;
        _isDisposed = true;
        _uiClock.Stop();
        try { _syncCts?.Cancel(); } catch { }
        _syncCts?.Dispose();
        _engine.Dispose();
    }
}
