using System.Text.Json;

namespace RuneterraVault.Core.Services;

public sealed class AppSettings
{
    public const string DefaultProductionServerUrl = "https://runeterravault.lmliheng.work";

    public string DefaultGameDataPath { get; set; } = @"D:\WeGameApps\英雄联盟（含经典模式）\Game\DATA";
    public string ServerBaseUrl { get; set; } = DefaultProductionServerUrl;
    public string FallbackServerUrl { get; set; } = DefaultProductionServerUrl;
    public string HolosOrigin { get; set; } = "https://holos.lmliheng.work";
    public string HolosClientId { get; set; } = "";
    public string Theme { get; set; } = "Dark"; // Dark | Light
    public string Language { get; set; } = "zh"; // zh | en
    public string WhisperModel { get; set; } = "base";
    public string WhisperDevice { get; set; } = "auto";
    public string PythonExecutable { get; set; } = "";
    public string LastExportDirectory { get; set; } = "";
    public string HolosAccessToken { get; set; } = "";
    public string HolosRefreshToken { get; set; } = "";
    public string HolosSub { get; set; } = "";
    public string HolosUsername { get; set; } = "";
    public string HolosDisplayName { get; set; } = "";
    public string HolosAvatarUrl { get; set; } = "";
    public string HolosEmail { get; set; } = "";
    public List<CustomMediaSourceConfig> CustomMediaSources { get; set; } = new();
}

public sealed class CustomMediaSourceConfig
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Platform { get; set; } = "custom"; // youtube | bilibili | custom
    public string Game { get; set; } = "all";        // lol | tft | all
    public string FeedUrl { get; set; } = "";
    public string Keyword { get; set; } = "";
}

public sealed class AppSettingsStore
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
    private readonly object _lock = new();

    public AppSettingsStore(string? dataDirectory = null)
    {
        DataDirectory = string.IsNullOrWhiteSpace(dataDirectory) ? DefaultDataDirectory() : dataDirectory;
        SettingsPath = Path.Combine(DataDirectory, "settings.json");
        Current = Load();
    }

    public string DataDirectory { get; }
    public string SettingsPath { get; }
    public AppSettings Current { get; private set; }

    public string HashDirectory => Path.Combine(DataDirectory, "hashtable");
    public string ToolsDirectory => Path.Combine(DataDirectory, "tools");
    public string CacheDirectory => Path.Combine(DataDirectory, "cache");
    public string SessionCacheDirectory => Path.Combine(DataDirectory, "session-cache");
    public string NotesDirectory => Path.Combine(DataDirectory, "notes");

    public static string DefaultDataDirectory() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RuneterraVault");

    public AppSettings Load()
    {
        lock (_lock)
        {
            try
            {
                if (File.Exists(SettingsPath))
                {
                    var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath));
                    if (loaded is not null)
                    {
                        if (string.IsNullOrWhiteSpace(loaded.DefaultGameDataPath))
                            loaded.DefaultGameDataPath = @"D:\WeGameApps\英雄联盟（含经典模式）\Game\DATA";
                        if (string.IsNullOrWhiteSpace(loaded.ServerBaseUrl) ||
                            loaded.ServerBaseUrl.StartsWith("http://127.0.0.1:4019", StringComparison.OrdinalIgnoreCase) ||
                            loaded.ServerBaseUrl.StartsWith("http://64.83.0.75:4015", StringComparison.OrdinalIgnoreCase))
                            loaded.ServerBaseUrl = AppSettings.DefaultProductionServerUrl;
                        if (string.IsNullOrWhiteSpace(loaded.FallbackServerUrl) ||
                            loaded.FallbackServerUrl.StartsWith("http://64.83.0.75:4015", StringComparison.OrdinalIgnoreCase))
                            loaded.FallbackServerUrl = AppSettings.DefaultProductionServerUrl;
                        return loaded;
                    }
                }
            }
            catch
            {
                // Fall back to defaults when settings file is damaged.
            }
            return new AppSettings();
        }
    }

    public void Save()
    {
        lock (_lock)
        {
            Directory.CreateDirectory(DataDirectory);
            var tmp = SettingsPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Current, JsonOpts));
            File.Move(tmp, SettingsPath, overwrite: true);
        }
    }
}
