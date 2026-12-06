using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NAudio.Wave;
using RuneterraVault.Core.Modular;
using RuneterraVault.Core.Services;
using RuneterraVault.Modules.Tools.Services;

namespace RuneterraVault.Modules.Tools.ViewModels;

public sealed partial class QuoteRowVm : ObservableObject
{
    public QuoteRowVm(ChampionQuoteDto dto)
    {
        Dto = dto;
    }

    public ChampionQuoteDto Dto { get; }
    public string Id => Dto.Id;
    public string ChampionId => Dto.ChampionId;
    public string ChampionAlias => Dto.ChampionAlias;
    public string ChampionName => Dto.ChampionName;
    public string Category => string.IsNullOrWhiteSpace(Dto.Category) ? "选人语音" : Dto.Category;
    public string Text => Dto.Text;
    public string AudioKind => string.IsNullOrWhiteSpace(Dto.AudioKind) ? "choose" : Dto.AudioKind;
    public string AudioPath => Dto.AudioPath;
    public string AudioKindLabel => AudioKind == "ban" ? "禁用语音" : "选人语音";

    [ObservableProperty] private ImageSource? _icon;
    [ObservableProperty] private bool _isPlaying;
    [ObservableProperty] private bool _canEdit;

    public string PlayButtonText => IsPlaying ? "停止" : "播放语音";
    partial void OnIsPlayingChanged(bool value) => OnPropertyChanged(nameof(PlayButtonText));
}

public sealed partial class QuotesViewModel : ObservableObject, IDisposable
{
    private readonly VaultShellContext _shell;
    private readonly ToolsImageCache _imgCache;
    private readonly List<QuoteRowVm> _allRows = new();
    private readonly List<QuoteChampionDto> _champions = new();
    private readonly object _audioLock = new();

    private IWavePlayer? _waveOut;
    private MemoryStream? _pcmStream;
    private RawSourceWaveStream? _waveStream;
    private CancellationTokenSource? _playCts;
    private bool _loaded;

    public QuotesViewModel(VaultShellContext shell, ToolsImageCache imgCache)
    {
        _shell = shell;
        _imgCache = imgCache;
        _shell.AuthService.AuthStateChanged += OnAuthStateChanged;
        Categories = new ObservableCollection<string> { "全部", "选人语音", "禁用语音", "经典台词" };
        EditorCategories = new ObservableCollection<string> { "选人语音", "禁用语音", "经典台词" };
        EditorAudioKinds = new ObservableCollection<string> { "choose", "ban" };
    }

    public ObservableCollection<string> Categories { get; }
    public ObservableCollection<string> EditorCategories { get; }
    public ObservableCollection<string> EditorAudioKinds { get; }
    public ObservableCollection<string> ChampionFilterOptions { get; } = new();
    public ObservableCollection<QuoteChampionDto> AvailableChampions { get; } = new();
    public ObservableCollection<QuoteRowVm> FilteredQuotes { get; } = new();

    [ObservableProperty] private string _selectedCategory = "全部";
    [ObservableProperty] private string _selectedChampionFilter = "全部英雄";
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _canEditQuotes;
    [ObservableProperty] private string _statusBanner = "";
    [ObservableProperty] private string _countBadgeText = "0 条语录";

    // Admin Editor Modal State
    [ObservableProperty] private bool _isEditorOpen;
    [ObservableProperty] private bool _isEditorNew;
    [ObservableProperty] private string _editorTitle = "编辑语录";
    [ObservableProperty] private string _editId = "";
    [ObservableProperty] private QuoteChampionDto? _editSelectedChampion;
    [ObservableProperty] private string _editCategory = "选人语音";
    [ObservableProperty] private string _editAudioKind = "choose";
    [ObservableProperty] private string _editText = "";
    [ObservableProperty] private string _editError = "";
    [ObservableProperty] private bool _isSaving;

    partial void OnSelectedCategoryChanged(string value) => ApplyFilter();
    partial void OnSelectedChampionFilterChanged(string value) => ApplyFilter();
    partial void OnSearchTextChanged(string value) => ApplyFilter();

    private void OnAuthStateChanged()
    {
        _ = RefreshAsync(CancellationToken.None);
    }

    public Task EnsureInitializedAsync(CancellationToken ct = default) =>
        _loaded ? Task.CompletedTask : RefreshAsync(ct);

    [RelayCommand]
    public async Task RefreshAsync(CancellationToken ct = default)
    {
        try
        {
            IsLoading = true;
            if (_shell.AuthService.IsSignedIn)
                await _shell.AuthService.RefreshAdminRoleAsync(ct).ConfigureAwait(false);

            var resp = await _shell.ApiClient.GetQuotesAsync(ct: ct).ConfigureAwait(false);
            if (resp is null || !resp.Ok)
            {
                await Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    StatusBanner = "语录服务暂不可用";
                });
                return;
            }

