using RuneterraVault.Core.Modular;
using RuneterraVault.Modules.Media.Views;

namespace RuneterraVault.Modules.Media;

/// <summary>
/// 影片模块空壳占位（等待下一阶段重构方案）。
/// </summary>
public sealed class MediaVaultModule : IVaultModule
{
    public VaultModuleDescriptor Descriptor { get; } = new(
        Id: "media",
        DisplayName: "影片",
        EnglishName: "LoL & TFT Media",
        Version: "1.0.0",
        Category: "Media Hub",
        Description: "官方赛事与游戏影片模块已预留架构入口，等待新版方案重构",
        Status: VaultModuleStatus.Planned,
        IconGlyph: "M18,4L20,8H17L15,4H13L15,8H12L10,4H8L10,8H7L5,4H4A2,2 0 0,0 2,6V18A2,2 0 0,0 4,20H20A2,2 0 0,0 22,18V4H18M10,16.5V9.5L16,13L10,16.5Z");

    public object CreateView(VaultShellContext context) => new MediaView();

    public Task PreloadAsync(VaultShellContext context, CancellationToken ct = default) => Task.CompletedTask;

    public void OnActivated() { }

    public void Dispose() { }
}
