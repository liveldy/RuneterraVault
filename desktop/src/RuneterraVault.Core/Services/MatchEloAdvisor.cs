namespace RuneterraVault.Core.Services;

public sealed record ScoutAlertTag(string Label, string Severity); // HighRisk | Carry | Tilt | Premade | Info

public sealed class ScoutPlayerSummary
{
    public string Puuid { get; init; } = "";
    public string RiotId { get; init; } = "";
    public string TeamKey { get; init; } = "BLUE"; // BLUE | RED
    public string RankLabel { get; init; } = "未定级";
    public string TierKey { get; init; } = "unranked";
    public string TierIconUrl { get; init; } = "";
    public int AssignedChampionId { get; init; }
    public string AssignedChampionKey { get; init; } = "";
    public string AssignedChampionName { get; init; } = "";
    public string AssignedChampionIconUrl { get; init; } = "";
    public double AssignedChampionMetaWinRate { get; init; }
    public string AssignedChampionTier { get; init; } = "";
    public int SummonerLevel { get; init; }
    public string FallbackAvatarUrl { get; init; } = "";
    public double EloScore { get; init; }
    public string EloGrade { get; init; } = "B";
    public string MmrTierHint { get; init; } = "";
    public int BotConfidence { get; init; }
    public bool IsBotSuspected { get; init; }
    public string BotReasonLabel { get; init; } = "";
    public double RecentWinRate { get; init; }
    public int RecentGames { get; init; }
    public int RecentWins { get; init; }
    public int RecentLosses { get; init; }
    public double AvgKda { get; init; }
    public string AvgKdaLine { get; init; } = "";
    public double AvgAkariScore { get; init; }
    public double AvgKp { get; init; }
    public double AvgDamageShare { get; init; }
    public double AvgCsPerMin { get; init; }
    public int AvgDpm { get; init; }
    public int AvgGpm { get; init; }
    public double AvgVision { get; init; }
    public int MvpCount { get; init; }
    public int SvpCount { get; init; }
    public int CurrentStreak { get; init; } // Positive = win streak, Negative = loss streak
    public string PremadeGroupLabel { get; init; } = "";
    public List<ScoutAlertTag> Alerts { get; init; } = new();
    public List<MetaSummonerChampionStat> TopChampions { get; init; } = new();
    public List<MetaSummonerMatchEntry> RecentMatches { get; init; } = new();
}

public sealed class ScoutSessionSnapshot
{
    public string Phase { get; init; } = "Disconnected";
    public string PhaseZh { get; init; } = "未检测到客户端";
    public string QueueNameZh { get; init; } = "等待进入对局";
    public string GameModeKey { get; init; } = "ranked";
    public string ServerNameZh { get; init; } = "国服 / 官方接口";
    public bool IsDemo { get; init; }
    public double BlueAverageElo { get; init; }
    public double RedAverageElo { get; init; }
    public double BlueWinProbability { get; init; } = 50.0;
    public double RedWinProbability { get; init; } = 50.0;
    public string PredictionDetail { get; init; } = "";
    public string EloDiffSummary { get; init; } = "";
    public List<ScoutPlayerSummary> BlueTeam { get; init; } = new();
    public List<ScoutPlayerSummary> RedTeam { get; init; } = new();
    public DateTime UpdatedAt { get; init; } = DateTime.Now;
}

/// <summary>
/// Implements LeagueAkari-calibrated 17-point match performance scoring and multi-factor ELO prediction.
/// </summary>
public static class MatchEloAdvisor
{
    private static readonly Dictionary<string, double> TierBaseElo = new(StringComparer.OrdinalIgnoreCase)
    {
        ["CHALLENGER"] = 2750,
        ["最强王者"] = 2750,
        ["GRANDMASTER"] = 2480,
        ["傲世宗师"] = 2480,
        ["MASTER"] = 2220,
        ["超凡大师"] = 2220,
        ["DIAMOND"] = 1920,
        ["璀璨钻石"] = 1920,
        ["EMERALD"] = 1710,
        ["流光翡翠"] = 1710,
        ["PLATINUM"] = 1530,
        ["华贵铂金"] = 1530,
        ["GOLD"] = 1360,
        ["荣耀黄金"] = 1360,
        ["SILVER"] = 1210,
        ["不屈白银"] = 1210,
        ["BRONZE"] = 1060,
        ["英勇黄铜"] = 1060,
        ["IRON"] = 920,
        ["坚韧黑铁"] = 920
    };

