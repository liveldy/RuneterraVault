using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace RuneterraVault.Core.Services;

public sealed record SgpServerDescriptor(
    string SgpServerId,
    string SubId,
    string NameZh,
    string MatchHistoryBaseUrl,
    string CommonBaseUrl,
    bool IsTencent);

/// <summary>
/// Read-only official Riot / Tencent SGP (Service Gateway Proxy) client + LCU fallback.
/// Uses the running official LoL client's session tokens strictly to query match history &amp; ranked stats.
/// </summary>
public sealed class SgpMatchClient : IDisposable
{
    private readonly LeagueClientLcuService _lcu;
    private readonly HttpClient _http;

    public static readonly IReadOnlyList<SgpServerDescriptor> Servers =
    [
        new("TENCENT_HN1", "HN1", "艾欧尼亚", "https://hn1-k8s-sgp.lol.qq.com:21019", "https://hn1-k8s-sgp.lol.qq.com:21019", true),
        new("TENCENT_HN10", "HN10", "黑色玫瑰", "https://hn10-k8s-sgp.lol.qq.com:21019", "https://hn10-k8s-sgp.lol.qq.com:21019", true),
        new("TENCENT_TJ100", "TJ100", "联盟一区", "https://tj100-sgp.lol.qq.com:21019", "https://tj100-sgp.lol.qq.com:21019", true),
        new("TENCENT_TJ101", "TJ101", "联盟二区", "https://tj101-sgp.lol.qq.com:21019", "https://tj101-sgp.lol.qq.com:21019", true),
        new("TENCENT_NJ100", "NJ100", "联盟三区", "https://nj100-sgp.lol.qq.com:21019", "https://nj100-sgp.lol.qq.com:21019", true),
        new("TENCENT_GZ100", "GZ100", "联盟四区", "https://gz100-sgp.lol.qq.com:21019", "https://gz100-sgp.lol.qq.com:21019", true),
        new("TENCENT_CQ100", "CQ100", "联盟五区", "https://cq100-sgp.lol.qq.com:21019", "https://cq100-sgp.lol.qq.com:21019", true),
        new("TENCENT_BGP2", "BGP2", "峡谷之巅", "https://bgp2-k8s-sgp.lol.qq.com:21019", "https://bgp2-k8s-sgp.lol.qq.com:21019", true),
        new("TW2", "TW2", "台服 TW2", "https://tw2-red.lol.sgp.pvp.net", "https://tw2-red.lol.sgp.pvp.net", false),
        new("SG2", "SG2", "新加坡 SG2", "https://sg2-red.lol.sgp.pvp.net", "https://sg2-red.lol.sgp.pvp.net", false),
        new("JP1", "JP1", "日服 JP1", "https://jp1-red.lol.sgp.pvp.net", "https://jp1-red.lol.sgp.pvp.net", false),
        new("KR", "KR", "韩服 KR", "https://kr-red.lol.sgp.pvp.net", "https://kr-red.lol.sgp.pvp.net", false),
        new("NA1", "NA1", "美服 NA1", "https://usw2-red.lol.sgp.pvp.net", "https://usw2-red.lol.sgp.pvp.net", false),
        new("EUW1", "EUW1", "欧西 EUW1", "https://euw1-red.lol.sgp.pvp.net", "https://euw1-red.lol.sgp.pvp.net", false)
    ];

    public static SgpServerDescriptor ResolveServer(string? platformOrServerId)
    {
        if (string.IsNullOrWhiteSpace(platformOrServerId)) return Servers[0];
        var key = platformOrServerId.Trim().ToUpperInvariant();
        if (key == "CN") return Servers[0];
        return Servers.FirstOrDefault(s =>
                   string.Equals(s.SgpServerId, key, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(s.SubId, key, StringComparison.OrdinalIgnoreCase))
               ?? Servers.FirstOrDefault(s => key.Contains(s.SubId, StringComparison.OrdinalIgnoreCase))
               ?? Servers[0];
    }

    public SgpMatchClient(LeagueClientLcuService lcu)
    {
        _lcu = lcu;
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.All
        };
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(25) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("LeagueOfLegendsClient/16.23 (rcp-be-lol-match-history)");
    }

    public string? LastError { get; private set; }

