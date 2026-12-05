using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace RuneterraVault.Core.Services;

public sealed class MetaSelectOption
{
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("label")] public string Label { get; set; } = "";
    [JsonPropertyName("group")] public string Group { get; set; } = "";
}

public sealed class MetaChampionSpellInfo
{
    [JsonPropertyName("slot")] public string Slot { get; set; } = "";
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("cooldown")] public string Cooldown { get; set; } = "";
    [JsonPropertyName("cost")] public string Cost { get; set; } = "";
    [JsonPropertyName("range")] public string Range { get; set; } = "";
    [JsonPropertyName("icon_url")] public string IconUrl { get; set; } = "";
}

public sealed class MetaChampionStatsBase
{
    [JsonPropertyName("hp")] public double Hp { get; set; }
    [JsonPropertyName("hp_per_level")] public double HpPerLevel { get; set; }
    [JsonPropertyName("mp")] public double Mp { get; set; }
    [JsonPropertyName("mp_per_level")] public double MpPerLevel { get; set; }
    [JsonPropertyName("partype")] public string Partype { get; set; } = "";
    [JsonPropertyName("move_speed")] public double MoveSpeed { get; set; }
    [JsonPropertyName("armor")] public double Armor { get; set; }
    [JsonPropertyName("armor_per_level")] public double ArmorPerLevel { get; set; }
    [JsonPropertyName("magic_resist")] public double MagicResist { get; set; }
    [JsonPropertyName("magic_resist_per_level")] public double MagicResistPerLevel { get; set; }
    [JsonPropertyName("attack_range")] public double AttackRange { get; set; }
    [JsonPropertyName("hp_regen")] public double HpRegen { get; set; }
    [JsonPropertyName("hp_regen_per_level")] public double HpRegenPerLevel { get; set; }
    [JsonPropertyName("mp_regen")] public double MpRegen { get; set; }
    [JsonPropertyName("mp_regen_per_level")] public double MpRegenPerLevel { get; set; }
    [JsonPropertyName("attack_damage")] public double AttackDamage { get; set; }
    [JsonPropertyName("attack_damage_per_level")] public double AttackDamagePerLevel { get; set; }
    [JsonPropertyName("attack_speed")] public double AttackSpeed { get; set; }
    [JsonPropertyName("attack_speed_per_level")] public double AttackSpeedPerLevel { get; set; }
    [JsonPropertyName("attack_rating")] public int AttackRating { get; set; }
    [JsonPropertyName("defense_rating")] public int DefenseRating { get; set; }
    [JsonPropertyName("magic_rating")] public int MagicRating { get; set; }
    [JsonPropertyName("difficulty")] public int Difficulty { get; set; }

    public static double ScaleStat(double baseValue, double perLevel, int level)
    {
        if (level <= 1) return baseValue;
        double n = Math.Clamp(level, 1, 18) - 1;
        return baseValue + perLevel * n * (0.7025 + 0.0175 * n);
    }

    public static double ScaleAttackSpeed(double baseAs, double perLevelPct, int level)
    {
        if (level <= 1) return baseAs;
        double n = Math.Clamp(level, 1, 18) - 1;
        double bonusPct = perLevelPct * n * (0.7025 + 0.0175 * n) / 100.0;
        return baseAs * (1.0 + bonusPct);
    }
}

public sealed class MetaChampionEncyclopedia
{
    [JsonPropertyName("champion_id")] public int ChampionId { get; set; }
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("slug")] public string Slug { get; set; } = "";
    [JsonPropertyName("name_en")] public string NameEn { get; set; } = "";
    [JsonPropertyName("title_zh")] public string TitleZh { get; set; } = "";
    [JsonPropertyName("name_zh")] public string NameZh { get; set; } = "";
    [JsonPropertyName("display_zh")] public string DisplayZh { get; set; } = "";
    [JsonPropertyName("tags")] public List<string> Tags { get; set; } = new();
    [JsonPropertyName("tags_zh")] public List<string> TagsZh { get; set; } = new();
    [JsonPropertyName("icon_url")] public string IconUrl { get; set; } = "";
    [JsonPropertyName("splash_url")] public string SplashUrl { get; set; } = "";
    [JsonPropertyName("lore")] public string Lore { get; set; } = "";
    [JsonPropertyName("ally_tips")] public List<string> AllyTips { get; set; } = new();
    [JsonPropertyName("enemy_tips")] public List<string> EnemyTips { get; set; } = new();
    [JsonPropertyName("stats")] public MetaChampionStatsBase Stats { get; set; } = new();
    [JsonPropertyName("passive")] public MetaChampionSpellInfo Passive { get; set; } = new();
    [JsonPropertyName("spells")] public List<MetaChampionSpellInfo> Spells { get; set; } = new();
    [JsonPropertyName("default_lane")] public string DefaultLane { get; set; } = "";
}

public sealed class MetaChampionCatalogEntry
{
    [JsonPropertyName("champion_id")] public int ChampionId { get; set; }
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("slug")] public string Slug { get; set; } = "";
    [JsonPropertyName("name_zh")] public string NameZh { get; set; } = "";
    [JsonPropertyName("title_zh")] public string TitleZh { get; set; } = "";
    [JsonPropertyName("display_zh")] public string DisplayZh { get; set; } = "";
    [JsonPropertyName("tags_zh")] public List<string> TagsZh { get; set; } = new();
    [JsonPropertyName("icon_url")] public string IconUrl { get; set; } = "";
    [JsonPropertyName("default_lane")] public string DefaultLane { get; set; } = "";
}