    /// <summary>
    /// Computes the LeagueAkari 17-point weighted performance score (0..17) for a single match participant.
    /// </summary>
    public static double ComputeAkariGameScore(
        int kills,
        int deaths,
        int assists,
        bool win,
        double teamDamageShare,
        double teamTakenShare,
        double teamHealShare,
        double csPerMin,
        double teamGoldShare,
        double killParticipation,
        double visionPerMin)
    {
        double kda = (kills + assists) / Math.Max(1.0, deaths);
        double kdaScore = Math.Min(1.0, kda / 4.0);
        double winScore = win ? 1.0 : 0.35;
        double dmgScore = Math.Min(3.0, Math.Max(0.0, teamDamageShare / 0.35) * 3.0);
        double takenScore = Math.Min(2.0, Math.Max(0.0, teamTakenShare / 0.32) * 2.0);
        double healScore = Math.Min(2.0, Math.Max(0.0, teamHealShare / 0.30) * 2.0);
        double csScore = csPerMin >= 5.0 ? Math.Min(2.0, (csPerMin - 5.0) / 5.0 * 2.0) : 0.0;
        double goldScore = Math.Min(2.0, Math.Max(0.0, teamGoldShare / 0.28) * 2.0);
        double kpScore = killParticipation >= 0.3 ? Math.Min(2.0, (killParticipation - 0.3) / 0.7 * 2.0) : 0.0;
        double visScore = Math.Min(2.0, Math.Max(0.0, visionPerMin / 2.2) * 2.0);

        return Math.Round(kdaScore + winScore + dmgScore + takenScore + healScore + csScore + goldScore + kpScore + visScore, 2);
    }

    public static double ResolveTierBaseline(string? tier, string? division, int lp)
    {
        var tKey = (tier ?? "").Trim();
        var baseElo = 1350.0;
        foreach (var kv in TierBaseElo)
        {
            if (tKey.Contains(kv.Key, StringComparison.OrdinalIgnoreCase))
            {
                baseElo = kv.Value;
                break;
            }
        }

        double divOffset = (division ?? "").Trim().ToUpperInvariant() switch
        {
            "I" or "1" => 90,
            "II" or "2" => 50,
            "III" or "3" => 20,
            _ => 0
        };
        return baseElo + divOffset + Math.Clamp(lp * 0.4, 0, 260);
    }

