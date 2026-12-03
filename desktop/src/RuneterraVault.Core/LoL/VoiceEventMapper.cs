namespace RuneterraVault.Core.LoL;

public sealed record MappedVoiceLine(
    uint WemId,
    string FileName,
    string Champion,
    string Skin,
    string Locale,
    string AudioCategory,   // VO / SFX / Music
    string SemanticGroup,   // Attack, Move, Joke, Taunt, Dance, Laugh, Recall, Death, Kill, Spell, BanPick, FirstEncounter, Other
    IReadOnlyList<string> EventNames,
    string SourceWadPath,
    string ContainerEntryPath,
    int StreamIndex,
    int FormatTag,
    string CodecName,
    int SizeBytes)
{
    public string PrimaryEventName => EventNames.Count > 0 ? EventNames[0] : $"wem_{WemId}";
    public string EventSummary => EventNames.Count > 0 ? string.Join(", ", EventNames) : "(未命中事件映射)";
    public string SemanticExportName =>
        EventNames.Count > 0
            ? $"{WadScanner.SanitizeSegment(EventNames[0])}__{WemId}"
            : WemId.ToString();
}

public sealed record VoiceMappingReport(
    string Champion,
    string Skin,
    string Locale,
    int TotalWems,
    int MappedWems,
    int TotalEvents,
    IReadOnlyList<MappedVoiceLine> Lines)
{
    public double CoveragePercent => TotalWems == 0 ? 0 : MappedWems * 100.0 / TotalWems;
}

/// <summary>
/// Maps LoL champion/skin .bin audio events + _events.bnk HIRC object graphs
/// to concrete .wem streams inside .wpk/.bnk audio packages (following Virace/lol_extract_voice).
/// </summary>
public static class VoiceEventMapper
{
    public static VoiceMappingReport MapChampionSkinAudio(
        string championAlias,
        string skinLabel,
        string locale,
        ReadOnlyWadArchive baseWad,
        ReadOnlyWadArchive? localeWad,
        PropertyBinDocument skinBin,
        NameTable? names = null,
        bool includeSfx = false)
    {
        var meta = skinBin.ExtractSkinMetadata();
        var mergedHirc = new List<WwiseHircBank>();
        var allEvents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Collect all audio containers & events from BankUnits
        var audioContainers = new List<(string Category, string LogicalPath)>();
        foreach (var unit in meta.BankUnits)
        {
            bool isVo = unit.Category.Contains("VO", StringComparison.OrdinalIgnoreCase)
                     || unit.BankPaths.Any(p => p.Contains("_vo_", StringComparison.OrdinalIgnoreCase) || p.Contains("/vo/", StringComparison.OrdinalIgnoreCase));
            if (!includeSfx && !isVo) continue;

            foreach (var ev in unit.Events)
                allEvents.Add(ev);

            foreach (var rawPath in unit.BankPaths)
            {
                var norm = rawPath.Replace('\\', '/').ToLowerInvariant();
                audioContainers.Add((isVo ? "VO" : (string.IsNullOrWhiteSpace(unit.Category) ? "SFX" : unit.Category), norm));
                var localized = LocalizeBankPath(norm, locale);
                if (!string.Equals(localized, norm, StringComparison.OrdinalIgnoreCase))
                    audioContainers.Add((isVo ? "VO" : (string.IsNullOrWhiteSpace(unit.Category) ? "SFX" : unit.Category), localized));
            }
        }

        // Parse every *_events.bnk into HIRC graph
        var audioStreamSources = new List<(string Category, string Path, ReadOnlyWadArchive Wad, WwiseContainer Container)>();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (category, path) in audioContainers)
        {
            if (!seenPaths.Add(path)) continue;
            if (!TryReadEntry(path, localeWad, baseWad, out var bytes, out var ownerWad)) continue;

            if (path.EndsWith(".bnk", StringComparison.OrdinalIgnoreCase))
            {
                var hircBank = WwiseHircParser.ParseBnk(bytes);
                if (hircBank.Events.Count > 0 || hircBank.Sounds.Count > 0)
                    mergedHirc.Add(hircBank);
            }

            try
            {
                var container = WwiseContainer.Parse(bytes);
                if (container.Streams.Count > 0)
                    audioStreamSources.Add((category, path, ownerWad!, container));
            }
            catch
            {
                // Event-only BNKs can have zero DIDX/DATA streams
            }
        }

        // Fallback: if BIN bank paths didn't include localized _audio.wpk or _events.bnk explicitly,
        // scan named/hash entries in localeWad matching this champion/skin!
        if (audioStreamSources.Count == 0 && localeWad is not null)
        {
            foreach (var entry in localeWad.ReadEntries(names))
            {
                if (entry.Path is null) continue;
                if (entry.Extension is "bnk" or "wpk" &&
                    entry.Path.Contains(championAlias, StringComparison.OrdinalIgnoreCase))
                {
                    if (!seenPaths.Add(entry.Path)) continue;
                    var bytes = localeWad.ReadBytes(entry.Hash);
                    if (entry.Extension == "bnk")
                    {
                        var hircBank = WwiseHircParser.ParseBnk(bytes);
                        if (hircBank.Events.Count > 0 || hircBank.Sounds.Count > 0)
                            mergedHirc.Add(hircBank);
                    }
                    try
                    {
                        var container = WwiseContainer.Parse(bytes);
                        if (container.Streams.Count > 0)
                            audioStreamSources.Add(("VO", entry.Path, localeWad, container));
                    }
                    catch { }
                }
            }
        }

