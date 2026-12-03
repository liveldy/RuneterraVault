namespace RuneterraVault.Core.Modular;

public enum VaultModuleStatus
{
    Active,
    Preview,
    Planned
}

public sealed record VaultModuleDescriptor(
    string Id,
    string DisplayName,
    string EnglishName,
    string Version,
    string Category,
    string Description,
    VaultModuleStatus Status,
    string IconGlyph);

public interface IVaultModule : IDisposable
{
    VaultModuleDescriptor Descriptor { get; }
    object CreateView(VaultShellContext context);
    void OnActivated();
}

public sealed class VaultShellContext
{
    public required Services.AppSettingsStore Settings { get; init; }
    public required Services.VaultApiClient ApiClient { get; init; }
    public required Services.HolosAuthService AuthService { get; init; }
    public required Services.AudioNoteStore NoteStore { get; init; }
    public required Action<string> NotifyStatus { get; init; }
    public required Action<string, string?> ShowToast { get; init; }
}

public sealed class VaultModuleRegistry
{
    private readonly List<IVaultModule> _modules = new();

    public IReadOnlyList<IVaultModule> Modules => _modules;

    public void Register(IVaultModule module)
    {
        if (_modules.Any(m => string.Equals(m.Descriptor.Id, module.Descriptor.Id, StringComparison.OrdinalIgnoreCase)))
            return;
        _modules.Add(module);
    }

    public IVaultModule? Find(string id) =>
        _modules.FirstOrDefault(m => string.Equals(m.Descriptor.Id, id, StringComparison.OrdinalIgnoreCase));
}
