using RuneterraVault.Core.Modular;
using RuneterraVault.Modules.Meta.ViewModels;
using RuneterraVault.Modules.Meta.Views;

namespace RuneterraVault.Modules.Meta;

public sealed class MetaVaultModule : IVaultModule, INavigableModule
{
    private MetaViewModel? _vm;

    public VaultModuleDescriptor Descriptor { get; } = new(
        Id: "data-meta",
        DisplayName: "数据",
        EnglishName: "LoL Meta",
        Version: "1.0.1",
        Category: "全服全模式数据",
        Description: "全球16大区全模式（单双排位/极地大乱斗/斗魂竞技场/无限火力/极限闪击）英雄梯度与胜率、出装符文加点、克制组合、版本与时长走势、技能百科及召唤师实时战绩查询",
        Status: VaultModuleStatus.Active,
        IconGlyph: "M3,13H5V19H3V13M7,9H9V19H7V9M11,5H13V19H11V5M15,11H17V19H15V11M19,7H21V19H19V7M2,20H22V22H2V20Z");

    public object CreateView(VaultShellContext context)
    {
        _vm ??= new MetaViewModel(context);
        return new MetaView { DataContext = _vm };
    }

    public void OnActivated()
    {
        if (_vm is not null)
            _ = _vm.EnsureInitializedAsync();
    }

    public Task PreloadAsync(CancellationToken ct = default) =>
        _vm is null ? Task.CompletedTask : _vm.PreloadAsync(false, ct);

    public void Navigate(object? payload)
    {
        if (_vm is null) return;
        if (payload is MetaNavigationRequest req)
        {
            _ = _vm.HandleNavigationRequestAsync(req);
        }
        else if (payload is string champKey && !string.IsNullOrWhiteSpace(champKey))
        {
            _ = _vm.OpenChampionAsync(champKey);
        }
    }

    public void Dispose() { }
}