public sealed class MetaEntityIconRef
{
    [JsonPropertyName("id")] public int Id { get; set; }
    [JsonPropertyName("name_zh")] public string NameZh { get; set; } = "";
    [JsonPropertyName("icon_url")] public string IconUrl { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("gold_total")] public int GoldTotal { get; set; }
}

public sealed class MetaCounterMiniRef
{
    [JsonPropertyName("champion_id")] public int ChampionId { get; set; }
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("name_zh")] public string NameZh { get; set; } = "";
    [JsonPropertyName("icon_url")] public string IconUrl { get; set; } = "";
    [JsonPropertyName("win_rate")] public double WinRate { get; set; }
    [JsonPropertyName("play")] public int Play { get; set; }
}

public sealed class MetaChampionPositionMini
{
    [JsonPropertyName("position")] public string Position { get; set; } = "";
    [JsonPropertyName("position_zh")] public string PositionZh { get; set; } = "";
    [JsonPropertyName("win_rate")] public double WinRate { get; set; }
    [JsonPropertyName("pick_rate")] public double PickRate { get; set; }
    [JsonPropertyName("ban_rate")] public double BanRate { get; set; }
    [JsonPropertyName("role_rate")] public double RoleRate { get; set; }
    [JsonPropertyName("kda")] public double Kda { get; set; }
    [JsonPropertyName("tier")] public int Tier { get; set; }
    [JsonPropertyName("tier_label")] public string TierLabel { get; set; } = "";
    [JsonPropertyName("rank")] public int Rank { get; set; }
    [JsonPropertyName("play")] public int Play { get; set; }
}

public sealed class MetaTierListEntry
{
    [JsonPropertyName("champion_id")] public int ChampionId { get; set; }
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("slug")] public string Slug { get; set; } = "";
    [JsonPropertyName("name_zh")] public string NameZh { get; set; } = "";
    [JsonPropertyName("title_zh")] public string TitleZh { get; set; } = "";
    [JsonPropertyName("display_zh")] public string DisplayZh { get; set; } = "";
    [JsonPropertyName("icon_url")] public string IconUrl { get; set; } = "";
    [JsonPropertyName("position")] public string Position { get; set; } = "";
    [JsonPropertyName("position_zh")] public string PositionZh { get; set; } = "";
    [JsonPropertyName("all_positions")] public List<MetaChampionPositionMini> AllPositions { get; set; } = new();
    [JsonPropertyName("tier")] public int Tier { get; set; }
    [JsonPropertyName("tier_label")] public string TierLabel { get; set; } = "";
    [JsonPropertyName("rank")] public int Rank { get; set; }
    [JsonPropertyName("rank_prev")] public int RankPrev { get; set; }
    [JsonPropertyName("rank_prev_patch")] public int RankPrevPatch { get; set; }
    [JsonPropertyName("rank_delta")] public int RankDelta { get; set; }
    [JsonPropertyName("win_rate")] public double WinRate { get; set; }
    [JsonPropertyName("pick_rate")] public double PickRate { get; set; }
    [JsonPropertyName("ban_rate")] public double BanRate { get; set; }
    [JsonPropertyName("kda")] public double Kda { get; set; }
    [JsonPropertyName("play")] public int Play { get; set; }
    [JsonPropertyName("first_place_rate")] public double FirstPlaceRate { get; set; }
    [JsonPropertyName("avg_place")] public double AvgPlace { get; set; }
    [JsonPropertyName("counters")] public List<MetaCounterMiniRef> Counters { get; set; } = new();
}

public sealed class MetaTierListResponse
{
    [JsonPropertyName("region")] public string Region { get; set; } = "";
    [JsonPropertyName("region_zh")] public string RegionZh { get; set; } = "";
    [JsonPropertyName("mode")] public string Mode { get; set; } = "";
    [JsonPropertyName("mode_zh")] public string ModeZh { get; set; } = "";
    [JsonPropertyName("tier_filter")] public string TierFilter { get; set; } = "";
    [JsonPropertyName("tier_zh")] public string TierZh { get; set; } = "";
    [JsonPropertyName("position")] public string Position { get; set; } = "";
    [JsonPropertyName("patch")] public string Patch { get; set; } = "";
    [JsonPropertyName("updated_at")] public string UpdatedAt { get; set; } = "";
    [JsonPropertyName("data_source")] public string DataSource { get; set; } = "";
    [JsonPropertyName("items")] public List<MetaTierListEntry> Items { get; set; } = new();
}

public sealed class MetaBuildOption
{
    [JsonPropertyName("items")] public List<MetaEntityIconRef> Items { get; set; } = new();
    [JsonPropertyName("play")] public int Play { get; set; }
    [JsonPropertyName("win")] public int Win { get; set; }
    [JsonPropertyName("win_rate")] public double WinRate { get; set; }
    [JsonPropertyName("pick_rate")] public double PickRate { get; set; }
    [JsonPropertyName("first_place_rate")] public double FirstPlaceRate { get; set; }
    [JsonPropertyName("avg_place")] public double AvgPlace { get; set; }
}