    public static ScoutPlayerSummary EvaluatePlayer(
        string puuid,
        string riotId,
        string teamKey,
        int assignedChampionId,
        string assignedChampionKey,
        string assignedChampionName,
        string assignedChampionIconUrl,
        IReadOnlyList<MetaSummonerRankEntry> ranks,
        IReadOnlyList<MetaSummonerMatchEntry> recentMatches,
        string fallbackAvatarUrl = "",
        bool isOfficialBotFlag = false,
        int summonerLevel = 0,
        double championMetaWinRate = 0,
        string championMetaTier = "",
        bool enforceIdentityBotCheck = false)
    {
        var solo = ranks.FirstOrDefault(r => r.QueueType.Contains("单双")) ?? ranks.FirstOrDefault();
        var baseline = solo is not null ? ResolveTierBaseline(solo.Tier, solo.Division, solo.Lp) : 1350.0;

        var valid = recentMatches
            .Where(m => !string.Equals(m.Result, "REMAKE", StringComparison.OrdinalIgnoreCase))
            .ToList();

        double winRate = 50.0;
        double avgKda = 2.5;
        double avgAkari = 9.0;
        int streak = 0;

        if (valid.Count > 0)
        {
            int wins = valid.Count(m => string.Equals(m.Result, "WIN", StringComparison.OrdinalIgnoreCase));
            winRate = Math.Round(wins * 100.0 / valid.Count, 1);

            double totalK = valid.Sum(m => m.Focus.Kills);
            double totalD = Math.Max(1.0, valid.Sum(m => m.Focus.Deaths));
            double totalA = valid.Sum(m => m.Focus.Assists);
            avgKda = Math.Round((totalK + totalA) / totalD, 2);
            avgAkari = Math.Round(valid.Average(m => m.Focus.OpScore > 0 ? m.Focus.OpScore : 9.0), 1);

            bool firstWin = string.Equals(valid[0].Result, "WIN", StringComparison.OrdinalIgnoreCase);
            foreach (var m in valid)
            {
                bool w = string.Equals(m.Result, "WIN", StringComparison.OrdinalIgnoreCase);
                if (w == firstWin)
                    streak += firstWin ? 1 : -1;
                else
                    break;
            }
        }

        double formDelta = Math.Clamp((winRate - 50.0) * 3.8 + (avgAkari - 9.2) * 18.0 + streak * 16.0 + Math.Clamp(avgKda - 2.4, -1.5, 4.0) * 20.0, -240, 320);
        double finalElo = Math.Round(Math.Clamp(baseline + formDelta, 750, 3200), 0);

        double avgKp = valid.Count > 0 ? Math.Round(valid.Average(m => m.Focus.KillParticipation), 1) : 0;
        double avgDmgShare = valid.Count > 0 ? Math.Round(valid.Average(m => m.Focus.DamageShare), 1) : 0;
        double avgCsMin = valid.Count > 0 ? Math.Round(valid.Average(m => m.Focus.CsPerMin), 1) : 0;
        int avgDpm = valid.Count > 0 ? (int)Math.Round(valid.Average(m => (double)m.Focus.DamagePerMin)) : 0;
        int avgGpm = valid.Count > 0 ? (int)Math.Round(valid.Average(m => (double)m.Focus.GoldPerMin)) : 0;
        double avgVis = valid.Count > 0 ? Math.Round(valid.Average(m => (double)m.Focus.VisionScore), 1) : 0;
        int mvpCnt = valid.Count(m => m.Focus.IsMvp || (string.Equals(m.Result, "WIN", StringComparison.OrdinalIgnoreCase) && m.Focus.OpScoreRank == 1));
        int svpCnt = valid.Count(m => m.Focus.IsSvp || (string.Equals(m.Result, "LOSE", StringComparison.OrdinalIgnoreCase) && m.Focus.OpScoreRank == 1));
        int winCnt = valid.Count(m => string.Equals(m.Result, "WIN", StringComparison.OrdinalIgnoreCase));
        int lossCnt = valid.Count - winCnt;
        string avgKdaLine = valid.Count > 0
            ? $"{valid.Average(m => m.Focus.Kills):F1} / {valid.Average(m => m.Focus.Deaths):F1} / {valid.Average(m => m.Focus.Assists):F1}"
            : "0.0 / 0.0 / 0.0";

        var topChamps = valid
            .Where(m => m.Focus.ChampionId > 0)
            .GroupBy(m => m.Focus.ChampionId)
            .Select(grp =>
            {
                var arr = grp.ToList();
                var f = arr[0].Focus;
                int w = arr.Count(x => string.Equals(x.Result, "WIN", StringComparison.OrdinalIgnoreCase));
                return new MetaSummonerChampionStat
                {
                    ChampionId = grp.Key,
                    Key = f.ChampionKey,
                    NameZh = f.ChampionNameZh,
                    IconUrl = f.ChampionIconUrl,
                    Play = arr.Count,
                    Win = w,
                    Lose = arr.Count - w,
                    WinRate = Math.Round(w * 100.0 / arr.Count, 1),
                    Kda = ((arr.Sum(x => x.Focus.Kills) + arr.Sum(x => x.Focus.Assists)) / Math.Max(1.0, arr.Sum(x => x.Focus.Deaths))).ToString("F2")
                };
            })
            .OrderByDescending(c => c.Play)
            .Take(3)
            .ToList();

        var alerts = new List<ScoutAlertTag>();
        if (streak >= 5 || (winRate >= 70 && valid.Count >= 8) || finalElo >= baseline + 275)
            alerts.Add(new ScoutAlertTag("高分大腿 / 炸鱼警报", "HighRisk"));
        else if (streak >= 3)
            alerts.Add(new ScoutAlertTag($"{streak}连胜手感火热", "Carry"));

        if (streak <= -3)
            alerts.Add(new ScoutAlertTag($"{Math.Abs(streak)}连败状态低谷", "Tilt"));
        else if (valid.Count >= 6 && winRate <= 36)
            alerts.Add(new ScoutAlertTag($"近期低胜率 ({winRate:F0}%)", "Tilt"));

        var sig = topChamps.FirstOrDefault();
        if (sig is not null && valid.Count >= 6 && sig.Play >= 3 && sig.WinRate >= 60 &&
            (assignedChampionId <= 0 || assignedChampionId == sig.ChampionId))
        {
            alerts.Add(new ScoutAlertTag($"{sig.NameZh} 绝活 ({sig.WinRate:F0}%)", "Carry"));
        }

        // Bot / leveling script heuristic check (no-ID / unqueryable / Ghost+Heal / ultra-low participation / chronic feed patterns)
        var (botConf, botReason) = DetectBotOrScript(
            puuid, riotId, isOfficialBotFlag, enforceIdentityBotCheck,
            summonerLevel, solo is not null, winRate, avgKda, avgKp, avgDmgShare, avgVis, valid);
        bool isBotSuspected = botConf >= 55;
        if (isBotSuspected)
        {
            alerts.Insert(0, new ScoutAlertTag(botReason, "Bot"));
        }
        else if (botConf >= 35)
        {
            alerts.Add(new ScoutAlertTag(botReason, "Tilt"));
        }

        string grade = finalElo switch
        {
            >= 2450 => "S+",
            >= 2100 => "S",
            >= 1800 => "A",
            >= 1520 => "B",
            >= 1280 => "C",
            _ => "D"
        };

        var rankLabel = solo is not null ? $"{solo.Tier} {solo.Division} · {solo.Lp}LP" : "未定级 / 匹配局";
        return new ScoutPlayerSummary
        {
            Puuid = puuid,
            RiotId = riotId,
            TeamKey = teamKey,
            RankLabel = rankLabel,
            TierIconUrl = solo?.TierIconUrl ?? "",
            AssignedChampionId = assignedChampionId,
            AssignedChampionKey = assignedChampionKey,
            AssignedChampionName = assignedChampionName,
            AssignedChampionIconUrl = assignedChampionIconUrl,
            AssignedChampionMetaWinRate = championMetaWinRate,
            AssignedChampionTier = championMetaTier,
            SummonerLevel = summonerLevel,
            FallbackAvatarUrl = fallbackAvatarUrl,
            EloScore = finalElo,
            EloGrade = grade,
            MmrTierHint = ResolveTierHint(finalElo),
            BotConfidence = botConf,
            IsBotSuspected = isBotSuspected,
            BotReasonLabel = botReason,
            RecentWinRate = winRate,
            RecentGames = valid.Count,
            RecentWins = winCnt,
            RecentLosses = lossCnt,
            AvgKda = avgKda,
            AvgKdaLine = avgKdaLine,
            AvgAkariScore = avgAkari,
            AvgKp = avgKp,
            AvgDamageShare = avgDmgShare,
            AvgCsPerMin = avgCsMin,
            AvgDpm = avgDpm,
            AvgGpm = avgGpm,
            AvgVision = avgVis,
            MvpCount = mvpCnt,
            SvpCount = svpCnt,
            CurrentStreak = streak,
            Alerts = alerts,
            TopChampions = topChamps,
            RecentMatches = recentMatches.Take(6).ToList()
        };
    }

