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

/// <summary>
/// Optional cross-module deep-link target supported by navigable modules (e.g. Esports -> Meta hero or Meta -> Resources 3D).
/// </summary>
public interface INavigableModule
{
    void Navigate(object? payload);
}

public sealed record MetaNavigationRequest(
    string? ChampionKey = null,
    string? SummonerRiotId = null,
    string? Region = null,
    string? Mode = null,
    string? Position = null,
    string? GameMode = null,
    int? SubTabIndex = null,
    string? ProPlayerQuery = null);

public sealed record LolNavigationRequest(string ChampionAlias);

public sealed record MediaNavigationRequest(
    string? SearchQuery = null,
    string? Platform = null,
    string? VideoUrl = null);

public sealed class VaultShellContext
{
    public required Services.AppSettingsStore Settings { get; init; }
    public required Services.VaultApiClient ApiClient { get; init; }
    public required Services.HolosAuthService AuthService { get; init; }
    public required Services.AudioNoteStore NoteStore { get; init; }
    public required Action<string> NotifyStatus { get; init; }
    public required Action<string, string?> ShowToast { get; init; }
    public Action<string, object?>? NavigateToModule { get; set; }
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