public sealed class MetaRuneNodeRef
{
    [JsonPropertyName("id")] public int Id { get; set; }
    [JsonPropertyName("name_zh")] public string NameZh { get; set; } = "";
    [JsonPropertyName("icon_url")] public string IconUrl { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
}

public sealed class MetaRunePageOption
{
    [JsonPropertyName("primary_style")] public MetaRuneNodeRef PrimaryStyle { get; set; } = new();
    [JsonPropertyName("primary_runes")] public List<MetaRuneNodeRef> PrimaryRunes { get; set; } = new();
    [JsonPropertyName("secondary_style")] public MetaRuneNodeRef SecondaryStyle { get; set; } = new();
    [JsonPropertyName("secondary_runes")] public List<MetaRuneNodeRef> SecondaryRunes { get; set; } = new();
    [JsonPropertyName("stat_shards")] public List<MetaRuneNodeRef> StatShards { get; set; } = new();
    [JsonPropertyName("play")] public int Play { get; set; }
    [JsonPropertyName("win")] public int Win { get; set; }
    [JsonPropertyName("win_rate")] public double WinRate { get; set; }
    [JsonPropertyName("pick_rate")] public double PickRate { get; set; }
}

public sealed class MetaSkillBuildOption
{
    [JsonPropertyName("priority_text")] public string PriorityText { get; set; } = "";
    [JsonPropertyName("mastery_order")] public List<string> MasteryOrder { get; set; } = new();
    [JsonPropertyName("order")] public List<string> Order { get; set; } = new();
    [JsonPropertyName("play")] public int Play { get; set; }
    [JsonPropertyName("win")] public int Win { get; set; }
    [JsonPropertyName("win_rate")] public double WinRate { get; set; }
    [JsonPropertyName("pick_rate")] public double PickRate { get; set; }
}

public sealed class MetaMatchupEntry
{
    [JsonPropertyName("opponent_id")] public int OpponentId { get; set; }
    [JsonPropertyName("opponent_key")] public string OpponentKey { get; set; } = "";
    [JsonPropertyName("opponent_name_zh")] public string OpponentNameZh { get; set; } = "";
    [JsonPropertyName("opponent_icon_url")] public string OpponentIconUrl { get; set; } = "";
    [JsonPropertyName("play")] public int Play { get; set; }
    [JsonPropertyName("win")] public int Win { get; set; }
    [JsonPropertyName("win_rate")] public double WinRate { get; set; }
    [JsonPropertyName("opponent_win_rate")] public double OpponentWinRate { get; set; }
    [JsonPropertyName("delta")] public double Delta { get; set; }
}

public sealed class MetaSynergyEntry
{
    [JsonPropertyName("ally_id")] public int AllyId { get; set; }
    [JsonPropertyName("ally_key")] public string AllyKey { get; set; } = "";
    [JsonPropertyName("ally_name_zh")] public string AllyNameZh { get; set; } = "";
    [JsonPropertyName("ally_icon_url")] public string AllyIconUrl { get; set; } = "";
    [JsonPropertyName("position")] public string Position { get; set; } = "";
    [JsonPropertyName("position_zh")] public string PositionZh { get; set; } = "";
    [JsonPropertyName("play")] public int Play { get; set; }
    [JsonPropertyName("win")] public int Win { get; set; }
    [JsonPropertyName("win_rate")] public double WinRate { get; set; }
    [JsonPropertyName("tier_label")] public string TierLabel { get; set; } = "";
}

public sealed class MetaTrendPoint
{
    [JsonPropertyName("version")] public string Version { get; set; } = "";
    [JsonPropertyName("win_rate")] public double WinRate { get; set; }
    [JsonPropertyName("pick_rate")] public double PickRate { get; set; }
    [JsonPropertyName("ban_rate")] public double BanRate { get; set; }
    [JsonPropertyName("rank")] public int Rank { get; set; }
}

public sealed class MetaGameLengthPoint
{
    [JsonPropertyName("bucket_label")] public string BucketLabel { get; set; } = "";
    [JsonPropertyName("minute_mark")] public int MinuteMark { get; set; }
    [JsonPropertyName("win_rate")] public double WinRate { get; set; }
    [JsonPropertyName("average_rate")] public double AverageRate { get; set; }
    [JsonPropertyName("rank")] public int Rank { get; set; }
}

public sealed class MetaRegionCompareEntry
{
    [JsonPropertyName("region")] public string Region { get; set; } = "";
    [JsonPropertyName("region_zh")] public string RegionZh { get; set; } = "";
    [JsonPropertyName("position")] public string Position { get; set; } = "";
    [JsonPropertyName("tier_label")] public string TierLabel { get; set; } = "";
    [JsonPropertyName("rank")] public int Rank { get; set; }
    [JsonPropertyName("win_rate")] public double WinRate { get; set; }
    [JsonPropertyName("pick_rate")] public double PickRate { get; set; }
    [JsonPropertyName("ban_rate")] public double BanRate { get; set; }
    [JsonPropertyName("kda")] public double Kda { get; set; }
    [JsonPropertyName("play")] public int Play { get; set; }
}

public sealed class MetaAugmentEntry
{
    [JsonPropertyName("id")] public int Id { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("rarity")] public int Rarity { get; set; }
    [JsonPropertyName("rarity_label")] public string RarityLabel { get; set; } = "";
    [JsonPropertyName("icon_url")] public string IconUrl { get; set; } = "";
    [JsonPropertyName("tier")] public int Tier { get; set; }
    [JsonPropertyName("tier_label")] public string TierLabel { get; set; } = "";
    [JsonPropertyName("win_rate")] public double WinRate { get; set; }
    [JsonPropertyName("pick_rate")] public double PickRate { get; set; }
    [JsonPropertyName("play")] public int Play { get; set; }
    [JsonPropertyName("performance")] public double Performance { get; set; }
}

public sealed class MetaMayhemAugmentChampionFit
{
    [JsonPropertyName("champion_id")] public int ChampionId { get; set; }
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("name_zh")] public string NameZh { get; set; } = "";
    [JsonPropertyName("icon_url")] public string IconUrl { get; set; } = "";
    [JsonPropertyName("tier")] public int Tier { get; set; }
    [JsonPropertyName("tier_label")] public string TierLabel { get; set; } = "";
    [JsonPropertyName("performance")] public double Performance { get; set; }
    [JsonPropertyName("pick_rate")] public double PickRate { get; set; }
    [JsonPropertyName("est_win_rate")] public double EstWinRate { get; set; }
}