    public static string ResolveTierHint(double elo) => elo switch
    {
        >= 2650 => "最强王者水准",
        >= 2420 => "傲世宗师水准",
        >= 2180 => "超凡大师水准",
        >= 1880 => "璀璨钻石水准",
        >= 1680 => "流光翡翠水准",
        >= 1500 => "华贵铂金水准",
        >= 1330 => "荣耀黄金水准",
        >= 1180 => "不屈白银水准",
        _ => "黄铜及以下水准"
    };

    public static void ApplyProfileSummary(MetaSummonerProfileResponse profile)
    {
        var summary = EvaluatePlayer(
            profile.RiotId, profile.RiotId, "BLUE", 0, "", "", "",
            profile.Ranks, profile.RecentMatches, profile.ProfileIconUrl);
        profile.EstimatedMmr = (int)summary.EloScore;
        profile.MmrGrade = summary.EloGrade;
        profile.MmrTierHint = summary.MmrTierHint;
        profile.AvgOpScore = summary.AvgAkariScore;
        profile.RecentWinRate = summary.RecentWinRate;
        profile.AvgKdaRatio = summary.AvgKda;
        profile.AvgKdaLine = summary.AvgKdaLine;
        profile.AvgKp = summary.AvgKp;
        profile.AvgDmgShare = summary.AvgDamageShare;
        profile.AvgCsPerMin = summary.AvgCsPerMin;
        profile.AvgDpm = summary.AvgDpm;
        profile.AvgGpm = summary.AvgGpm;
        profile.AvgVision = summary.AvgVision;
        profile.MvpCount = summary.MvpCount;
        profile.SvpCount = summary.SvpCount;
        profile.CurrentStreak = summary.CurrentStreak;
    }

