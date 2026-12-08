using RuneterraVault.Core.Modular;
using RuneterraVault.Modules.Esports.ViewModels;
using RuneterraVault.Modules.Esports.Views;

namespace RuneterraVault.Modules.Esports;

public sealed class EsportsVaultModule : IVaultModule
{
    private EsportsViewModel? _vm;

    public VaultModuleDescriptor Descriptor { get; } = new(
        Id: "esports",
        DisplayName: "赛事",
        EnglishName: "LoL Esports",
        Version: "1.0.1",
        Category: "Worlds & MSI",
        Description: "全球总决赛 (Worlds)、季中冠军赛 (MSI) 完整战绩、战队阵容、BP数据与职业选手全景档案",
        Status: VaultModuleStatus.Active,
        IconGlyph: "M5,3H19V5H22V10C22,12.21 20.21,14 18,14H17.28C16.58,15.88 15.05,17.29 13,17.75V20H17V22H7V20H11V17.75C8.95,17.29 7.42,15.88 6.72,14H6C3.79,14 2,12.21 2,10V5H5V3M5,7H4V10C4,11.1 4.9,12 6,12H6.15C6.05,11.35 6,10.68 6,10V7H5M19,7V10C19,10.68 18.95,11.35 18.85,12H19C20.1,12 21,11.1 21,10V7H19Z");

    public object CreateView(VaultShellContext context)
    {
        _vm ??= new EsportsViewModel(context);
        return new EsportsView { DataContext = _vm };
    }

    public void OnActivated()
    {
        if (_vm is not null)
            _ = _vm.EnsureInitializedAsync();
    }

    public Task PreloadAsync(CancellationToken ct = default) =>
        _vm is null ? Task.CompletedTask : _vm.PreloadAsync(ct);

    public void Dispose() => _vm?.ClearSessionMemory();
}