public sealed class MetaMayhemAugmentCatalogItem
{
    [JsonPropertyName("id")] public int Id { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("rarity")] public int Rarity { get; set; }
    [JsonPropertyName("rarity_label")] public string RarityLabel { get; set; } = "";
    [JsonPropertyName("icon_url")] public string IconUrl { get; set; } = "";
    [JsonPropertyName("tier")] public int Tier { get; set; }
    [JsonPropertyName("tier_label")] public string TierLabel { get; set; } = "";
    [JsonPropertyName("performance")] public double Performance { get; set; }
    [JsonPropertyName("pick_rate")] public double PickRate { get; set; }
    [JsonPropertyName("est_win_rate")] public double EstWinRate { get; set; }
    [JsonPropertyName("is_new")] public bool IsNew { get; set; }
    [JsonPropertyName("champions")] public List<MetaMayhemAugmentChampionFit> Champions { get; set; } = new();
}

public sealed class MetaMayhemAugmentCatalogResponse
{
    [JsonPropertyName("patch")] public string Patch { get; set; } = "";
    [JsonPropertyName("updated_at")] public string UpdatedAt { get; set; } = "";
    [JsonPropertyName("data_source")] public string DataSource { get; set; } = "";
    [JsonPropertyName("total")] public int Total { get; set; }
    [JsonPropertyName("items")] public List<MetaMayhemAugmentCatalogItem> Items { get; set; } = new();
}

public sealed class MetaProAccountPreset
{
    [JsonPropertyName("player")] public string Player { get; set; } = "";
    [JsonPropertyName("team")] public string Team { get; set; } = "";
    [JsonPropertyName("role")] public string Role { get; set; } = "";
    [JsonPropertyName("region")] public string Region { get; set; } = "";
    [JsonPropertyName("region_zh")] public string RegionZh { get; set; } = "";
    [JsonPropertyName("riot_id")] public string RiotId { get; set; } = "";
    [JsonPropertyName("label")] public string Label { get; set; } = "";
    [JsonPropertyName("is_verified")] public bool IsVerified { get; set; }
}

public sealed class MetaProAccountsResponse
{
    [JsonPropertyName("updated_at")] public string UpdatedAt { get; set; } = "";
    [JsonPropertyName("items")] public List<MetaProAccountPreset> Items { get; set; } = new();
}

public sealed class MetaTftItemRef
{
    [JsonPropertyName("api_name")] public string ApiName { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("category")] public string Category { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("composition")] public List<string> Composition { get; set; } = new();
    [JsonPropertyName("icon_url")] public string IconUrl { get; set; } = "";
}

public sealed class MetaTftTraitRef
{
    [JsonPropertyName("api_name")] public string ApiName { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("count")] public int Count { get; set; }
    [JsonPropertyName("style")] public string Style { get; set; } = "";
    [JsonPropertyName("icon_url")] public string IconUrl { get; set; } = "";
}

public sealed class MetaTftDeckUnit
{
    [JsonPropertyName("api_name")] public string ApiName { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("cost")] public int Cost { get; set; }
    [JsonPropertyName("tier")] public int Tier { get; set; }
    [JsonPropertyName("x")] public int X { get; set; }
    [JsonPropertyName("y")] public int Y { get; set; }
    [JsonPropertyName("is_core")] public bool IsCore { get; set; }
    [JsonPropertyName("priority")] public int Priority { get; set; }
    [JsonPropertyName("icon_url")] public string IconUrl { get; set; } = "";
    [JsonPropertyName("items")] public List<MetaTftItemRef> Items { get; set; } = new();
}

public sealed class MetaTftDeckEntry
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("tier")] public string Tier { get; set; } = "";
    [JsonPropertyName("op_score")] public double OpScore { get; set; }
    [JsonPropertyName("cost")] public int Cost { get; set; }
    [JsonPropertyName("team_code")] public string TeamCode { get; set; } = "";
    [JsonPropertyName("avg_place")] public double AvgPlace { get; set; }
    [JsonPropertyName("top4_rate")] public double Top4Rate { get; set; }
    [JsonPropertyName("win_rate")] public double WinRate { get; set; }
    [JsonPropertyName("pick_rate")] public double PickRate { get; set; }
    [JsonPropertyName("play_count")] public int PlayCount { get; set; }
    [JsonPropertyName("source")] public string Source { get; set; } = "";
    [JsonPropertyName("traits")] public List<MetaTftTraitRef> Traits { get; set; } = new();
    [JsonPropertyName("units")] public List<MetaTftDeckUnit> Units { get; set; } = new();
}