    private static readonly HashSet<int> BotPoolChampionIds = [11, 17, 18, 19, 21, 22, 37, 44, 54, 86, 99, 350, 498];

    private static (int Confidence, string Label) DetectBotOrScript(
        string puuid,
        string riotId,
        bool isOfficialBotFlag,
        bool enforceIdentityCheck,
        int summonerLevel,
        bool hasRank,
        double winRate,
        double avgKda,
        double avgKp,
        double avgDmgShare,
        double avgVis,
        IReadOnlyList<MetaSummonerMatchEntry> valid)
    {
        if (isOfficialBotFlag || puuid.StartsWith("00000000", StringComparison.Ordinal))
            return (100, "人机 AI · 官方机器人");

        int score = 0;
        var reasons = new List<string>();
        bool missingId = string.IsNullOrWhiteSpace(puuid) ||
                         string.IsNullOrWhiteSpace(riotId) ||
                         string.Equals(riotId, "召唤师", StringComparison.Ordinal);
        if (enforceIdentityCheck && missingId)
        {
            score += 85;
            reasons.Add("无ID/无法识别");
        }
        if (enforceIdentityCheck && valid.Count == 0 && !hasRank)
        {
            score += 45;
            reasons.Add("无历史战绩");
        }
        if (valid.Count >= 4)
        {
            // Common leveling/farming bot spell pair: Ghost (6) + Heal (7) or Ghost (6) + Smite (11) without Flash (4)
            int botSpellGames = valid.Count(m =>
            {
                var sp = m.Focus.Spells.Select(s => s.Id).ToHashSet();
                return !sp.Contains(4) && sp.Contains(6) && (sp.Contains(7) || sp.Contains(11));
            });
            if (botSpellGames * 10 >= valid.Count * 6 && !hasRank)
            {
                score += 35;
                reasons.Add("脚本常见召唤师技能");
            }

            if (avgDmgShare > 0 && avgDmgShare < 6.8 && avgKp < 22.0)
            {
                score += 35;
                reasons.Add("极低伤害/参团");
            }

            double avgDeaths = valid.Average(m => (double)m.Focus.Deaths);
            if (avgDeaths >= 9.0 && avgKda < 0.75 && winRate <= 25.0)
            {
                score += 30;
                reasons.Add("脚本送头/异常战绩");
            }

            bool allClassic = valid.All(m => m.GameMap.Contains("峡谷"));
            if (allClassic && avgVis <= 0.5 && !hasRank)
            {
                score += 20;
                reasons.Add("零视野行为");
            }

            int botChampGames = valid.Count(m => BotPoolChampionIds.Contains(m.Focus.ChampionId));
            if (botChampGames * 10 >= valid.Count * 8 && !hasRank && summonerLevel is > 0 and < 35)
            {
                score += 25;
                reasons.Add("低级刷局常用英雄");
            }
        }
        if (summonerLevel is > 0 and < 30 && !hasRank && valid.Count > 0 && avgKp < 30.0)
        {
            score += 20;
            if (!reasons.Contains("低级刷局常用英雄")) reasons.Add($"Lv.{summonerLevel}未定级");
        }

        score = Math.Clamp(score, 0, 100);
        if (score >= 55)
            return (score, reasons.Count > 0 ? $"疑似人机/脚本 ({reasons[0]})" : $"疑似人机 ({score}%)");
        if (score >= 35)
            return (score, reasons.Count > 0 ? $"异常待核 ({reasons[0]})" : "战绩偏少");
        return (score, "");
    }