    /// <summary>
    /// Queries a CN/local summoner profile &amp; recent 20 matches using running LCU + SGP tokens.
    /// Pass "me" or empty to inspect the currently logged-in LoL client summoner.
    /// </summary>
    public async Task<MetaSummonerProfileResponse?> QuerySummonerProfileAsync(
        string riotIdOrName,
        string? preferredSgpServerId,
        IReadOnlyList<MetaChampionCatalogEntry> catalog,
        string patchVersion,
        CancellationToken ct = default)
    {
        LastError = null;
        var connected = await _lcu.TryConnectAnyAsync(ct).ConfigureAwait(false);
        if (!connected)
        {
            LastError = "未检测到运行中的英雄联盟客户端或 Riot Client：国服 SGP 战绩接口需读取本地客户端会话令牌，请先启动并登录英雄联盟客户端后重试。";
            return null;
        }

        var platformId = await _lcu.GetPlatformIdAsync(ct).ConfigureAwait(false);
        var srv = ResolveServer(string.IsNullOrWhiteSpace(preferredSgpServerId) ? platformId : preferredSgpServerId);
        var ver = NormalizeDDragonVersion(patchVersion);

        string puuid = "";
        string gameName = "";
        string tagLine = "";
        int level = 0;
        int iconId = 0;
        var query = (riotIdOrName ?? "").Trim();

        // 1. Try LCU endpoints if direct LCU lockfile/cmdline is accessible
        if (_lcu.IsLcuConnected)
        {
            JsonElement? summonerEl = string.IsNullOrEmpty(query) || string.Equals(query, "me", StringComparison.OrdinalIgnoreCase) || string.Equals(query, "self", StringComparison.OrdinalIgnoreCase)
                ? await _lcu.GetCurrentSummonerAsync(ct).ConfigureAwait(false)
                : query.Contains('#')
                    ? await _lcu.ResolveSummonerAliasAsync(query[..query.IndexOf('#')].Trim(), query[(query.IndexOf('#') + 1)..].Trim(), ct).ConfigureAwait(false)
                    : await _lcu.LookupSummonerAsync(query, ct).ConfigureAwait(false);

            if (summonerEl is { ValueKind: JsonValueKind.Object } sumObj)
            {
                puuid = Str(sumObj, "puuid");
                gameName = Str(sumObj, "gameName");
                tagLine = Str(sumObj, "tagLine");
                if (string.IsNullOrWhiteSpace(gameName)) gameName = Str(sumObj, "displayName");
                level = Int(sumObj, "summonerLevel");
                if (level <= 0) level = Int(sumObj, "level");
                iconId = Int(sumObj, "profileIconId");
            }
        }

        // 2. Non-admin Riot Client + Tencent SGP resolution fallback (essential on WeGame elevated LCU)
        if (string.IsNullOrWhiteSpace(puuid) && _lcu.IsRiotClientConnected)
        {
            if (string.IsNullOrEmpty(query) || string.Equals(query, "me", StringComparison.OrdinalIgnoreCase) || string.Equals(query, "self", StringComparison.OrdinalIgnoreCase))
            {
                var me = await _lcu.GetRiotClientAuthSummaryAsync(ct).ConfigureAwait(false);
                if (me is not null)
                {
                    puuid = me.Puuid;
                    gameName = me.GameName;
                    tagLine = me.TagLine;
                    if (string.IsNullOrWhiteSpace(preferredSgpServerId) && !string.IsNullOrWhiteSpace(me.PlatformId))
                        srv = ResolveServer(me.PlatformId);
                }
            }
            else if (query.Contains('#'))
            {
                var idx = query.IndexOf('#');
                gameName = query[..idx].Trim();
                tagLine = query[(idx + 1)..].Trim();
                puuid = await _lcu.LookupPuuidByRiotIdViaRiotClientAsync(gameName, tagLine, ct).ConfigureAwait(false) ?? "";
            }
            else
            {
                // Fallback attempt: bare name without #tag or auto-resolve current user if matching name
                var me = await _lcu.GetRiotClientAuthSummaryAsync(ct).ConfigureAwait(false);
                if (me is not null && string.Equals(me.GameName, query, StringComparison.OrdinalIgnoreCase))
                {
                    puuid = me.Puuid;
                    gameName = me.GameName;
                    tagLine = me.TagLine;
                }
            }
        }

        if (string.IsNullOrWhiteSpace(puuid))
        {
            LastError = $"未在 {srv.NameZh} 客户端检索到召唤师「{riotIdOrName}」，请输入完整的 国服ID#数字标签（如 奇迹行者还在刷野#45389）或输入「me」查询当前登录账号。";
            return null;
        }

        if (level <= 0 || iconId <= 0)
        {
            var sgpInfo = await FetchSgpSummonerSummaryAsync(puuid, srv, ct).ConfigureAwait(false);
            if (sgpInfo is { ValueKind: JsonValueKind.Object } infoObj)
            {
                if (level <= 0) level = Math.Max(Int(infoObj, "level"), Int(infoObj, "summonerLevel"));
                if (iconId <= 0) iconId = Int(infoObj, "profileIconId");
                if (string.IsNullOrWhiteSpace(gameName)) gameName = Str(infoObj, "name");
            }
        }

        var fullRiotId = !string.IsNullOrWhiteSpace(tagLine) ? $"{gameName}#{tagLine}" : gameName;
        if (string.IsNullOrWhiteSpace(fullRiotId)) fullRiotId = puuid[..Math.Min(12, puuid.Length)];

        var ranksTask = FetchRanksAsync(puuid, srv, ct);
        var matchesTask = FetchMatchEntriesAsync(puuid, srv, catalog, ver, 20, ct);
        await Task.WhenAll(ranksTask, matchesTask).ConfigureAwait(false);

        var ranks = ranksTask.Result;
        var matches = matchesTask.Result;
        if (string.IsNullOrWhiteSpace(gameName) && matches.Count > 0)
        {
            var firstFocus = matches[0].Focus;
            if (!string.IsNullOrWhiteSpace(firstFocus.RiotId)) fullRiotId = firstFocus.RiotId;
        }
        var topChamps = AggregateTopChampions(matches);

        var profile = new MetaSummonerProfileResponse
        {
            RiotId = fullRiotId,
            GameName = gameName,
            TagLine = tagLine,
            Region = $"cn:{srv.SubId}",
            RegionZh = $"国服 · {srv.NameZh}",
            Level = level,
            ProfileIconUrl = iconId > 0 ? $"https://ddragon.leagueoflegends.com/cdn/{ver}/img/profileicon/{iconId}.png" : "",
            Ranks = ranks,
            TopChampions = topChamps,
            RecentMatches = matches,
            UpdatedAt = DateTime.Now.ToString("HH:mm:ss")
        };
        MatchEloAdvisor.ApplyProfileSummary(profile);
        return profile;
    }