public sealed class MetaTftChampionStat
{
    [JsonPropertyName("api_name")] public string ApiName { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("cost")] public int Cost { get; set; }
    [JsonPropertyName("icon_url")] public string IconUrl { get; set; } = "";
    [JsonPropertyName("tier")] public string Tier { get; set; } = "";
    [JsonPropertyName("avg_place")] public double AvgPlace { get; set; }
    [JsonPropertyName("top4_rate")] public double Top4Rate { get; set; }
    [JsonPropertyName("win_rate")] public double WinRate { get; set; }
    [JsonPropertyName("play_count")] public int PlayCount { get; set; }
    [JsonPropertyName("bis_items")] public List<MetaTftItemRef> BisItems { get; set; } = new();
}

public sealed class MetaTftAugmentEntry
{
    [JsonPropertyName("api_name")] public string ApiName { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("tier")] public string Tier { get; set; } = "";
    [JsonPropertyName("tier_label")] public string TierLabel { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("icon_url")] public string IconUrl { get; set; } = "";
}

public sealed class MetaTftBootstrapResponse
{
    [JsonPropertyName("patch")] public string Patch { get; set; } = "";
    [JsonPropertyName("set_number")] public int SetNumber { get; set; }
    [JsonPropertyName("updated_at")] public string UpdatedAt { get; set; } = "";
    [JsonPropertyName("data_source")] public string DataSource { get; set; } = "";
    [JsonPropertyName("decks")] public List<MetaTftDeckEntry> Decks { get; set; } = new();
    [JsonPropertyName("champions")] public List<MetaTftChampionStat> Champions { get; set; } = new();
    [JsonPropertyName("augments")] public List<MetaTftAugmentEntry> Augments { get; set; } = new();
    [JsonPropertyName("items")] public List<MetaTftItemRef> Items { get; set; } = new();
}

public sealed class MetaSkinStatEntry
{
    [JsonPropertyName("rank")] public int Rank { get; set; }
    [JsonPropertyName("skin_id")] public int SkinId { get; set; }
    [JsonPropertyName("skin_name")] public string SkinName { get; set; } = "";
}

public sealed class MetaLeaderboardEntry
{
    [JsonPropertyName("rank")] public int Rank { get; set; }
    [JsonPropertyName("game_name")] public string GameName { get; set; } = "";
    [JsonPropertyName("tag_line")] public string TagLine { get; set; } = "";
    [JsonPropertyName("riot_id")] public string RiotId { get; set; } = "";
    [JsonPropertyName("tier")] public string Tier { get; set; } = "";
    [JsonPropertyName("division")] public string Division { get; set; } = "";
    [JsonPropertyName("lp")] public int Lp { get; set; }
    [JsonPropertyName("play")] public int Play { get; set; }
    [JsonPropertyName("win")] public int Win { get; set; }
    [JsonPropertyName("lose")] public int Lose { get; set; }
    [JsonPropertyName("win_rate")] public double WinRate { get; set; }
    [JsonPropertyName("kda")] public string Kda { get; set; } = "";
    [JsonPropertyName("avg_damage")] public int AvgDamage { get; set; }
    [JsonPropertyName("op_score")] public double OpScore { get; set; }
    [JsonPropertyName("icon_url")] public string IconUrl { get; set; } = "";
    [JsonPropertyName("tier_icon_url")] public string TierIconUrl { get; set; } = "";
}

public sealed class MetaChampionAnalyticsResponse
{
    [JsonPropertyName("encyclopedia")] public MetaChampionEncyclopedia Encyclopedia { get; set; } = new();
    [JsonPropertyName("region")] public string Region { get; set; } = "";
    [JsonPropertyName("region_zh")] public string RegionZh { get; set; } = "";
    [JsonPropertyName("mode")] public string Mode { get; set; } = "";
    [JsonPropertyName("mode_zh")] public string ModeZh { get; set; } = "";
    [JsonPropertyName("tier_filter")] public string TierFilter { get; set; } = "";
    [JsonPropertyName("tier_zh")] public string TierZh { get; set; } = "";
    [JsonPropertyName("position")] public string Position { get; set; } = "";
    [JsonPropertyName("position_zh")] public string PositionZh { get; set; } = "";
    [JsonPropertyName("patch")] public string Patch { get; set; } = "";
    [JsonPropertyName("tier_label")] public string TierLabel { get; set; } = "";
    [JsonPropertyName("rank")] public int Rank { get; set; }
    [JsonPropertyName("win_rate")] public double WinRate { get; set; }
    [JsonPropertyName("pick_rate")] public double PickRate { get; set; }
    [JsonPropertyName("ban_rate")] public double BanRate { get; set; }
    [JsonPropertyName("kda")] public double Kda { get; set; }
    [JsonPropertyName("play")] public int Play { get; set; }
    [JsonPropertyName("first_place_rate")] public double FirstPlaceRate { get; set; }
    [JsonPropertyName("avg_place")] public double AvgPlace { get; set; }
    [JsonPropertyName("positions")] public List<MetaChampionPositionMini> Positions { get; set; } = new();
    [JsonPropertyName("starter_items")] public List<MetaBuildOption> StarterItems { get; set; } = new();
    [JsonPropertyName("boots")] public List<MetaBuildOption> Boots { get; set; } = new();
    [JsonPropertyName("core_items")] public List<MetaBuildOption> CoreItems { get; set; } = new();
    [JsonPropertyName("last_items")] public List<MetaEntityIconRef> LastItems { get; set; } = new();
    [JsonPropertyName("prism_items")] public List<MetaBuildOption> PrismItems { get; set; } = new();
    [JsonPropertyName("summoner_spells")] public List<MetaBuildOption> SummonerSpells { get; set; } = new();
    [JsonPropertyName("runes")] public List<MetaRunePageOption> Runes { get; set; } = new();
    [JsonPropertyName("skills")] public List<MetaSkillBuildOption> Skills { get; set; } = new();
    [JsonPropertyName("counters_easy")] public List<MetaMatchupEntry> CountersEasy { get; set; } = new();
    [JsonPropertyName("counters_hard")] public List<MetaMatchupEntry> CountersHard { get; set; } = new();
    [JsonPropertyName("synergies")] public List<MetaSynergyEntry> Synergies { get; set; } = new();
    [JsonPropertyName("trends")] public List<MetaTrendPoint> Trends { get; set; } = new();
    [JsonPropertyName("game_lengths")] public List<MetaGameLengthPoint> GameLengths { get; set; } = new();
    [JsonPropertyName("region_comparisons")] public List<MetaRegionCompareEntry> RegionComparisons { get; set; } = new();
    [JsonPropertyName("augments")] public List<MetaAugmentEntry> Augments { get; set; } = new();
    [JsonPropertyName("skins")] public List<MetaSkinStatEntry> Skins { get; set; } = new();
    [JsonPropertyName("leaderboard")] public List<MetaLeaderboardEntry> Leaderboard { get; set; } = new();
    [JsonPropertyName("updated_at")] public string UpdatedAt { get; set; } = "";
}