    /// <summary>
    /// Detects pre-made teammates/enemies that shared 2+ recent games with each other, relative ELO outliers,
    /// and comprehensive match outcome probability across ELO/MMR, selected champion mode winrate, proficiency, and bot risk.
    /// </summary>
    public static ScoutSessionSnapshot FinalizeSnapshot(
        string phase,
        string phaseZh,
        string queueNameZh,
        string serverNameZh,
        bool isDemo,
        List<ScoutPlayerSummary> blue,
        List<ScoutPlayerSummary> red,
        string gameModeKey = "ranked")
    {
        TagPremadesAndOutliers(blue);
        TagPremadesAndOutliers(red);

        double blueAvg = blue.Count > 0 ? Math.Round(blue.Average(p => p.EloScore), 0) : 0;
        double redAvg = red.Count > 0 ? Math.Round(red.Average(p => p.EloScore), 0) : 0;
        double diff = blueAvg - redAvg;

        var (blueProb, redProb, predDetail) = ComputeMatchWinProbability(blue, red, gameModeKey, queueNameZh);

        string summary = blue.Count == 0 && red.Count == 0
            ? "等待接入对局成员数据"
            : blue.Count == 0 || red.Count == 0
                ? "客户端已就绪 · 进入选人或对局后综合评估十人胜率与隐分"
                : blueProb >= 55.0
                    ? $"我方综合胜率 {blueProb:F1}%（优势 +{diff:F0} ELO）"
                    : redProb >= 55.0
                        ? $"敌方综合胜率 {redProb:F1}%（落后 {Math.Abs(diff):F0} ELO，重点防范高隐分）"
                        : $"双方五五开 · 我方 {blueProb:F1}% / 敌方 {redProb:F1}%";

        return new ScoutSessionSnapshot
        {
            Phase = phase,
            PhaseZh = phaseZh,
            QueueNameZh = queueNameZh,
            GameModeKey = gameModeKey,
            ServerNameZh = serverNameZh,
            IsDemo = isDemo,
            BlueAverageElo = blueAvg,
            RedAverageElo = redAvg,
            BlueWinProbability = blueProb,
            RedWinProbability = redProb,
            PredictionDetail = predDetail,
            EloDiffSummary = summary,
            BlueTeam = blue,
            RedTeam = red,
            UpdatedAt = DateTime.Now
        };
    }

    private static (double BlueProb, double RedProb, string Detail) ComputeMatchWinProbability(
        List<ScoutPlayerSummary> blue,
        List<ScoutPlayerSummary> red,
        string modeKey,
        string queueNameZh)
    {
        if (blue.Count == 0 || red.Count == 0)
            return (50.0, 50.0, "");

        var modeNorm = (modeKey ?? "ranked").ToLowerInvariant();
        var (eloW, heroW, masteryW, formW) = modeNorm switch
        {
            "aram" or "mayhem" or "urf" => (0.72, 0.34, 0.08, 0.12),
            "arena" => (0.78, 0.30, 0.09, 0.12),
            _ => (1.00, 0.22, 0.10, 0.14)
        };

        double TeamEffectiveElo(List<ScoutPlayerSummary> team) =>
            team.Average(p => p.EloScore - (p.IsBotSuspected ? 190.0 : 0.0));
        double TeamHeroWr(List<ScoutPlayerSummary> team) =>
            team.Average(p => p.AssignedChampionMetaWinRate > 1.0 ? p.AssignedChampionMetaWinRate : 50.0);
        double TeamMasteryBonus(List<ScoutPlayerSummary> team) =>
            team.Average(p =>
            {
                if (p.AssignedChampionId <= 0) return 0.0;
                var top = p.TopChampions.FirstOrDefault(c => c.ChampionId == p.AssignedChampionId);
                return top is { Play: >= 2 } ? (top.WinRate - 50.0) * Math.Min(1.0, top.Play / 5.0) : 0.0;
            });

        double bElo = TeamEffectiveElo(blue);
        double rElo = TeamEffectiveElo(red);
        double bHeroWr = TeamHeroWr(blue);
        double rHeroWr = TeamHeroWr(red);
        double bMastery = TeamMasteryBonus(blue);
        double rMastery = TeamMasteryBonus(red);
        double bForm = blue.Average(p => (p.RecentWinRate - 50.0) * 0.025 + (p.AvgAkariScore - 9.0) * 0.12);
        double rForm = red.Average(p => (p.RecentWinRate - 50.0) * 0.025 + (p.AvgAkariScore - 9.0) * 0.12);

        double logit = ((bElo - rElo) / 115.0) * eloW
                       + (bHeroWr - rHeroWr) * heroW
                       + (bMastery - rMastery) * masteryW
                       + (bForm - rForm) * formW;

        double blueProb = Math.Round(Math.Clamp(100.0 / (1.0 + Math.Exp(-logit)), 8.0, 92.0), 1);
        double redProb = Math.Round(100.0 - blueProb, 1);

        int bBots = blue.Count(p => p.IsBotSuspected);
        int rBots = red.Count(p => p.IsBotSuspected);
        string botTxt = bBots + rBots > 0 ? $" · 人机疑点 蓝{bBots}/红{rBots}" : "";
        string detail = $"{queueNameZh}模型 · 隐分差 {(bElo - rElo):+0;-0;0} · 英雄均值 {bHeroWr:F1}% vs {rHeroWr:F1}%{botTxt}";
        return (blueProb, redProb, detail);
    }

