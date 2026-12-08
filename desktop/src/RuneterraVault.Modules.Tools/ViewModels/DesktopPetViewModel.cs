using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RuneterraVault.Core.Modular;
using RuneterraVault.Core.Services;
using RuneterraVault.Modules.Tools.Services;

namespace RuneterraVault.Modules.Tools.ViewModels;

public sealed partial class PetCardVm : ObservableObject
{
    public PetCardVm(PetDescriptorDto dto)
    {
        Dto = dto;
    }

    public PetDescriptorDto Dto { get; }
    public string Id => Dto.Id;
    public string PetId => Dto.PetId;
    public string Alias => Dto.Alias;
    public string NameZh => Dto.NameZh;
    public string EnglishName => Dto.EnglishName;
    public string Source => Dto.Source;
    public bool IsChibi =>
        Id.Contains("chibi", StringComparison.OrdinalIgnoreCase) ||
        Alias.Contains("chibi", StringComparison.OrdinalIgnoreCase) ||
        EnglishName.Contains("chibi", StringComparison.OrdinalIgnoreCase) ||
        NameZh.Contains("小小", StringComparison.Ordinal);

    [ObservableProperty] private ImageSource? _icon;
    [ObservableProperty] private bool _isSelected;
}

public sealed partial class DesktopPetViewModel : ObservableObject, IDisposable
{
    private readonly VaultShellContext _shell;
    private readonly ToolsImageCache _imgCache;
    private bool _loaded;

    public event Action<string, string>? LoadModelRequested; // modelFilePath, defaultActionHint
    public event Action<string>? PlayAnimationRequested;
    public event Action<bool, int, string, string>? ToggleFloatingPetRequested; // show, sizePx, modelPath, actionHint
    public event Action<bool>? AutoWanderChanged;

    public DesktopPetViewModel(VaultShellContext shell, ToolsImageCache imgCache)
    {
        _shell = shell;
        _imgCache = imgCache;
    }

    public ObservableCollection<PetCardVm> Pets { get; } = new();
    public ObservableCollection<PetActionDto> Actions { get; } = new();
    public ObservableCollection<string> RawClips { get; } = new();

    [ObservableProperty] private PetCardVm? _selectedPet;
    [ObservableProperty] private string _activeActionHint = "idle_base,idle";
    [ObservableProperty] private string _selectedRawClip = "";
    [ObservableProperty] private bool _isFloatingActive;
    [ObservableProperty] private bool _autoWander = true;
    [ObservableProperty] private int _petSize = 260;
    [ObservableProperty] private string _statusText = "从卡达 (Khada) 加载完整骨骼、附属物与贴图模型...";
    [ObservableProperty] private string _currentModelPath = "";

    public string FloatingToggleLabel => IsFloatingActive ? "收回桌面悬浮宠物" : "召唤到 Windows 桌面";

    partial void OnIsFloatingActiveChanged(bool value) => OnPropertyChanged(nameof(FloatingToggleLabel));

    partial void OnAutoWanderChanged(bool value) => AutoWanderChanged?.Invoke(value);

    public void CycleNextPet()
    {
        if (Pets.Count <= 1) return;
        int idx = SelectedPet is null ? -1 : Pets.IndexOf(SelectedPet);
        var next = Pets[(idx + 1) % Pets.Count];
        _ = SelectPetAsync(next);
    }

    partial void OnSelectedRawClipChanged(string value)
    {
        if (!string.IsNullOrWhiteSpace(value))
            TriggerAction(value);
    }

    public Task EnsureInitializedAsync(CancellationToken ct = default) =>
        _loaded ? Task.CompletedTask : InitializeAsync(ct);

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        if (_loaded) return;
        var resp = await _shell.ApiClient.GetPetsCatalogAsync(ct).ConfigureAwait(false);
        var list = resp?.Pets is { Count: > 0 } ? resp.Pets : BuildFallbackPets();

