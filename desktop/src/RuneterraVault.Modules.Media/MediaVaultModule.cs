using RuneterraVault.Core.Modular;
using RuneterraVault.Modules.Media.ViewModels;
using RuneterraVault.Modules.Media.Views;

namespace RuneterraVault.Modules.Media;

public sealed class MediaVaultModule : IVaultModule, INavigableModule
{
    private MediaViewModel? _vm;

    public VaultModuleDescriptor Descriptor { get; } = new(
        Id: "media",
        DisplayName: "影片",
        EnglishName: "LoL & TFT Media",
        Version: "1.0.0",
        Category: "Official Feeds & Anti-Block Player",
        Description: "英雄联盟 / 云顶之弈官方频道（YouTube & Bilibili）、自定义多平台源管理与内置 Chromium 无损解析播放",
        Status: VaultModuleStatus.Active,
        IconGlyph: "\uE714");

    public object CreateView(VaultShellContext context)
    {
        _vm ??= new MediaViewModel(context);
        return new MediaView(_vm, context.Settings);
    }

    public Task PreloadAsync(VaultShellContext context, CancellationToken ct = default)
    {
        _vm ??= new MediaViewModel(context);
        return _vm.EnsureInitializedAsync(ct);
    }

    public void OnActivated()
    {
        _ = _vm?.EnsureInitializedAsync();
    }

    public void Navigate(object? payload)
    {
        if (payload is MediaNavigationRequest req && _vm is not null)
            _ = _vm.HandleNavigationRequestAsync(req);
    }

    public void Dispose()
    {
        _vm?.ClearSessionMemory();
    }
}