public sealed class MetaBootstrapResponse
{
    [JsonPropertyName("patch")] public string Patch { get; set; } = "";
    [JsonPropertyName("ddragon_version")] public string DataDragonVersion { get; set; } = "";
    [JsonPropertyName("updated_at")] public string UpdatedAt { get; set; } = "";
    [JsonPropertyName("data_source")] public string DataSource { get; set; } = "";
    [JsonPropertyName("regions")] public List<MetaSelectOption> Regions { get; set; } = new();
    [JsonPropertyName("modes")] public List<MetaSelectOption> Modes { get; set; } = new();
    [JsonPropertyName("tiers")] public List<MetaSelectOption> Tiers { get; set; } = new();
    [JsonPropertyName("positions")] public List<MetaSelectOption> Positions { get; set; } = new();
    [JsonPropertyName("champions")] public List<MetaChampionCatalogEntry> Champions { get; set; } = new();
    [JsonPropertyName("default_tier_list")] public MetaTierListResponse? DefaultTierList { get; set; }
    [JsonPropertyName("korea_tier_list")] public MetaTierListResponse? KoreaTierList { get; set; }
    [JsonPropertyName("aram_tier_list")] public MetaTierListResponse? AramTierList { get; set; }
    [JsonPropertyName("arena_tier_list")] public MetaTierListResponse? ArenaTierList { get; set; }
}

public sealed class MetaSummonerRankEntry
{
    [JsonPropertyName("queue_type")] public string QueueType { get; set; } = "";
    [JsonPropertyName("tier")] public string Tier { get; set; } = "";
    [JsonPropertyName("division")] public string Division { get; set; } = "";
    [JsonPropertyName("lp")] public int Lp { get; set; }
    [JsonPropertyName("wins")] public int Wins { get; set; }
    [JsonPropertyName("losses")] public int Losses { get; set; }
    [JsonPropertyName("win_rate")] public double WinRate { get; set; }
    [JsonPropertyName("tier_icon_url")] public string TierIconUrl { get; set; } = "";
}

public sealed class MetaSummonerChampionStat
{
    [JsonPropertyName("champion_id")] public int ChampionId { get; set; }
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("name_zh")] public string NameZh { get; set; } = "";
    [JsonPropertyName("icon_url")] public string IconUrl { get; set; } = "";
    [JsonPropertyName("play")] public int Play { get; set; }
    [JsonPropertyName("win")] public int Win { get; set; }
    [JsonPropertyName("lose")] public int Lose { get; set; }
    [JsonPropertyName("win_rate")] public double WinRate { get; set; }
    [JsonPropertyName("kda")] public string Kda { get; set; } = "";
    [JsonPropertyName("avg_damage")] public int AvgDamage { get; set; }
    [JsonPropertyName("avg_op_score")] public double AvgOpScore { get; set; }
}

