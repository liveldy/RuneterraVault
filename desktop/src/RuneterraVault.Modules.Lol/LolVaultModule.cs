using RuneterraVault.Core.Modular;
using RuneterraVault.Modules.Lol.ViewModels;
using RuneterraVault.Modules.Lol.Views;

namespace RuneterraVault.Modules.Lol;

public sealed class LolVaultModule : IVaultModule
{
    private LolWorkbenchViewModel? _vm;

    public VaultModuleDescriptor Descriptor { get; } = new(
        Id: "lol-extractor",
        DisplayName: "英雄联盟数据提取",
        EnglishName: "LoL Data Extractor",
        Version: "1.0.0",
        Category: "资源解包与语音转文字",
        Description: "读取 Game\\DATA 与 LeagueClient\\Plugins 多源归档，支持英雄与全资料百科、贴图 PNG 还原、3D 骨骼动画预览与 GLB 导出、Wwise 语音映射及 faster-whisper 语音转文字备注同步。",
        Status: VaultModuleStatus.Active,
        IconGlyph: "M12,2L2,7L12,12L22,7L12,2M2,17L12,22L22,17M2,12L12,17L22,12");

    public object CreateView(VaultShellContext context)
    {
        _vm ??= new LolWorkbenchViewModel(context);
        return new LolWorkbenchView(_vm);
    }

    public void OnActivated()
    {
        if (_vm is not null && _vm.Champions.Count == 0 && !_vm.IsBusy)
        {
            _ = _vm.InitializeAsync();
        }
    }

    public void Dispose() => _vm?.Dispose();
}