    public async Task<JsonElement?> FetchSgpSummonerSummaryAsync(string puuid, SgpServerDescriptor srv, CancellationToken ct = default)
    {
        var map = await FetchSgpSummonerSummariesAsync(new[] { puuid }, srv, ct).ConfigureAwait(false);
        return map.TryGetValue(puuid, out var el) ? el : null;
    }

    public async Task<Dictionary<string, JsonElement>> FetchSgpSummonerSummariesAsync(
        IEnumerable<string> puuids,
        SgpServerDescriptor srv,
        CancellationToken ct = default)
    {
        var result = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        var validIds = puuids.Where(p => !string.IsNullOrWhiteSpace(p) && !p.StartsWith("00000000")).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (validIds.Count == 0) return result;
        var tok = await _lcu.GetEntitlementsAccessTokenAsync(ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(tok)) return result;
        var url = $"{srv.CommonBaseUrl}/summoner-ledge/v1/regions/{Uri.EscapeDataString(srv.SubId)}/summoners/puuids";
        var arr = await PostSgpJsonAsync(url, tok, validIds, ct).ConfigureAwait(false);
        if (arr is { ValueKind: JsonValueKind.Array } list)
        {
            foreach (var item in list.EnumerateArray())
            {
                var pid = Str(item, "puuid");
                if (!string.IsNullOrWhiteSpace(pid))
                    result[pid] = item.Clone();
            }
        }
        return result;
    }

    public async Task<List<MetaSummonerMatchEntry>> FetchMatchEntriesAsync(
        string puuid,
        SgpServerDescriptor srv,
        IReadOnlyList<MetaChampionCatalogEntry> catalog,
        string patchVersion,
        int count = 20,
        CancellationToken ct = default)
    {
        var ver = NormalizeDDragonVersion(patchVersion);
        var entitlements = await _lcu.GetEntitlementsAccessTokenAsync(ct).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(entitlements))
        {
            foreach (var tryCount in count > 10 ? new[] { count, 10 } : new[] { count })
            {
                var sgpUrl = $"{srv.MatchHistoryBaseUrl}/match-history-query/v1/products/lol/player/{Uri.EscapeDataString(puuid)}/SUMMARY?startIndex=0&count={tryCount}";
                var sgpJson = await GetSgpJsonAsync(sgpUrl, entitlements, ct).ConfigureAwait(false);
                if (sgpJson is { ValueKind: JsonValueKind.Object } root &&
                    root.TryGetProperty("games", out var gamesArr) &&
                    gamesArr.ValueKind == JsonValueKind.Array &&
                    gamesArr.GetArrayLength() > 0)
                {
                    return ParseSgpGamesArray(gamesArr, puuid, catalog, ver);
                }
            }
        }

        // LCU built-in fallback
        var lcuMatches = await _lcu.GetLcuMatchHistoryAsync(puuid, 0, Math.Max(0, count - 1), ct).ConfigureAwait(false);
        if (lcuMatches is { ValueKind: JsonValueKind.Object } lcuRoot &&
            lcuRoot.TryGetProperty("games", out var gamesNode) &&
            gamesNode.TryGetProperty("games", out var lcuArr) &&
            lcuArr.ValueKind == JsonValueKind.Array)
        {
            return ParseLcuGamesArray(lcuArr, puuid, catalog, ver);
        }