public sealed class MetaSummonerMatchParticipant
{
    [JsonPropertyName("riot_id")] public string RiotId { get; set; } = "";
    [JsonPropertyName("team_key")] public string TeamKey { get; set; } = "";
    [JsonPropertyName("position")] public string Position { get; set; } = "";
    [JsonPropertyName("position_zh")] public string PositionZh { get; set; } = "";
    [JsonPropertyName("champion_id")] public int ChampionId { get; set; }
    [JsonPropertyName("champion_key")] public string ChampionKey { get; set; } = "";
    [JsonPropertyName("champion_name_zh")] public string ChampionNameZh { get; set; } = "";
    [JsonPropertyName("champion_icon_url")] public string ChampionIconUrl { get; set; } = "";
    [JsonPropertyName("level")] public int Level { get; set; }
    [JsonPropertyName("kills")] public int Kills { get; set; }
    [JsonPropertyName("deaths")] public int Deaths { get; set; }
    [JsonPropertyName("assists")] public int Assists { get; set; }
    [JsonPropertyName("cs")] public int Cs { get; set; }
    [JsonPropertyName("damage")] public int Damage { get; set; }
    [JsonPropertyName("gold")] public int Gold { get; set; }
    [JsonPropertyName("damage_taken")] public int DamageTaken { get; set; }
    [JsonPropertyName("vision_score")] public int VisionScore { get; set; }
    [JsonPropertyName("kill_participation")] public double KillParticipation { get; set; }
    [JsonPropertyName("damage_share")] public double DamageShare { get; set; }
    [JsonPropertyName("cs_per_min")] public double CsPerMin { get; set; }
    [JsonPropertyName("dpm")] public int DamagePerMin { get; set; }
    [JsonPropertyName("gpm")] public int GoldPerMin { get; set; }
    [JsonPropertyName("multi_kill_label")] public string MultiKillLabel { get; set; } = "";
    [JsonPropertyName("is_mvp")] public bool IsMvp { get; set; }
    [JsonPropertyName("is_svp")] public bool IsSvp { get; set; }
    [JsonPropertyName("op_score")] public double OpScore { get; set; }
    [JsonPropertyName("op_score_rank")] public int OpScoreRank { get; set; }
    [JsonPropertyName("result")] public string Result { get; set; } = "";
    [JsonPropertyName("items")] public List<MetaEntityIconRef> Items { get; set; } = new();
    [JsonPropertyName("spells")] public List<MetaEntityIconRef> Spells { get; set; } = new();
    [JsonPropertyName("primary_rune")] public MetaRuneNodeRef? PrimaryRune { get; set; }
}

public sealed class MetaSummonerMatchEntry
{
    [JsonPropertyName("game_id")] public string GameId { get; set; } = "";
    [JsonPropertyName("created_at")] public string CreatedAt { get; set; } = "";
    [JsonPropertyName("game_type")] public string GameType { get; set; } = "";
    [JsonPropertyName("game_map")] public string GameMap { get; set; } = "";
    [JsonPropertyName("duration_sec")] public int DurationSec { get; set; }
    [JsonPropertyName("average_tier")] public string AverageTier { get; set; } = "";
    [JsonPropertyName("result")] public string Result { get; set; } = "";
    [JsonPropertyName("focus")] public MetaSummonerMatchParticipant Focus { get; set; } = new();
    [JsonPropertyName("participants")] public List<MetaSummonerMatchParticipant> Participants { get; set; } = new();
}

public sealed class MetaSummonerProfileResponse
{
    [JsonPropertyName("riot_id")] public string RiotId { get; set; } = "";
    [JsonPropertyName("game_name")] public string GameName { get; set; } = "";
    [JsonPropertyName("tag_line")] public string TagLine { get; set; } = "";
    [JsonPropertyName("region")] public string Region { get; set; } = "";
    [JsonPropertyName("region_zh")] public string RegionZh { get; set; } = "";
    [JsonPropertyName("level")] public int Level { get; set; }
    [JsonPropertyName("profile_icon_url")] public string ProfileIconUrl { get; set; } = "";
    [JsonPropertyName("pro_nickname")] public string ProNickname { get; set; } = "";
    [JsonPropertyName("pro_team")] public string ProTeam { get; set; } = "";
    [JsonPropertyName("estimated_mmr")] public int EstimatedMmr { get; set; }
    [JsonPropertyName("mmr_grade")] public string MmrGrade { get; set; } = "";
    [JsonPropertyName("mmr_tier_hint")] public string MmrTierHint { get; set; } = "";
    [JsonPropertyName("avg_op_score")] public double AvgOpScore { get; set; }
    [JsonPropertyName("recent_win_rate")] public double RecentWinRate { get; set; }
    [JsonPropertyName("avg_kda_ratio")] public double AvgKdaRatio { get; set; }
    [JsonPropertyName("avg_kda_line")] public string AvgKdaLine { get; set; } = "";
    [JsonPropertyName("avg_kp")] public double AvgKp { get; set; }
    [JsonPropertyName("avg_dmg_share")] public double AvgDmgShare { get; set; }
    [JsonPropertyName("avg_cs_per_min")] public double AvgCsPerMin { get; set; }
    [JsonPropertyName("avg_dpm")] public int AvgDpm { get; set; }
    [JsonPropertyName("avg_gpm")] public int AvgGpm { get; set; }
    [JsonPropertyName("avg_vision")] public double AvgVision { get; set; }
    [JsonPropertyName("mvp_count")] public int MvpCount { get; set; }
    [JsonPropertyName("svp_count")] public int SvpCount { get; set; }
    [JsonPropertyName("current_streak")] public int CurrentStreak { get; set; }
    [JsonPropertyName("ranks")] public List<MetaSummonerRankEntry> Ranks { get; set; } = new();
    [JsonPropertyName("top_champions")] public List<MetaSummonerChampionStat> TopChampions { get; set; } = new();
    [JsonPropertyName("recent_matches")] public List<MetaSummonerMatchEntry> RecentMatches { get; set; } = new();
    [JsonPropertyName("updated_at")] public string UpdatedAt { get; set; } = "";
}

public sealed partial class VaultApiClient
{
    public string? LastMetaError { get; private set; }

