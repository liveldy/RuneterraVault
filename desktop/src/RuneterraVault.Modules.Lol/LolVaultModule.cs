using RuneterraVault.Core.Modular;
using RuneterraVault.Modules.Lol.ViewModels;
using RuneterraVault.Modules.Lol.Views;

namespace RuneterraVault.Modules.Lol;

public sealed class LolVaultModule : IVaultModule, INavigableModule
{
    private LolWorkbenchViewModel? _vm;

    public VaultModuleDescriptor Descriptor { get; } = new(
        Id: "lol-extractor",
        DisplayName: "资源",
        EnglishName: "LoL Resources",
        Version: "1.0.0",
        Category: "资源解包与语音转文字",
        Description: "读取 Game\\DATA 与 LeagueClient\\Plugins 多源归档，支持英雄与小小英雄 3D 骨骼动画预览、贴图 PNG 还原、多源资源浏览、Wwise 语音映射及 faster-whisper 转文字备注。",
        Status: VaultModuleStatus.Active,
        IconGlyph: "M12,2L2,7L12,12L22,7L12,2M2,17L12,22L22,17M2,12L12,17L22,12");

    public object CreateView(VaultShellContext context)
    {
        _vm ??= new LolWorkbenchViewModel(context);
        return new LolWorkbenchView(_vm);
    }

    public void OnActivated()
    {
        if (_vm is not null && !_vm.IsInitialized && !_vm.IsBusy)
        {
            _ = _vm.InitializeAsync();
        }
    }

    public Task PreloadAsync() => _vm is null ? Task.CompletedTask : _vm.InitializeAsync();

    public void Navigate(object? payload)
    {
        if (_vm is null) return;
        string? alias = payload is LolNavigationRequest req
            ? req.ChampionAlias
            : payload as string;
        if (!string.IsNullOrWhiteSpace(alias))
            _vm.SelectChampionByAlias(alias);
    }

    public void Dispose() => _vm?.Dispose();
}
