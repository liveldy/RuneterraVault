using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RuneterraVault.Core.Modular;
using RuneterraVault.Core.Services;
using RuneterraVault.Modules.Tools.Services;

namespace RuneterraVault.Modules.Tools.ViewModels;

public sealed class ToolCardItem
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string IconUri { get; init; } = "";
}

public sealed partial class ToolsViewModel : ObservableObject, IDisposable
{
    private readonly VaultShellContext _shell;
    private readonly ToolsImageCache _imgCache;
    private bool _initialized;

    public ToolsViewModel(VaultShellContext shell)
    {
        _shell = shell;
        _imgCache = new ToolsImageCache(shell.ApiClient);
        Mixer = new S19MixerViewModel(shell, _imgCache);
        Scout = new MatchScoutViewModel(shell, _imgCache);
        Quotes = new QuotesViewModel(shell, _imgCache);
        Pet = new DesktopPetViewModel(shell, _imgCache);
    }

    public S19MixerViewModel Mixer { get; }
    public MatchScoutViewModel Scout { get; }
    public QuotesViewModel Quotes { get; }
    public DesktopPetViewModel Pet { get; }
    public ObservableCollection<ToolCardItem> ToolCards { get; } = new();

    // 0 = Hub, 1 = S19 Mixer, 2 = Match Scout, 3 = Quotes, 4 = Desktop Pet
    [ObservableProperty] private int _activeToolIndex;

    public bool IsHubVisible => ActiveToolIndex == 0;
    public bool IsMixerVisible => ActiveToolIndex == 1;
    public bool IsScoutVisible => ActiveToolIndex == 2;
    public bool IsQuotesVisible => ActiveToolIndex == 3;
    public bool IsPetVisible => ActiveToolIndex == 4;

    partial void OnActiveToolIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsHubVisible));
        OnPropertyChanged(nameof(IsMixerVisible));
        OnPropertyChanged(nameof(IsScoutVisible));
        OnPropertyChanged(nameof(IsQuotesVisible));
        OnPropertyChanged(nameof(IsPetVisible));
        if (value == 1) Mixer.RefreshThemeBindings();
        if (value == 3) _ = Quotes.EnsureInitializedAsync();
        if (value == 4) _ = Pet.EnsureInitializedAsync();
        if (value != 3) Quotes.StopAudio();
        Scout.SetViewActive(value == 2);
    }

    public Task EnsureInitializedAsync() =>
        _initialized ? Task.CompletedTask : PreloadAsync(CancellationToken.None);

    public async Task PreloadAsync(CancellationToken ct = default)
    {
        if (_initialized) return;
        var listResp = await _shell.ApiClient.GetToolsListAsync(ct).ConfigureAwait(false);
        var items = listResp?.Tools is { Count: > 0 } ? listResp.Tools : BuildFallbackTools();
        await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            ToolCards.Clear();
            foreach (var t in items)
            {
                var key = !string.IsNullOrWhiteSpace(t.IconKey) ? t.IconKey : ResolveIconKey(t.Id);
                ToolCards.Add(new ToolCardItem
                {
                    Id = t.Id,
                    Name = t.Name,
                    IconUri = $"pack://application:,,,/RuneterraVault;component/Assets/Tools/{key}.png"
                });
            }
        });

        await Task.WhenAll(
            Mixer.PreloadAsync(ct),
            Scout.InitializeAsync(ct),
            Quotes.EnsureInitializedAsync(ct)).ConfigureAwait(false);
        _initialized = true;
    }

    private static string ResolveIconKey(string id) => id switch
    {
        "s19-mixer" => "tool_mixer",
        "match-scout" => "tool_scout",
        "quotes" => "tool_quotes",
        "pet" => "tool_pet",
        _ => "tool_mixer"
    };

    [RelayCommand]
    private void SelectToolById(string? id)
    {
        ActiveToolIndex = id switch
        {
            "s19-mixer" or "1" => 1,
            "match-scout" or "2" => 2,
            "quotes" or "3" => 3,
            "pet" or "4" => 4,
            _ => 0
        };
    }

    [RelayCommand]
    private void ShowHub() => ActiveToolIndex = 0;

    private static List<ToolDescriptorDto> BuildFallbackTools() =>
    [
        new() { Id = "s19-mixer", Name = "棱彩音乐盛典调音器", IconKey = "tool_mixer" },
        new() { Id = "match-scout", Name = "对局辅助工具", IconKey = "tool_scout" },
        new() { Id = "quotes", Name = "联盟语录集锦", IconKey = "tool_quotes" },
        new() { Id = "pet", Name = "联盟桌宠", IconKey = "tool_pet" }
    ];

    public void Dispose()
    {
        Mixer.Dispose();
        Scout.Dispose();
        Quotes.Dispose();
        Pet.Dispose();
    }
}