    public async Task<MetaBootstrapResponse?> GetMetaBootstrapAsync(bool forceRefresh = false, CancellationToken ct = default)
    {
        var q = forceRefresh ? "?refresh=1" : "";
        return await GetJsonWithSessionCacheAsync<MetaBootstrapResponse>(
            $"/api/v1/meta/bootstrap{q}",
            "meta:bootstrap",
            TimeSpan.FromSeconds(45),
            useSessionCache: !forceRefresh,
            ct).ConfigureAwait(false);
    }

    public async Task<MetaTierListResponse?> GetMetaTierListAsync(
        string region = "kr",
        string mode = "ranked",
        string tier = "emerald_plus",
        string position = "all",
        bool forceRefresh = false,
        CancellationToken ct = default)
    {
        var path = $"/api/v1/meta/tierlist?region={Uri.EscapeDataString(region)}&mode={Uri.EscapeDataString(mode)}&tier={Uri.EscapeDataString(tier)}&position={Uri.EscapeDataString(position)}" +
                   (forceRefresh ? "&refresh=1" : "");
        var cacheKey = $"meta:tl:{region}:{mode}:{tier}:{position}".ToLowerInvariant();
        return await GetJsonWithSessionCacheAsync<MetaTierListResponse>(
            path,
            cacheKey,
            TimeSpan.FromSeconds(45),
            useSessionCache: !forceRefresh,
            ct).ConfigureAwait(false);
    }

    public async Task<MetaChampionAnalyticsResponse?> GetMetaChampionDetailAsync(
        string championKeyOrId,
        string region = "kr",
        string mode = "ranked",
        string tier = "emerald_plus",
        string position = "all",
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(championKeyOrId)) return null;
        var path = $"/api/v1/meta/champion?id={Uri.EscapeDataString(championKeyOrId)}&region={Uri.EscapeDataString(region)}&mode={Uri.EscapeDataString(mode)}&tier={Uri.EscapeDataString(tier)}&position={Uri.EscapeDataString(position)}";
        var cacheKey = $"meta:champ:{championKeyOrId}:{region}:{mode}:{tier}:{position}".ToLowerInvariant();
        return await GetJsonWithSessionCacheAsync<MetaChampionAnalyticsResponse>(
            path,
            cacheKey,
            TimeSpan.FromSeconds(45),
            useSessionCache: true,
            ct).ConfigureAwait(false);
    }

    public async Task<MetaSummonerProfileResponse?> GetMetaSummonerProfileAsync(
        string region,
        string riotId,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(riotId)) return null;
        var path = $"/api/v1/meta/summoner?region={Uri.EscapeDataString(region)}&riot_id={Uri.EscapeDataString(riotId)}";
        var cacheKey = $"meta:sum:{region}:{riotId}".ToLowerInvariant();
        return await GetJsonWithSessionCacheAsync<MetaSummonerProfileResponse>(
            path,
            cacheKey,
            TimeSpan.FromSeconds(45),
            useSessionCache: true,
            ct).ConfigureAwait(false);
    }

    public async Task<MetaSummonerMatchEntry?> GetMetaMatchDetailAsync(
        string region,
        string gameId,
        string createdAt,
        string riotId,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(gameId)) return null;
        var path = $"/api/v1/meta/match?region={Uri.EscapeDataString(region)}&game_id={Uri.EscapeDataString(gameId)}&created_at={Uri.EscapeDataString(createdAt)}&riot_id={Uri.EscapeDataString(riotId)}";
        var cacheKey = $"meta:match:{region}:{gameId}".ToLowerInvariant();
        return await GetJsonWithSessionCacheAsync<MetaSummonerMatchEntry>(
            path,
            cacheKey,
            TimeSpan.FromSeconds(30),
            useSessionCache: true,
            ct).ConfigureAwait(false);
    }

    public async Task<MetaMayhemAugmentCatalogResponse?> GetMetaAugmentsAsync(
        bool forceRefresh = false,
        CancellationToken ct = default)
    {
        var q = forceRefresh ? "?refresh=1" : "";
        return await GetJsonWithSessionCacheAsync<MetaMayhemAugmentCatalogResponse>(
            $"/api/v1/meta/augments{q}",
            "meta:mayhem:augments",
            TimeSpan.FromSeconds(45),
            useSessionCache: !forceRefresh,
            ct).ConfigureAwait(false);
    }

    public async Task<MetaProAccountsResponse?> GetMetaProAccountsAsync(
        string? query = null,
        CancellationToken ct = default)
    {
        var q = string.IsNullOrWhiteSpace(query) ? "" : $"?q={Uri.EscapeDataString(query.Trim())}";
        return await GetJsonWithSessionCacheAsync<MetaProAccountsResponse>(
            $"/api/v1/meta/pro-accounts{q}",
            $"meta:pros:{(query ?? "").ToLowerInvariant()}",
            TimeSpan.FromSeconds(25),
            useSessionCache: string.IsNullOrWhiteSpace(query),
            ct).ConfigureAwait(false);
    }

    public async Task<MetaTftBootstrapResponse?> GetMetaTftBootstrapAsync(
        bool forceRefresh = false,
        CancellationToken ct = default)
    {
        var q = forceRefresh ? "?refresh=1" : "";
        return await GetJsonWithSessionCacheAsync<MetaTftBootstrapResponse>(
            $"/api/v1/meta/tft/bootstrap{q}",
            "meta:tft:bootstrap",
            TimeSpan.FromSeconds(45),
            useSessionCache: !forceRefresh,
            ct).ConfigureAwait(false);
    }
}