    private static void TagPremadesAndOutliers(List<ScoutPlayerSummary> team)
    {
        if (team.Count < 2) return;
        double avg = team.Average(p => p.EloScore);
        foreach (var p in team)
        {
            if (p.EloScore - avg >= 260 && p.Alerts.All(a => !a.Label.Contains("大腿")))
                p.Alerts.Add(new ScoutAlertTag("队内超高 ELO 核心", "Carry"));
            else if (avg - p.EloScore >= 240 && p.Alerts.All(a => !a.Label.Contains("低谷") && !a.Label.Contains("明显")))
                p.Alerts.Add(new ScoutAlertTag("队内明显低分位", "Tilt"));
        }

        // Group players sharing 2+ non-empty gameIds
        int groupNo = 1;
        for (int i = 0; i < team.Count; i++)
        {
            var g1 = team[i].RecentMatches.Select(m => m.GameId).Where(id => !string.IsNullOrWhiteSpace(id)).ToHashSet();
            if (g1.Count < 2) continue;
            for (int j = i + 1; j < team.Count; j++)
            {
                var overlap = team[j].RecentMatches.Count(m => g1.Contains(m.GameId));
                if (overlap >= 2)
                {
                    var tag = $"疑似车队#{groupNo}";
                    if (team[i].Alerts.All(a => a.Severity != "Premade"))
                        team[i].Alerts.Add(new ScoutAlertTag(tag, "Premade"));
                    if (team[j].Alerts.All(a => a.Severity != "Premade"))
                        team[j].Alerts.Add(new ScoutAlertTag(tag, "Premade"));
                    groupNo++;
                }
            }
        }
    }