        return new List<MetaSummonerMatchEntry>();
    }

    public async Task<List<MetaSummonerRankEntry>> FetchRanksAsync(
        string puuid,
        SgpServerDescriptor srv,
        CancellationToken ct = default)
    {
        var tokens = new List<string>();
        var accessTok = await _lcu.GetEntitlementsAccessTokenAsync(ct).ConfigureAwait(false);
        var leagueTok = await _lcu.GetLeagueSessionTokenAsync(ct).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(accessTok)) tokens.Add(accessTok);
        if (!string.IsNullOrWhiteSpace(leagueTok) && !tokens.Contains(leagueTok)) tokens.Add(leagueTok);

        foreach (var tok in tokens)
        {
            var url = $"{srv.CommonBaseUrl}/leagues-ledge/v2/rankedStats/puuid/{Uri.EscapeDataString(puuid)}";
            var json = await GetSgpJsonAsync(url, tok, ct).ConfigureAwait(false);
            if (json is { ValueKind: JsonValueKind.Object } obj &&
                obj.TryGetProperty("queues", out var qs) &&
                qs.ValueKind == JsonValueKind.Array)
            {
                var list = ParseRankedQueues(qs);
                if (list.Count > 0) return list;
            }
        }

        if (_lcu.IsLcuConnected)
        {
            var lcuRanked = await _lcu.GetRankedStatsAsync(puuid, ct).ConfigureAwait(false);
            if (lcuRanked is { ValueKind: JsonValueKind.Object } rObj &&
                rObj.TryGetProperty("queues", out var rQs) &&
                rQs.ValueKind == JsonValueKind.Array)
            {
                return ParseRankedQueues(rQs);
            }
        }

        return new List<MetaSummonerRankEntry>();
    }

    private async Task<JsonElement?> PostSgpJsonAsync(string url, string bearerToken, object payload, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, url);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            req.Content = JsonContent.Create(payload);
            using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            return await resp.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
    }

    private async Task<JsonElement?> GetSgpJsonAsync(string url, string bearerToken, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            return await resp.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
    }

    private static List<MetaSummonerRankEntry> ParseRankedQueues(JsonElement queues)
    {
        var list = new List<MetaSummonerRankEntry>();
        foreach (var q in queues.EnumerateArray())
        {
            var qt = Str(q, "queueType");
            if (string.IsNullOrWhiteSpace(qt) || qt.Contains("TFT", StringComparison.OrdinalIgnoreCase)) continue;
            var tier = Str(q, "tier");
            if (string.IsNullOrWhiteSpace(tier) || tier == "NONE" || tier == "UNRANKED") continue;

            var wins = Int(q, "wins");
            var losses = Int(q, "losses");
            var total = wins + losses;
            var wr = total > 0 ? Math.Round(wins * 100.0 / total, 1) : 0;
            var tierKey = tier.ToLowerInvariant();
            var div = Str(q, "division");
            if (string.IsNullOrWhiteSpace(div) || div == "NA") div = Str(q, "rank");
            if (div == "NA" || div == "NONE") div = "";
            list.Add(new MetaSummonerRankEntry
            {
                QueueType = TranslateQueueType(qt),
                Tier = TranslateTierName(tier),
                Division = div,
                Lp = Int(q, "leaguePoints"),
                Wins = wins,
                Losses = losses,
                WinRate = wr,
                TierIconUrl = $"https://raw.communitydragon.org/latest/plugins/rcp-fe-lol-shared-components/global/default/images/{tierKey}.png"
            });
        }
        return list;
    }

    private static List<MetaSummonerMatchEntry> ParseSgpGamesArray(
        JsonElement gamesArr,
        string focusPuuid,
        IReadOnlyList<MetaChampionCatalogEntry> catalog,
        string ddVer)
    {
        var champMap = catalog
            .GroupBy(c => c.ChampionId)
            .ToDictionary(g => g.Key, g => g.First());
        var entries = new List<MetaSummonerMatchEntry>();

        foreach (var g in gamesArr.EnumerateArray())
        {
            if (!g.TryGetProperty("json", out var j) || j.ValueKind != JsonValueKind.Object)
                j = g;

            var gameId = j.TryGetProperty("gameId", out var gidEl) ? gidEl.ToString() : Str(g, "metadata", "matchId");
            var queueId = Int(j, "queueId");
            var duration = Int(j, "gameDuration");
            if (duration > 100000) duration /= 1000;
            var creationMs = j.TryGetProperty("gameCreation", out var crEl) && crEl.TryGetInt64(out var ms) ? ms : 0;
            var createdAt = creationMs > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(creationMs).ToLocalTime().ToString("MM-dd HH:mm") : "";

            var participants = new List<MetaSummonerMatchParticipant>();
            if (j.TryGetProperty("participants", out var pArr) && pArr.ValueKind == JsonValueKind.Array)
            {
                // Compute per-team totals so Akari-style OP score estimates work accurately
                var rawList = pArr.EnumerateArray().ToList();
                var teamDmg = new Dictionary<int, double>();
                var teamKills = new Dictionary<int, double>();
                var teamGold = new Dictionary<int, double>();
                var teamTaken = new Dictionary<int, double>();
                var teamHeal = new Dictionary<int, double>();
                foreach (var p in rawList)
                {
                    var tid = Int(p, "teamId");
                    teamDmg[tid] = teamDmg.GetValueOrDefault(tid) + Int(p, "totalDamageDealtToChampions");
                    teamKills[tid] = teamKills.GetValueOrDefault(tid) + Int(p, "kills");
                    teamGold[tid] = teamGold.GetValueOrDefault(tid) + Int(p, "goldEarned");
                    teamTaken[tid] = teamTaken.GetValueOrDefault(tid) + Int(p, "totalDamageTaken");
                    teamHeal[tid] = teamHeal.GetValueOrDefault(tid) + Int(p, "totalHeal");
                }

                foreach (var p in rawList)
                {
                    var tid = Int(p, "teamId");
                    var cid = Int(p, "championId");
                    champMap.TryGetValue(cid, out var cEntry);
                    var key = cEntry?.Key ?? Str(p, "championName");
                    var nameZh = cEntry?.NameZh ?? key;

                    var rName = Str(p, "riotIdGameName");
                    var rTag = Str(p, "riotIdTagline");
                    if (string.IsNullOrWhiteSpace(rTag)) rTag = Str(p, "riotIdTagLine");
                    var riotId = $"{rName}#{rTag}".Trim('#');
                    if (string.IsNullOrWhiteSpace(riotId))
                        riotId = Str(p, "summonerName");

                    var k = Int(p, "kills");
                    var d = Int(p, "deaths");
                    var a = Int(p, "assists");
                    var cs = Int(p, "totalMinionsKilled") + Int(p, "neutralMinionsKilled");
                    var dmg = Int(p, "totalDamageDealtToChampions");
                    var gold = Int(p, "goldEarned");
                    var win = Bool(p, "win");
                    var mins = Math.Max(1.0, duration / 60.0);
                    var akariScore = MatchEloAdvisor.ComputeAkariGameScore(
                        k, d, a, win,
                        dmg / Math.Max(1.0, teamDmg.GetValueOrDefault(tid)),
                        Int(p, "totalDamageTaken") / Math.Max(1.0, teamTaken.GetValueOrDefault(tid)),
                        Int(p, "totalHeal") / Math.Max(1.0, teamHeal.GetValueOrDefault(tid)),
                        cs / mins,
                        gold / Math.Max(1.0, teamGold.GetValueOrDefault(tid)),
                        (k + a) / Math.Max(1.0, teamKills.GetValueOrDefault(tid)),
                        Int(p, "visionScore") / Math.Max(1.0, mins));

                    var items = new List<MetaEntityIconRef>();
                    for (int slot = 0; slot <= 5; slot++)
                    {
                        var itemId = Int(p, $"item{slot}");
                        if (itemId > 0)
                        {
                            items.Add(new MetaEntityIconRef
                            {
                                Id = itemId,
                                NameZh = $"装备 #{itemId}",
                                IconUrl = $"https://ddragon.leagueoflegends.com/cdn/{ddVer}/img/item/{itemId}.png"
                            });
                        }
                    }

                    var spells = new List<MetaEntityIconRef>();
                    foreach (var spSlot in new[] { "spell1Id", "spell2Id" })
                    {
                        var spId = Int(p, spSlot);
                        if (SpellFileMap.TryGetValue(spId, out var spFile))
                        {
                            spells.Add(new MetaEntityIconRef
                            {
                                Id = spId,
                                NameZh = spFile,
                                IconUrl = $"https://ddragon.leagueoflegends.com/cdn/{ddVer}/img/spell/{spFile}.png"
                            });
                        }
                    }

                    var penta = Int(p, "pentaKills");
                    var quadra = Int(p, "quadraKills");
                    var triple = Int(p, "tripleKills");
                    var multiLabel = penta > 0 ? "五杀" : quadra > 0 ? "四杀" : triple > 0 ? "三杀" : "";
                    var dmgShare = Math.Round(dmg * 100.0 / Math.Max(1.0, teamDmg.GetValueOrDefault(tid)), 1);
                    var kpPct = Math.Round((k + a) * 100.0 / Math.Max(1.0, teamKills.GetValueOrDefault(tid)), 1);
                    var csMin = Math.Round(cs / mins, 1);
                    var dpm = (int)Math.Round(dmg / mins);
                    var gpm = (int)Math.Round(gold / mins);

                    participants.Add(new MetaSummonerMatchParticipant
                    {
                        RiotId = riotId,
                        TeamKey = tid == 200 ? "RED" : "BLUE",
                        Position = Str(p, "teamPosition"),
                        PositionZh = TranslatePos(Str(p, "teamPosition")),
                        ChampionId = cid,
                        ChampionKey = key,
                        ChampionNameZh = nameZh,
                        ChampionIconUrl = !string.IsNullOrWhiteSpace(key)
                            ? $"https://ddragon.leagueoflegends.com/cdn/{ddVer}/img/champion/{key}.png"
                            : "",
                        Level = Int(p, "champLevel"),
                        Kills = k,
                        Deaths = d,
                        Assists = a,
                        Cs = cs,
                        Damage = dmg,
                        Gold = gold,
                        DamageTaken = Int(p, "totalDamageTaken"),
                        VisionScore = Int(p, "visionScore"),
                        KillParticipation = kpPct,
                        DamageShare = dmgShare,
                        CsPerMin = csMin,
                        DamagePerMin = dpm,
                        GoldPerMin = gpm,
                        MultiKillLabel = multiLabel,
                        OpScore = Math.Round(akariScore, 1),
                        Result = win ? "WIN" : "LOSE",
                        Items = items,
                        Spells = spells
                    });
                }

                // Assign relative rank #1..#10 plus MVP (win #1) and SVP (lose #1)
                var rankedOrder = participants.OrderByDescending(x => x.OpScore).ToList();
                for (int rIdx = 0; rIdx < rankedOrder.Count; rIdx++)
                    rankedOrder[rIdx].OpScoreRank = rIdx + 1;
                var mvp = participants.Where(x => x.Result == "WIN").OrderByDescending(x => x.OpScore).FirstOrDefault();
                if (mvp is not null) mvp.IsMvp = true;
                var svp = participants.Where(x => x.Result == "LOSE").OrderByDescending(x => x.OpScore).FirstOrDefault();
                if (svp is not null) svp.IsSvp = true;
            }

            MetaSummonerMatchParticipant? focus = null;
            if (j.TryGetProperty("participants", out var pArr2) && pArr2.ValueKind == JsonValueKind.Array)
            {
                int i = 0;
                foreach (var p in pArr2.EnumerateArray())
                {
                    if (string.Equals(Str(p, "puuid"), focusPuuid, StringComparison.OrdinalIgnoreCase) && i < participants.Count)
                    {
                        focus = participants[i];
                        break;
                    }
                    i++;
                }
            }
            focus ??= participants.FirstOrDefault() ?? new MetaSummonerMatchParticipant();
            var res = duration > 0 && duration < 240 ? "REMAKE" : focus.Result;

            entries.Add(new MetaSummonerMatchEntry
            {
                GameId = gameId,
                CreatedAt = createdAt,
                GameType = TranslateQueueId(queueId),
                GameMap = queueId == 450 || queueId == 2400 ? "嚎哭深渊" : "召唤师峡谷",
                DurationSec = duration,
                AverageTier = TranslateQueueId(queueId),
                Result = res,
                Focus = focus,
                Participants = participants
            });
        }
        return entries;
    }

    private static List<MetaSummonerMatchEntry> ParseLcuGamesArray(
        JsonElement lcuArr,
        string focusPuuid,
        IReadOnlyList<MetaChampionCatalogEntry> catalog,
        string ddVer)
    {
        var champMap = catalog
            .GroupBy(c => c.ChampionId)
            .ToDictionary(g => g.Key, g => g.First());
        var list = new List<MetaSummonerMatchEntry>();

        foreach (var g in lcuArr.EnumerateArray())
        {
            var gameId = g.TryGetProperty("gameId", out var gidEl) ? gidEl.ToString() : "";
            var queueId = Int(g, "queueId");
            var duration = Int(g, "gameDuration");
            var createdAt = g.TryGetProperty("gameCreationDate", out var cd) ? cd.GetString() ?? "" : "";
            if (createdAt.Length >= 16) createdAt = createdAt[5..16].Replace('T', ' ');

            var participants = new List<MetaSummonerMatchParticipant>();
            var idMap = new Dictionary<int, string>();
            if (g.TryGetProperty("participantIdentities", out var idArr) && idArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var idNode in idArr.EnumerateArray())
                {
                    var pid = Int(idNode, "participantId");
                    if (idNode.TryGetProperty("player", out var pl))
                    {
                        var rid = $"{Str(pl, "gameName")}#{Str(pl, "tagLine")}".Trim('#');
                        if (string.IsNullOrWhiteSpace(rid)) rid = Str(pl, "summonerName");
                        idMap[pid] = rid;
                    }
                }
            }

            if (g.TryGetProperty("participants", out var pArr) && pArr.ValueKind == JsonValueKind.Array)
            {
                var lcuList = pArr.EnumerateArray().ToList();
                var teamDmg = new Dictionary<int, double>();
                var teamKills = new Dictionary<int, double>();
                foreach (var p in lcuList)
                {
                    if (!p.TryGetProperty("stats", out var st) || st.ValueKind != JsonValueKind.Object) continue;
                    var tid = Int(p, "teamId");
                    teamDmg[tid] = teamDmg.GetValueOrDefault(tid) + Int(st, "totalDamageDealtToChampions");
                    teamKills[tid] = teamKills.GetValueOrDefault(tid) + Int(st, "kills");
                }
                double mins = Math.Max(1.0, duration / 60.0);

                foreach (var p in lcuList)
                {
                    var pid = Int(p, "participantId");
                    var tid = Int(p, "teamId");
                    var cid = Int(p, "championId");
                    champMap.TryGetValue(cid, out var ce);
                    var key = ce?.Key ?? "";
                    var nameZh = ce?.NameZh ?? $"英雄 #{cid}";
                    if (!p.TryGetProperty("stats", out var st) || st.ValueKind != JsonValueKind.Object) continue;

                    var k = Int(st, "kills");
                    var d = Int(st, "deaths");
                    var a = Int(st, "assists");
                    var win = Bool(st, "win");
                    var cs = Int(st, "totalMinionsKilled") + Int(st, "neutralMinionsKilled");
                    var dmg = Int(st, "totalDamageDealtToChampions");
                    var gold = Int(st, "goldEarned");
                    var penta = Int(st, "pentaKills");
                    var quadra = Int(st, "quadraKills");
                    var triple = Int(st, "tripleKills");
                    var multiLabel = penta > 0 ? "五杀" : quadra > 0 ? "四杀" : triple > 0 ? "三杀" : "";

                    var items = new List<MetaEntityIconRef>();
                    for (int slot = 0; slot <= 5; slot++)
                    {
                        var iid = Int(st, $"item{slot}");
                        if (iid > 0)
                            items.Add(new MetaEntityIconRef { Id = iid, IconUrl = $"https://ddragon.leagueoflegends.com/cdn/{ddVer}/img/item/{iid}.png" });
                    }

                    participants.Add(new MetaSummonerMatchParticipant
                    {
                        RiotId = idMap.GetValueOrDefault(pid, "召唤师"),
                        TeamKey = tid == 200 ? "RED" : "BLUE",
                        ChampionId = cid,
                        ChampionKey = key,
                        ChampionNameZh = nameZh,
                        ChampionIconUrl = !string.IsNullOrWhiteSpace(key) ? $"https://ddragon.leagueoflegends.com/cdn/{ddVer}/img/champion/{key}.png" : "",
                        Level = Int(st, "champLevel"),
                        Kills = k,
                        Deaths = d,
                        Assists = a,
                        Cs = cs,
                        Damage = dmg,
                        Gold = gold,
                        DamageTaken = Int(st, "totalDamageTaken"),
                        VisionScore = Int(st, "visionScore"),
                        KillParticipation = Math.Round((k + a) * 100.0 / Math.Max(1.0, teamKills.GetValueOrDefault(tid)), 1),
                        DamageShare = Math.Round(dmg * 100.0 / Math.Max(1.0, teamDmg.GetValueOrDefault(tid)), 1),
                        CsPerMin = Math.Round(cs / mins, 1),
                        DamagePerMin = (int)Math.Round(dmg / mins),
                        GoldPerMin = (int)Math.Round(gold / mins),
                        MultiKillLabel = multiLabel,
                        OpScore = Math.Round((k + a * 0.7) / Math.Max(1.0, d) + (win ? 2.5 : 0.8), 1),
                        OpScoreRank = 1,
                        Result = win ? "WIN" : "LOSE",
                        Items = items
                    });
                }
                var mvp = participants.Where(x => x.Result == "WIN").OrderByDescending(x => x.OpScore).FirstOrDefault();
                if (mvp is not null) mvp.IsMvp = true;
                var svp = participants.Where(x => x.Result == "LOSE").OrderByDescending(x => x.OpScore).FirstOrDefault();
                if (svp is not null) svp.IsSvp = true;
            }

            var focus = participants.FirstOrDefault() ?? new MetaSummonerMatchParticipant();
            list.Add(new MetaSummonerMatchEntry
            {
                GameId = gameId,
                CreatedAt = createdAt,
                GameType = TranslateQueueId(queueId),
                DurationSec = duration,
                AverageTier = TranslateQueueId(queueId),
                Result = duration is > 0 and < 240 ? "REMAKE" : focus.Result,
                Focus = focus,
                Participants = participants
            });
        }
        return list;
    }

    private static List<MetaSummonerChampionStat> AggregateTopChampions(List<MetaSummonerMatchEntry> matches)
    {
        return matches
            .Where(m => m.Focus.ChampionId > 0)
            .GroupBy(m => m.Focus.ChampionId)
            .Select(grp =>
            {
                var arr = grp.ToList();
                var first = arr[0].Focus;
                var play = arr.Count;
                var win = arr.Count(x => string.Equals(x.Result, "WIN", StringComparison.OrdinalIgnoreCase));
                var lose = play - win;
                var kills = arr.Sum(x => x.Focus.Kills);
                var deaths = Math.Max(1, arr.Sum(x => x.Focus.Deaths));
                var assists = arr.Sum(x => x.Focus.Assists);
                var kda = ((kills + assists) / (double)deaths).ToString("F2");
                return new MetaSummonerChampionStat
                {
                    ChampionId = grp.Key,
                    Key = first.ChampionKey,
                    NameZh = first.ChampionNameZh,
                    IconUrl = first.ChampionIconUrl,
                    Play = play,
                    Win = win,
                    Lose = lose,
                    WinRate = Math.Round(win * 100.0 / Math.Max(1, play), 1),
                    Kda = kda,
                    AvgDamage = (int)arr.Average(x => x.Focus.Damage),
                    AvgOpScore = Math.Round(arr.Average(x => x.Focus.OpScore), 1)
                };
            })
            .OrderByDescending(c => c.Play)
            .ThenByDescending(c => c.WinRate)
            .Take(8)
            .ToList();
    }

    private static readonly Dictionary<int, string> SpellFileMap = new()
    {
        [1] = "SummonerBoost",
        [3] = "SummonerExhaust",
        [4] = "SummonerFlash",
        [6] = "SummonerHaste",
        [7] = "SummonerHeal",
        [11] = "SummonerSmite",
        [12] = "SummonerTeleport",
        [14] = "SummonerDot",
        [21] = "SummonerBarrier",
        [32] = "SummonerSnowball"
    };

    private static string NormalizeDDragonVersion(string patch)
    {
        if (string.IsNullOrWhiteSpace(patch)) return "15.22.1";
        var trimmed = patch.Trim().TrimStart('v');
        if (trimmed.Count(c => c == '.') == 1) return trimmed + ".1";
        return trimmed;
    }

    private static string TranslateQueueType(string qt) => qt switch
    {
        "RANKED_SOLO_5x5" => "单双排位",
        "RANKED_FLEX_SR" => "灵活排位",
        "CHERRY" => "斗魂竞技场",
        _ => qt
    };

    public static string TranslateTierName(string tier) => (tier ?? "").ToUpperInvariant() switch
    {
        "CHALLENGER" => "最强王者",
        "GRANDMASTER" => "傲世宗师",
        "MASTER" => "超凡大师",
        "DIAMOND" => "璀璨钻石",
        "EMERALD" => "流光翡翠",
        "PLATINUM" => "华贵铂金",
        "GOLD" => "荣耀黄金",
        "SILVER" => "不屈白银",
        "BRONZE" => "英勇黄铜",
        "IRON" => "坚韧黑铁",
        _ => string.IsNullOrWhiteSpace(tier) ? "未定级" : tier
    };

    public static string TranslateQueueId(int qid) => qid switch
    {
        420 => "单双排位",
        440 => "灵活排位",
        430 or 490 => "匹配模式",
        450 => "极地大乱斗",
        2400 => "海克斯大乱斗",
        1700 => "斗魂竞技场",
        900 or 1900 => "无限火力",
        _ => "召唤师峡谷"
    };

    private static string TranslatePos(string? pos) => (pos ?? "").ToUpperInvariant() switch
    {
        "TOP" => "上单",
        "JUNGLE" => "打野",
        "MIDDLE" or "MID" => "中单",
        "BOTTOM" or "ADC" => "下路",
        "UTILITY" or "SUPPORT" => "辅助",
        _ => pos ?? ""
    };

    private static string Str(JsonElement obj, string prop, string? subProp = null)
    {
        if (!obj.TryGetProperty(prop, out var el)) return "";
        if (subProp is not null)
        {
            if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(subProp, out var sub)) return "";
            return sub.ValueKind == JsonValueKind.String ? sub.GetString() ?? "" : sub.ToString();
        }
        return el.ValueKind == JsonValueKind.String ? el.GetString() ?? "" : el.ToString();
    }

    private static int Int(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var el) && el.TryGetInt32(out var v) ? v : 0;

    private static bool Bool(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.True;

    public void Dispose() => _http.Dispose();
}
