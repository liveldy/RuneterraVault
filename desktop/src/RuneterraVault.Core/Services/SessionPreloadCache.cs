using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RuneterraVault.Core.Services;

/// <summary>
/// Ephemeral in-memory + session disk cache populated during the startup preloader
/// so switching between Data, Resources, and Esports is instantaneous, and wiped cleanly on exit.
/// </summary>
public sealed class SessionPreloadCache
{
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    private readonly string _rootDir;
    private readonly string _jsonDir;
    private readonly string _imgDir;
    private readonly ConcurrentDictionary<string, object> _memObjects = new(StringComparer.OrdinalIgnoreCase);

    public SessionPreloadCache(AppSettingsStore settings)
    {
        _rootDir = settings.SessionCacheDirectory;
        _jsonDir = Path.Combine(_rootDir, "json");
        _imgDir = Path.Combine(_rootDir, "img");
    }

    public string RootDirectory => _rootDir;

    /// <summary>
    /// Cleans any leftover session directory from an unexpected previous termination and initializes fresh folders.
    /// </summary>
    public void PrepareFreshSession()
    {
        _memObjects.Clear();
        SafeDeleteDirectory(_rootDir);
        Directory.CreateDirectory(_jsonDir);
        Directory.CreateDirectory(_imgDir);
    }

    public bool TryGetJson<T>(string key, out T? value)
    {
        if (_memObjects.TryGetValue(key, out var mem) && mem is T typed)
        {
            value = typed;
            return true;
        }
        try
        {
            var path = Path.Combine(_jsonDir, HashKey(key) + ".json");
            if (File.Exists(path))
            {
                var bytes = File.ReadAllBytes(path);
                var parsed = JsonSerializer.Deserialize<T>(bytes, JsonOpts);
                if (parsed is not null)
                {
                    _memObjects[key] = parsed;
                    value = parsed;
                    return true;
                }
            }
        }
        catch
        {
            // Ignore damaged session cache entry
        }
        value = default;
        return false;
    }

    public void StoreJson<T>(string key, T value)
    {
        if (value is null) return;
        _memObjects[key] = value;
        try
        {
            Directory.CreateDirectory(_jsonDir);
            var path = Path.Combine(_jsonDir, HashKey(key) + ".json");
            File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(value));
        }
        catch
        {
            // Memory cache remains populated even if temp disk write fails
        }
    }

    public bool TryGetBytes(string urlKey, out byte[]? bytes)
    {
        try
        {
            var path = Path.Combine(_imgDir, HashKey(urlKey) + ".bin");
            if (File.Exists(path))
            {
                var data = File.ReadAllBytes(path);
                if (data.Length > 0)
                {
                    bytes = data;
                    return true;
                }
            }
        }
        catch
        {
            // Ignore unreadable session image cache entry
        }
        bytes = null;
        return false;
    }

    public void StoreBytes(string urlKey, byte[] data)
    {
        if (data.Length == 0) return;
        try
        {
            Directory.CreateDirectory(_imgDir);
            var path = Path.Combine(_imgDir, HashKey(urlKey) + ".bin");
            File.WriteAllBytes(path, data);
        }
        catch
        {
            // Non-fatal
        }
    }

    /// <summary>
    /// Removes all session JSON and image cache artifacts cleanly when the application closes.
    /// Never touches settings, notes, or user hash tables.
    /// </summary>
    public void ClearOnExit()
    {
        _memObjects.Clear();
        SafeDeleteDirectory(_rootDir);
    }

    private static string HashKey(string raw)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(hash[..16]).ToLowerInvariant();
    }

    private static void SafeDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
            // Ignore transient file locks on exit
        }
    }
}