        // Build reverse map: WemId -> EventNames via BFS on HIRC graph
        var wemToEvents = BuildReverseEventMap(allEvents, mergedHirc);

        var lines = new List<MappedVoiceLine>();
        var seenWems = new HashSet<(uint WemId, string ContainerPath)>();
        foreach (var (category, containerPath, ownerWad, container) in audioStreamSources)
        {
            foreach (var stream in container.Streams)
            {
                if (!seenWems.Add((stream.WemId, containerPath))) continue;
                var events = wemToEvents.TryGetValue(stream.WemId, out var evList)
                    ? evList.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray()
                    : Array.Empty<string>();
                var semantic = ClassifySemanticGroup(events);
                lines.Add(new MappedVoiceLine(
                    stream.WemId,
                    stream.FileName,
                    championAlias,
                    skinLabel,
                    locale,
                    category,
                    semantic,
                    events,
                    ownerWad.FilePath,
                    containerPath,
                    stream.Index,
                    stream.FormatTag,
                    stream.CodecName,
                    stream.Length));
            }
        }

        var ordered = lines.OrderBy(l => l.SemanticGroup).ThenBy(l => l.PrimaryEventName).ThenBy(l => l.WemId).ToList();
        int mappedCount = ordered.Count(l => l.EventNames.Count > 0);
        return new VoiceMappingReport(championAlias, skinLabel, locale, ordered.Count, mappedCount, allEvents.Count, ordered);
    }

    public static Dictionary<uint, HashSet<string>> BuildReverseEventMap(IEnumerable<string> eventNames, IReadOnlyList<WwiseHircBank> banks)
    {
        var reverse = new Dictionary<uint, HashSet<string>>();
        if (banks.Count == 0) return reverse;

        foreach (var evName in eventNames)
        {
            uint evHash = PathHashing.HashWwiseEvent(evName);
            var wems = TraverseEventToWems(evHash, banks);
            foreach (var wemId in wems)
            {
                if (!reverse.TryGetValue(wemId, out var set))
                {
                    set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    reverse[wemId] = set;
                }
                set.Add(evName);
            }
        }
        return reverse;
    }

    private static HashSet<uint> TraverseEventToWems(uint eventId, IReadOnlyList<WwiseHircBank> banks)
    {
        var wems = new HashSet<uint>();
        var visited = new HashSet<uint>();
        var queue = new Queue<uint>();
        queue.Enqueue(eventId);

        while (queue.Count > 0)
        {
            uint id = queue.Dequeue();
            if (!visited.Add(id)) continue;

            foreach (var bank in banks)
            {
                if (bank.Events.TryGetValue(id, out var actions))
                    foreach (var a in actions) queue.Enqueue(a);

                if (bank.ActionTargets.TryGetValue(id, out var target))
                    queue.Enqueue(target);

                if (bank.Sounds.TryGetValue(id, out var sourceId))
                    wems.Add(sourceId);

                if (bank.Containers.TryGetValue(id, out var children))
                    foreach (var c in children) queue.Enqueue(c);

                if (bank.MusicTracks.TryGetValue(id, out var trackFiles))
                    foreach (var f in trackFiles) wems.Add(f);
            }
        }
        return wems;
    }

    public static string ClassifySemanticGroup(IReadOnlyList<string> events)
    {
        if (events.Count == 0) return "Unmapped";
        var joined = string.Join(" ", events).ToLowerInvariant();
        if (joined.Contains("joke")) return "Joke";
        if (joined.Contains("taunt")) return "Taunt";
        if (joined.Contains("dance")) return "Dance";
        if (joined.Contains("laugh")) return "Laugh";
        if (joined.Contains("recall")) return "Recall";
        if (joined.Contains("death")) return "Death";
        if (joined.Contains("kill")) return "Kill";
        if (joined.Contains("first") || joined.Contains("encounter") || joined.Contains("greeting")) return "Interaction";
        if (joined.Contains("attack")) return "Attack";
        if (joined.Contains("move")) return "Move";
        if (joined.Contains("spell") || joined.Contains("cast") || joined.Contains("passive") ||
            joined.Contains("basicattack") || joined.Contains("ultimate")) return "Ability";
        if (joined.Contains("select") || joined.Contains("ban") || joined.Contains("lobby")) return "Lobby";
        return "Other";
    }

    private static string LocalizeBankPath(string rawPath, string locale)
    {
        var norm = rawPath.Replace('\\', '/').ToLowerInvariant();
        var locLower = locale.ToLowerInvariant();
        if (!string.IsNullOrEmpty(locLower) && norm.Contains("/en_us/"))
            return norm.Replace("/en_us/", $"/{locLower}/");
        return norm;
    }

    private static bool TryReadEntry(string logicalPath, ReadOnlyWadArchive? primary, ReadOnlyWadArchive secondary, out byte[] bytes, out ReadOnlyWadArchive? owner)
    {
        if (primary is not null && primary.TryGetBytesByPath(logicalPath, out bytes))
        {
            owner = primary;
            return true;
        }
        if (secondary.TryGetBytesByPath(logicalPath, out bytes))
        {
            owner = secondary;
            return true;
        }
        bytes = Array.Empty<byte>();
        owner = null;
        return false;
    }
}
