using RuneterraVault.Core.Modular;
using RuneterraVault.Modules.Media.ViewModels;
using RuneterraVault.Modules.Media.Views;

namespace RuneterraVault.Modules.Media;

public sealed class MediaVaultModule : IVaultModule
{
    public VaultModuleDescriptor Descriptor { get; } = new(
        Id: "media",
        DisplayName: "影片",
        EnglishName: "Vault Theater",
        Version: "1.0.1",
        Category: "Official Pure CG",
        Description: "英雄联盟官方纯 CG 影片点播与封面常驻影库",
        Status: VaultModuleStatus.Active,
        IconGlyph: "M18,4L20,8H17L15,4H13L15,8H12L10,4H8L10,8H7L5,4H4A2,2 0 0,0 2,6V18A2,2 0 0,0 4,20H20A2,2 0 0,0 22,18V4H18Z");

    private MediaViewModel? _vm;

    public object CreateView(VaultShellContext context)
    {
        EnsureVm(context);
        return new MediaView { DataContext = _vm! };
    }

    public async Task PreloadAsync(VaultShellContext context, CancellationToken ct = default)
    {
        EnsureVm(context);
        await _vm!.PreloadAsync(ct).ConfigureAwait(false);
    }

    public void OnActivated()
    {
        if (_vm is not null)
            _ = _vm.EnsureInitializedAsync();
    }

    public void OnDeactivated() => _vm?.NotifyDeactivatedOrClosing();

    private void EnsureVm(VaultShellContext context) => _vm ??= new MediaViewModel(context);

    public void Dispose() => _vm?.Dispose();
}