            bool editable = resp.CanEdit || _shell.AuthService.IsAdmin;
            await Application.Current.Dispatcher.InvokeAsync(() =>
            {
                CanEditQuotes = editable;
                _champions.Clear();
                _champions.AddRange(resp.Champions);

                AvailableChampions.Clear();
                foreach (var c in _champions)
                    AvailableChampions.Add(c);

                var prevFilter = SelectedChampionFilter;
                ChampionFilterOptions.Clear();
                ChampionFilterOptions.Add("全部英雄");
                foreach (var name in resp.Items.Select(x => x.ChampionName).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct())
                    ChampionFilterOptions.Add(name);
                if (!ChampionFilterOptions.Contains(prevFilter))
                    SelectedChampionFilter = "全部英雄";

                _allRows.Clear();
                foreach (var item in resp.Items)
                {
                    var row = new QuoteRowVm(item) { CanEdit = editable };
                    _allRows.Add(row);
                    _ = LoadRowIconAsync(row, item.IconUrl);
                }

                ApplyFilter();
                StatusBanner = editable
                    ? "已连接 Holos 管理员权限 · 可直接新增/修改并保存至云端"
                    : "只读浏览模式（仅 Holos 管理员登录后可编辑并保存数据）";
                _loaded = true;
            });
        }
        finally
        {
            await Application.Current.Dispatcher.InvokeAsync(() => IsLoading = false);
        }
    }

    private async Task LoadRowIconAsync(QuoteRowVm row, string iconUrl)
    {
        if (string.IsNullOrWhiteSpace(iconUrl)) return;
        var bmp = await _imgCache.GetBitmapAsync(iconUrl, 72).ConfigureAwait(false);
        if (bmp is not null)
            await Application.Current.Dispatcher.InvokeAsync(() => row.Icon = bmp);
    }

    private void ApplyFilter()
    {
        var cat = SelectedCategory ?? "全部";
        var champ = SelectedChampionFilter ?? "全部英雄";
        var q = (SearchText ?? "").Trim();

        IEnumerable<QuoteRowVm> seq = _allRows;
        if (!string.IsNullOrEmpty(cat) && cat != "全部")
            seq = seq.Where(r => string.Equals(r.Category, cat, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrEmpty(champ) && champ != "全部英雄")
            seq = seq.Where(r => string.Equals(r.ChampionName, champ, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrEmpty(q))
        {
            seq = seq.Where(r =>
                r.ChampionName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.ChampionAlias.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.Text.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.Category.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        var list = seq.ToList();
        FilteredQuotes.Clear();
        foreach (var r in list)
            FilteredQuotes.Add(r);
        CountBadgeText = $"{list.Count} 条语录";
    }

    [RelayCommand]
    private void SelectCategory(string? category)
    {
        if (!string.IsNullOrWhiteSpace(category))
            SelectedCategory = category;
    }

    [RelayCommand]
    private async Task PlayQuoteAsync(QuoteRowVm? row)
    {
        if (row is null) return;
        bool wasPlaying = row.IsPlaying;
        StopAudio();
        if (wasPlaying) return;

        var cts = new CancellationTokenSource();
        _playCts = cts;
        row.IsPlaying = true;
        StatusBanner = $"正在加载语音：{row.ChampionName}...";

        try
        {
            var localPath = await _shell.ApiClient.EnsureQuoteAudioCachedAsync(
                row.AudioPath, $"{row.ChampionId}_{row.AudioKind}_{row.Id}", cts.Token).ConfigureAwait(false);
            if (cts.IsCancellationRequested || string.IsNullOrEmpty(localPath) || !File.Exists(localPath))
            {
                await Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    row.IsPlaying = false;
                    StatusBanner = "语音加载失败或被取消";
                });
                return;
            }

            var pcm = await S19AudioMixerEngine.DecodeStemAsync(localPath, 30.0, cts.Token).ConfigureAwait(false);
            if (cts.IsCancellationRequested || pcm is null || pcm.TotalFrames <= 0)
            {
                await Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    row.IsPlaying = false;
                    StatusBanner = "语音解码失败或被取消";
                });
                return;
            }

            await Application.Current.Dispatcher.InvokeAsync(() =>
            {
                if (cts.IsCancellationRequested) return;
                lock (_audioLock)
                {
                    StopAudioInternalLocked();
                    int sampleCount = Math.Min(pcm.Samples.Length, pcm.TotalFrames * S19AudioMixerEngine.Channels);
                    var bytes = new byte[sampleCount * sizeof(short)];
                    Buffer.BlockCopy(pcm.Samples, 0, bytes, 0, bytes.Length);
                    _pcmStream = new MemoryStream(bytes, writable: false);
                    _waveStream = new RawSourceWaveStream(_pcmStream, new WaveFormat(S19AudioMixerEngine.SampleRate, 16, S19AudioMixerEngine.Channels));
                    var dev = new WaveOut { BufferMilliseconds = 80, NumberOfBuffers = 3 };
                    dev.Init(_waveStream);
                    dev.PlaybackStopped += (_, _) =>
                    {
                        Application.Current.Dispatcher.BeginInvoke(() =>
                        {
                            row.IsPlaying = false;
                        });
                    };
                    _waveOut = dev;
                    dev.Play();
                    StatusBanner = $"正在播放：{row.ChampionName} — {row.AudioKindLabel}";
                }
            });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await Application.Current.Dispatcher.InvokeAsync(() =>
            {
                row.IsPlaying = false;
                StatusBanner = $"语音播放异常: {ex.Message}";
            });
        }
    }

    public void StopAudio()
    {
        try { _playCts?.Cancel(); } catch { }
        _playCts?.Dispose();
        _playCts = null;

        lock (_audioLock)
        {
            StopAudioInternalLocked();
        }
        foreach (var r in _allRows)
            r.IsPlaying = false;
    }

    private void StopAudioInternalLocked()
    {
        try { _waveOut?.Stop(); } catch { }
        try { _waveOut?.Dispose(); } catch { }
        try { _waveStream?.Dispose(); } catch { }
        try { _pcmStream?.Dispose(); } catch { }
        _waveOut = null;
        _waveStream = null;
        _pcmStream = null;
    }

    [RelayCommand]
    private void OpenNewQuote()
    {
        if (!CanEditQuotes) return;
        IsEditorNew = true;
        EditorTitle = "新增英雄语录（Holos 管理员）";
        EditId = "";
        EditSelectedChampion = AvailableChampions.FirstOrDefault();
        EditCategory = "选人语音";
        EditAudioKind = "choose";
        EditText = "";
        EditError = "";
        IsEditorOpen = true;
    }

    [RelayCommand]
    private void OpenEditQuote(QuoteRowVm? row)
    {
        if (!CanEditQuotes || row is null) return;
        IsEditorNew = false;
        EditorTitle = $"编辑语录 · {row.ChampionName}";
        EditId = row.Id;
        EditSelectedChampion = AvailableChampions.FirstOrDefault(c =>
            c.ChampionId == row.ChampionId || string.Equals(c.Alias, row.ChampionAlias, StringComparison.OrdinalIgnoreCase))
            ?? new QuoteChampionDto
            {
                ChampionId = row.ChampionId,
                Alias = row.ChampionAlias,
                NameZh = row.ChampionName,
                IconUrl = row.Dto.IconUrl,
                ChooseAudio = $"/api/v1/tools/quotes/audio?kind=choose&id={row.ChampionId}",
                BanAudio = $"/api/v1/tools/quotes/audio?kind=ban&id={row.ChampionId}"
            };
        EditCategory = row.Category;
        EditAudioKind = row.AudioKind;
        EditText = row.Text;
        EditError = "";
        IsEditorOpen = true;
    }

    [RelayCommand]
    private void CancelEditor()
    {
        IsEditorOpen = false;
        EditError = "";
    }

    [RelayCommand]
    private async Task SaveEditorAsync()
    {
        if (!CanEditQuotes || IsSaving) return;
        var champ = EditSelectedChampion;
        if (champ is null || string.IsNullOrWhiteSpace(EditText))
        {
            EditError = "请选择英雄并填写台词文本";
            return;
        }

        IsSaving = true;
        EditError = "";
        try
        {
            var kind = EditAudioKind == "ban" ? "ban" : "choose";
            var dto = new ChampionQuoteDto
            {
                Id = IsEditorNew ? "" : EditId,
                ChampionId = champ.ChampionId,
                ChampionAlias = champ.Alias,
                ChampionName = champ.NameZh,
                Category = string.IsNullOrWhiteSpace(EditCategory) ? "选人语音" : EditCategory,
                AudioKind = kind,
                Text = EditText.Trim(),
                IconUrl = champ.IconUrl,
                AudioPath = $"/api/v1/tools/quotes/audio?kind={kind}&id={champ.ChampionId}"
            };

            var res = await _shell.ApiClient.SaveQuoteAsync(dto, IsEditorNew).ConfigureAwait(false);
            if (res is null || !res.Ok)
            {
                await Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    EditError = res?.Message ?? "保存失败（请确认管理员权限有效）";
                });
                return;
            }
            await Application.Current.Dispatcher.InvokeAsync(() => IsEditorOpen = false);
            await RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            await Application.Current.Dispatcher.InvokeAsync(() => IsSaving = false);
        }
    }

    [RelayCommand]
    private async Task DeleteQuoteAsync(QuoteRowVm? row)
    {
        if (!CanEditQuotes || row is null) return;
        var (ok, msg) = await _shell.ApiClient.DeleteQuoteAsync(row.Id).ConfigureAwait(false);
        if (ok)
        {
            await RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        }
        else
        {
            await Application.Current.Dispatcher.InvokeAsync(() => StatusBanner = msg);
        }
    }

    public void Dispose()
    {
        _shell.AuthService.AuthStateChanged -= OnAuthStateChanged;
        StopAudio();
    }
}
