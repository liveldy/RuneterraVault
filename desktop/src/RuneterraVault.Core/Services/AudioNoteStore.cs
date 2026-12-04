using System.Text.Json;
using System.Text.RegularExpressions;

namespace RuneterraVault.Core.Services;

/// <summary>
/// Persists editable voice notes per signed-in Holos account (or guest) locally under
/// AppData\RuneterraVault\notes\&lt;accountKey&gt;.json and synchronizes with the cloud server.
/// </summary>
public sealed partial class AudioNoteStore
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
    private readonly AppSettingsStore _settings;
    private readonly HolosAuthService _auth;
    private readonly VaultApiClient _api;
    private readonly object _lock = new();

    public AudioNoteStore(AppSettingsStore settings, HolosAuthService auth, VaultApiClient api)
    {
        _settings = settings;
        _auth = auth;
        _api = api;
    }

    public static string BuildNoteId(string champion, string locale, uint wemId)
    {
        var safeChamp = UnsafeIdChars().Replace(champion.Trim().ToLowerInvariant(), "_");
        var safeLoc = UnsafeIdChars().Replace(locale.Trim().ToLowerInvariant(), "_");
        return $"{safeChamp}_{safeLoc}_{wemId}";
    }

    public Dictionary<string, RemoteVoiceNoteRecord> LoadAll(string? accountKey = null)
    {
        var path = GetAccountFilePath(accountKey ?? _auth.ActiveAccountKey);
        lock (_lock)
        {
            try
            {
                if (!File.Exists(path)) return new Dictionary<string, RemoteVoiceNoteRecord>(StringComparer.OrdinalIgnoreCase);
                var list = JsonSerializer.Deserialize<List<RemoteVoiceNoteRecord>>(File.ReadAllText(path)) ?? new();
                var map = new Dictionary<string, RemoteVoiceNoteRecord>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in list)
                {
                    if (!string.IsNullOrWhiteSpace(item.Id))
                        map[item.Id] = item;
                }
                return map;
            }
            catch
            {
                return new Dictionary<string, RemoteVoiceNoteRecord>(StringComparer.OrdinalIgnoreCase);
            }
        }
    }

    public IReadOnlyList<RemoteVoiceNoteRecord> ListOrdered(string? accountKey = null) =>
        LoadAll(accountKey).Values
            .Where(x => !string.IsNullOrWhiteSpace(x.Note))
            .OrderByDescending(x => x.UpdatedAt, StringComparer.Ordinal)
            .ToList();

    public RemoteVoiceNoteRecord UpsertLocal(
        string champion,
        string skin,
        string locale,
        string eventName,
        uint wemId,
        string noteText,
        string source = "manual",
        string? accountKey = null)
    {
        var key = accountKey ?? _auth.ActiveAccountKey;
        var id = BuildNoteId(champion, locale, wemId);
        var map = LoadAll(key);
        var record = new RemoteVoiceNoteRecord
        {
            Id = id,
            Champion = champion,
            Skin = skin,
            Locale = locale,
            EventName = eventName,
            WemId = wemId.ToString(),
            Note = noteText.Trim(),
            Source = source,
            UpdatedAt = DateTime.UtcNow.ToString("O")
        };

        if (string.IsNullOrWhiteSpace(record.Note))
            map.Remove(id);
        else
            map[id] = record;

        WriteAll(key, map.Values);
        return record;
    }

    public RemoteVoiceNoteRecord DeleteLocal(
        string champion,
        string locale,
        uint wemId,
        string? accountKey = null) =>
        UpsertLocal(champion, "", locale, "", wemId, "", "deleted", accountKey);

    public async Task<(int Pushed, int Pulled, int TotalLocal)> SyncWithCloudAsync(CancellationToken ct = default)
    {
        var key = _auth.ActiveAccountKey;
        var localMap = LoadAll(key);
        if (!_auth.IsSignedIn)
            return (0, 0, localMap.Values.Count(x => !string.IsNullOrWhiteSpace(x.Note)));

        int pushed = 0;
        var toPush = localMap.Values.Where(v => !string.IsNullOrWhiteSpace(v.Note)).ToList();
        if (toPush.Count > 0)
        {
            // Push in chunks of 100
            for (int i = 0; i < toPush.Count; i += 100)
            {
                var batch = toPush.Skip(i).Take(100).ToList();
                if (await _api.UpsertVoiceNotesAsync(batch, ct).ConfigureAwait(false))
                    pushed += batch.Count;
            }
        }

        int pulled = 0;
        var remoteItems = await _api.ListVoiceNotesAsync(ct: ct).ConfigureAwait(false);
        foreach (var rem in remoteItems)
        {
            if (string.IsNullOrWhiteSpace(rem.Id) || string.IsNullOrWhiteSpace(rem.Note)) continue;
            if (!localMap.TryGetValue(rem.Id, out var cur) ||
                string.Compare(rem.UpdatedAt, cur.UpdatedAt, StringComparison.Ordinal) > 0)
            {
                localMap[rem.Id] = rem;
                pulled++;
            }
        }
        if (pulled > 0)
            WriteAll(key, localMap.Values);

        return (pushed, pulled, localMap.Values.Count(x => !string.IsNullOrWhiteSpace(x.Note)));
    }

    private string GetAccountFilePath(string accountKey)
    {
        var safeKey = UnsafeIdChars().Replace(accountKey.Trim(), "_");
        if (string.IsNullOrWhiteSpace(safeKey)) safeKey = "guest";
        return Path.Combine(_settings.NotesDirectory, $"{safeKey}.json");
    }

    private void WriteAll(string accountKey, IEnumerable<RemoteVoiceNoteRecord> records)
    {
        var path = GetAccountFilePath(accountKey);
        lock (_lock)
        {
            Directory.CreateDirectory(_settings.NotesDirectory);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(records.Where(r => !string.IsNullOrWhiteSpace(r.Note)).ToList(), JsonOpts));
            File.Move(tmp, path, overwrite: true);
        }
    }

    [GeneratedRegex("[^a-zA-Z0-9._-]")]
    private static partial Regex UnsafeIdChars();
}
