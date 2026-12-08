using RuneterraVault.Core.Modular;
using RuneterraVault.Modules.Tools.ViewModels;
using RuneterraVault.Modules.Tools.Views;

namespace RuneterraVault.Modules.Tools;

public sealed class ToolsVaultModule : IVaultModule
{
    private ToolsViewModel? _vm;

    public VaultModuleDescriptor Descriptor { get; } = new(
        Id: "tools",
        DisplayName: "工具",
        EnglishName: "Vault Tools",
        Version: "1.0.1",
        Category: "Mixer & Safe Scouting",
        Description: "云顶之弈 S19 棱彩音乐盛典多轨实时调音器与官方只读对局 ELO 辅助工具",
        Status: VaultModuleStatus.Active,
        IconGlyph: "M3,17V19H9V17H3M3,5V7H13V5H3M13,21V19H21V17H13V15H11V21H13M7,9V11H3V13H7V15H9V9H7M21,13V11H11V13H21M15,9H17V7H21V5H17V3H15V9Z");

    public object CreateView(VaultShellContext context)
    {
        _vm ??= new ToolsViewModel(context);
        return new ToolsView { DataContext = _vm };
    }

    public Task PreloadAsync(VaultShellContext context, CancellationToken ct = default)
    {
        _vm ??= new ToolsViewModel(context);
        return _vm.PreloadAsync(ct);
    }

    public void OnActivated()
    {
        _ = _vm?.EnsureInitializedAsync();
    }

    public void RefreshTheme()
    {
        _vm?.Mixer.RefreshThemeBindings();
    }

    public void Dispose()
    {
        _vm?.Dispose();
    }
}