    public static ScoutSessionSnapshot BuildDemoScoutingSession(string? patchVersion = null)
    {
        var ver = string.IsNullOrWhiteSpace(patchVersion) ? "16.23.1" : patchVersion.Trim().TrimStart('v');
        if (ver.Count(c => c == '.') == 1) ver += ".1";

        ScoutPlayerSummary MakePlayer(string name, string team, string tier, string div, int lp, string champKey, string champZh, string secKey, string secZh, double eloDelta, double wr, int streak, double heroMetaWr, string heroTier, string? tag = null)
        {
            var stats = new MetaSummonerRankEntry { QueueType = "单双排位", Tier = tier, Division = div, Lp = lp };
            int targetWins = Math.Clamp((int)Math.Round(8 * wr / 100.0), 1, 7);
            var matches = Enumerable.Range(0, 8).Select(i =>
            {
                bool win = streak switch
                {
                    >= 3 when i < streak => true,
                    >= 3 => ((i - streak) % 3) != 0,
                    <= -3 when i < Math.Abs(streak) => false,
                    <= -3 => ((i - Math.Abs(streak)) % 2) == 0,
                    _ => ((i * 5 + 1) % 8) < targetWins
                };
                bool usePrimary = i < 5;
                string cKey = usePrimary ? champKey : secKey;
                string cZh = usePrimary ? champZh : secZh;
                int cId = usePrimary ? Math.Abs(champKey.GetHashCode()) % 900 + 1 : Math.Abs(secKey.GetHashCode()) % 900 + 1;
                return new MetaSummonerMatchEntry
                {
                    GameId = streak >= 5 && team == "RED" && (champKey == "Sylas" || champKey == "LeeSin") ? $"DEMO_PAIR_{i}" : $"DEMO_{name}_{i}",
                    GameType = "单双排位",
                    DurationSec = 1720,
                    Result = win ? "WIN" : "LOSE",
                    Focus = new MetaSummonerMatchParticipant
                    {
                        ChampionId = cId,
                        ChampionKey = cKey,
                        ChampionNameZh = cZh,
                        ChampionIconUrl = $"/api/v1/tools/img?u={Uri.EscapeDataString($"https://ddragon.leagueoflegends.com/cdn/{ver}/img/champion/{cKey}.png")}",
                        Kills = win ? 8 : 3,
                        Deaths = win ? 3 : 6,
                        Assists = win ? 8 : 5,
                        Cs = win ? 215 : 168,
                        Damage = win ? 26400 : 17200,
                        Gold = win ? 13800 : 10200,
                        VisionScore = win ? 28 : 19,
                        KillParticipation = Math.Round(Math.Clamp(58 + eloDelta / 22.0, 42, 79), 1),
                        DamageShare = Math.Round(Math.Clamp(23 + eloDelta / 38.0, 14, 34), 1),
                        CsPerMin = win ? 7.5 : 5.9,
                        DamagePerMin = win ? 920 : 600,
                        GoldPerMin = win ? 481 : 356,
                        IsMvp = win && i == 0,
                        IsSvp = !win && eloDelta > 60 && i == 0,
                        OpScore = Math.Clamp(9.0 + eloDelta / 120.0, 5.5, 14.5),
                        OpScoreRank = eloDelta > 150 ? 1 : (win ? 2 : 6)
                    }
                };
            }).ToList();

            var p = EvaluatePlayer(
                name, name, team,
                1, champKey, champZh, $"/api/v1/tools/img?u={Uri.EscapeDataString($"https://ddragon.leagueoflegends.com/cdn/{ver}/img/champion/{champKey}.png")}",
                [stats], matches, "", false, 180, heroMetaWr, heroTier, false);
            if (!string.IsNullOrWhiteSpace(tag))
                p.Alerts.Insert(0, new ScoutAlertTag(tag, eloDelta > 0 ? "HighRisk" : "Tilt"));
            return p;
        }

        var blue = new List<ScoutPlayerSummary>
        {
            MakePlayer("艾欧剑圣#2048", "BLUE", "璀璨钻石", "II", 68, "Aatrox", "亚托克斯", "Jax", "贾克斯", 90, 60.0, 2, 51.8, "T1"),
            MakePlayer("野区节奏王#8812", "BLUE", "流光翡翠", "I", 45, "Viego", "佛耶戈", "Graves", "格雷福斯", 55, 56.0, 1, 50.9, "T2"),
            MakePlayer("九尾狐本命#1109", "BLUE", "璀璨钻石", "IV", 19, "Ahri", "阿狸", "Syndra", "辛德拉", 70, 58.0, 2, 52.3, "T1"),
            MakePlayer("稳健下路#3390", "BLUE", "流光翡翠", "III", 22, "Kaisa", "卡莎", "Ezreal", "伊泽瑞尔", -160, 35.0, -4, 49.4, "T3", "4连败心态波动"),
            MakePlayer("峡谷锤石#5521", "BLUE", "流光翡翠", "II", 51, "Thresh", "锤石", "Nautilus", "诺提勒斯", 20, 51.0, 1, 51.1, "T2")
        };
        var red = new List<ScoutPlayerSummary>
        {
            MakePlayer("孤影上路#9001", "RED", "流光翡翠", "I", 74, "Jax", "贾克斯", "Camille", "卡蜜尔", 30, 53.0, 1, 51.6, "T2"),
            MakePlayer("盲僧绝活哥#001", "RED", "超凡大师", "I", 215, "LeeSin", "李青", "Nidalee", "奈德丽", 290, 74.0, 6, 52.1, "T1", "6连胜超高 ELO 威胁"),
            MakePlayer("中单塞拉斯#002", "RED", "璀璨钻石", "I", 89, "Sylas", "塞拉斯", "Akali", "阿卡丽", 240, 69.0, 5, 51.9, "T1", "双排高威胁中野"),
            MakePlayer("厄斐琉斯#6612", "RED", "流光翡翠", "IV", 14, "Aphelios", "厄斐琉斯", "Jinx", "金克丝", -120, 38.0, -3, 48.7, "T3"),
            MakePlayer("泰坦辅助#7731", "RED", "流光翡翠", "III", 39, "Nautilus", "诺提勒斯", "Leona", "蕾欧娜", 15, 50.0, 1, 51.2, "T2")
        };

        return FinalizeSnapshot("InProgress", "对局进行中（演示数据）", "单双排位 · 召唤师峡谷", "国服 · 艾欧尼亚", true, blue, red, "ranked");
    }
}