        await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            Pets.Clear();
            foreach (var p in list)
            {
                var vm = new PetCardVm(p);
                Pets.Add(vm);
                _ = LoadPetIconAsync(vm, p.IconUrl);
            }
            _loaded = true;
        });

        if (Pets.Count > 0)
            await SelectPetAsync(Pets[0]).ConfigureAwait(false);
    }

    private async Task LoadPetIconAsync(PetCardVm vm, string iconUrl)
    {
        var bmp = await _imgCache.GetBitmapAsync(iconUrl, 96).ConfigureAwait(false);
        if (bmp is null)
        {
            var champ = vm.Id.Contains("ahri", StringComparison.OrdinalIgnoreCase) ? "Ahri" : "Gwen";
            var fallback = $"/api/v1/tools/img?u={Uri.EscapeDataString($"https://ddragon.leagueoflegends.com/cdn/16.23.1/img/champion/{champ}.png")}";
            bmp = await _imgCache.GetBitmapAsync(fallback, 96).ConfigureAwait(false);
        }
        if (bmp is not null)
            await Application.Current.Dispatcher.InvokeAsync(() => vm.Icon = bmp);
    }

    [RelayCommand]
    public async Task SelectPetAsync(PetCardVm? pet)
    {
        if (pet is null) return;
        await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            foreach (var p in Pets) p.IsSelected = ReferenceEquals(p, pet);
            SelectedPet = pet;
            Actions.Clear();
            foreach (var a in pet.Dto.Actions)
                Actions.Add(a);
            StatusText = $"正在拉取 {pet.NameZh}（Khada {pet.PetId}）完整 GLB 骨骼动作包...";
        });

        var localModel = await _shell.ApiClient.EnsureBinaryAssetCachedAsync(
            pet.Dto.ModelUrl,
            "pets",
            $"{pet.Alias}_{pet.PetId}.glb").ConfigureAwait(false);

        if (string.IsNullOrEmpty(localModel) || !File.Exists(localModel))
        {
            await Application.Current.Dispatcher.InvokeAsync(() =>
                StatusText = $"拉取 {pet.NameZh} 模型失败，请检查网络连接");
            return;
        }

        await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            CurrentModelPath = localModel;
            ActiveActionHint = pet.Dto.Actions.FirstOrDefault()?.MatchHint ?? "idle_base,idle";
            StatusText = $"{pet.NameZh} 已就绪（含全部附属物、纹理与骨骼动作）";
            LoadModelRequested?.Invoke(localModel, ActiveActionHint);
            if (IsFloatingActive)
                ToggleFloatingPetRequested?.Invoke(true, PetSize, localModel, ActiveActionHint);
        });
    }

    [RelayCommand]
    private void TriggerAction(string? matchHint)
    {
        if (string.IsNullOrWhiteSpace(matchHint)) return;
        ActiveActionHint = matchHint;
        PlayAnimationRequested?.Invoke(matchHint);
        if (IsFloatingActive)
            ToggleFloatingPetRequested?.Invoke(true, PetSize, CurrentModelPath, matchHint);
    }

    [RelayCommand]
    private void ToggleFloatingPet()
    {
        if (string.IsNullOrWhiteSpace(CurrentModelPath)) return;
        IsFloatingActive = !IsFloatingActive;
        ToggleFloatingPetRequested?.Invoke(IsFloatingActive, PetSize, CurrentModelPath, ActiveActionHint);
    }

    public void NotifyFloatingClosedByUser()
    {
        IsFloatingActive = false;
    }

    partial void OnPetSizeChanged(int value)
    {
        if (IsFloatingActive && !string.IsNullOrWhiteSpace(CurrentModelPath))
            ToggleFloatingPetRequested?.Invoke(true, value, CurrentModelPath, ActiveActionHint);
    }

    public void UpdateDiscoveredClips(IEnumerable<string> clipNames)
    {
        Application.Current.Dispatcher.InvokeAsync(() =>
        {
            RawClips.Clear();
            foreach (var c in clipNames)
                RawClips.Add(c);
        });
    }

    private static List<PetDescriptorDto> BuildFallbackPets()
    {
        var actions = new List<PetActionDto>
        {
            new() { Key = "idle", LabelZh = "待机动作", MatchHint = "idle_base,idle" },
            new() { Key = "run", LabelZh = "欢快奔跑", MatchHint = "run_haste,run_base,run" },
            new() { Key = "dance", LabelZh = "招牌舞蹈", MatchHint = "dance_loop,dance_in,dance" },
            new() { Key = "taunt", LabelZh = "俏皮嘲讽", MatchHint = "taunt,tuant" },
            new() { Key = "joke", LabelZh = "趣味玩笑", MatchHint = "joke" },
            new() { Key = "cast", LabelZh = "技能施法", MatchHint = "cast_cycle,cast_animation,cast_damage" },
            new() { Key = "recall", LabelZh = "回城演出", MatchHint = "recall,interact" },
            new() { Key = "dive", LabelZh = "飞扑跃动", MatchHint = "dive_in,dive_out" },
        };
        return
        [
            new()
            {
                Id = "chibi-gwen",
                PetId = "68001",
                Alias = "petchibigwen",
                NameZh = "小小格温",
                EnglishName = "Chibi Gwen",
                IconUrl = "/api/v1/tools/pets/icon/68001",
                ModelUrl = "/api/v1/tools/pets/model/petchibigwen/68001",
                Source = "Khada (modelviewer.lol)",
                Actions = actions
            },
            new()
            {
                Id = "chibi-ahri",
                PetId = "49001",
                Alias = "petchibiahri",
                NameZh = "小小阿狸",
                EnglishName = "Chibi Ahri",
                IconUrl = "/api/v1/tools/pets/icon/49001",
                ModelUrl = "/api/v1/tools/pets/model/petchibiahri/49001",
                Source = "Khada (modelviewer.lol)",
                Actions = actions
            }
        ];
    }

    public void Dispose()
    {
        if (IsFloatingActive)
            ToggleFloatingPetRequested?.Invoke(false, PetSize, CurrentModelPath, ActiveActionHint);
    }
}
