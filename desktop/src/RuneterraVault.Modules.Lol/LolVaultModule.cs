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
        Category: "资源解包与语音转写",
        Description: "读取 Game\\DATA 归档，支持英雄目录、贴图 PNG 还原、3D 骨骼模型 GLB/OBJ 导出、Wwise 事件语音映射与 faster-whisper 智能转写。",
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
