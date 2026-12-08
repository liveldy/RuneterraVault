package meta

import (
	"context"
	"net/http"
)

// Config configures the OP.GG, Riot Data Dragon, and Tencent CN live meta analytics proxy service.
type Config struct {
	DataDragonBaseURL    string
	OpggAPIBaseURL       string
	OpggWebBaseURL       string
	OpggMCPURL           string
	TencentGuidesBaseURL string
	TencentKiwiURL       string
	HextechMayhemURL     string
	BlitzAPIBaseURL      string
	MetaTFTCompsURL      string
	CacheDir             string
}

// SelectOption represents a labeled UI selector choice (region, mode, tier, position).
type SelectOption struct {
	Key   string `json:"key"`
	Label string `json:"label"`
	Group string `json:"group,omitempty"`
}

// ChampionSpellInfo describes one champion passive or active Q/W/E/R ability in zh_CN.
type ChampionSpellInfo struct {
	Slot        string `json:"slot"` // P, Q, W, E, R
	ID          string `json:"id"`
	Name        string `json:"name"`
	Description string `json:"description"`
	Cooldown    string `json:"cooldown,omitempty"`
	Cost        string `json:"cost,omitempty"`
	Range       string `json:"range,omitempty"`
	IconURL     string `json:"icon_url"`
}

// ChampionStatsBase contains level-1 values and per-level growth curves from Data Dragon.
type ChampionStatsBase struct {
	HP                 float64 `json:"hp"`
	HPPerLevel         float64 `json:"hp_per_level"`
	MP                 float64 `json:"mp"`
	MPPerLevel         float64 `json:"mp_per_level"`
	Partype            string  `json:"partype"`
	MoveSpeed          float64 `json:"move_speed"`
	Armor              float64 `json:"armor"`
	ArmorPerLevel      float64 `json:"armor_per_level"`
	MagicResist        float64 `json:"magic_resist"`
	MagicResistPerLvl  float64 `json:"magic_resist_per_level"`
	AttackRange        float64 `json:"attack_range"`
	HPRegen            float64 `json:"hp_regen"`
	HPRegenPerLevel    float64 `json:"hp_regen_per_level"`
	MPRegen            float64 `json:"mp_regen"`
	MPRegenPerLevel    float64 `json:"mp_regen_per_level"`
	AttackDamage       float64 `json:"attack_damage"`
	AttackDamagePerLvl float64 `json:"attack_damage_per_level"`
	AttackSpeed        float64 `json:"attack_speed"`
	AttackSpeedPerLvl  float64 `json:"attack_speed_per_level"`
	AttackRating       int     `json:"attack_rating"`
	DefenseRating      int     `json:"defense_rating"`
	MagicRating        int     `json:"magic_rating"`
	Difficulty         int     `json:"difficulty"`
}

// ChampionEncyclopedia holds localized static hero data (bio, tips, skills, base stats, icons).
type ChampionEncyclopedia struct {
	ChampionID   int                 `json:"champion_id"`
	Key          string              `json:"key"`
	Slug         string              `json:"slug"`
	NameEn       string              `json:"name_en"`
	TitleZh      string              `json:"title_zh"`
	NameZh       string              `json:"name_zh"`
	DisplayZh    string              `json:"display_zh"`
	Tags         []string            `json:"tags"`
	TagsZh       []string            `json:"tags_zh"`
	IconURL      string              `json:"icon_url"`
	SplashURL    string              `json:"splash_url"`
	Lore         string              `json:"lore"`
	AllyTips     []string            `json:"ally_tips,omitempty"`
	EnemyTips    []string            `json:"enemy_tips,omitempty"`
	Stats        ChampionStatsBase   `json:"stats"`
	Passive      ChampionSpellInfo   `json:"passive"`
	Spells       []ChampionSpellInfo `json:"spells"`
	DefaultLane  string              `json:"default_lane,omitempty"`
}

// ChampionCatalogEntry is the slim static entry returned inside /bootstrap for instant search/preload.
type ChampionCatalogEntry struct {
	ChampionID  int      `json:"champion_id"`
	Key         string   `json:"key"`
	Slug        string   `json:"slug"`
	NameZh      string   `json:"name_zh"`
	TitleZh     string   `json:"title_zh"`
	DisplayZh   string   `json:"display_zh"`
	TagsZh      []string `json:"tags_zh"`
	IconURL     string   `json:"icon_url"`
	DefaultLane string   `json:"default_lane,omitempty"`
}

// EntityIconRef describes a localized item, rune, spell, or champion badge.
type EntityIconRef struct {
	ID          int    `json:"id"`
	NameZh      string `json:"name_zh"`
	IconURL     string `json:"icon_url"`
	Description string `json:"description,omitempty"`
	GoldTotal   int    `json:"gold_total,omitempty"`
}

// CounterMiniRef is a compact counter thumbnail inside tier list rows.
type CounterMiniRef struct {
	ChampionID int     `json:"champion_id"`
	Key        string  `json:"key"`
	NameZh     string  `json:"name_zh"`
	IconURL    string  `json:"icon_url"`
	WinRate    float64 `json:"win_rate"`
	Play       int     `json:"play"`
}

// ChampionPositionMini summarizes one lane share for a champion.
type ChampionPositionMini struct {
	Position   string  `json:"position"`
	PositionZh string  `json:"position_zh"`
	WinRate    float64 `json:"win_rate"`
	PickRate   float64 `json:"pick_rate"`
	BanRate    float64 `json:"ban_rate"`
	RoleRate   float64 `json:"role_rate"`
	KDA        float64 `json:"kda"`
	Tier       int     `json:"tier"`
	TierLabel  string  `json:"tier_label"`
	Rank       int     `json:"rank"`
	Play       int     `json:"play"`
}

// TierListEntry represents one champion+position row in a region/mode/tier leaderboard.
type TierListEntry struct {
	ChampionID     int                    `json:"champion_id"`
	Key            string                 `json:"key"`
	Slug           string                 `json:"slug"`
	NameZh         string                 `json:"name_zh"`
	TitleZh        string                 `json:"title_zh"`
	DisplayZh      string                 `json:"display_zh"`
	IconURL        string                 `json:"icon_url"`
	Position       string                 `json:"position"`
	PositionZh     string                 `json:"position_zh"`
	AllPositions   []ChampionPositionMini `json:"all_positions,omitempty"`
	Tier           int                    `json:"tier"`
	TierLabel      string                 `json:"tier_label"`
	Rank           int                    `json:"rank"`
	RankPrev       int                    `json:"rank_prev"`
	RankPrevPatch  int                    `json:"rank_prev_patch"`
	RankDelta      int                    `json:"rank_delta"`
	WinRate        float64                `json:"win_rate"`
	PickRate       float64                `json:"pick_rate"`
	BanRate        float64                `json:"ban_rate"`
	KDA            float64                `json:"kda"`
	Play           int                    `json:"play"`
	FirstPlaceRate float64                `json:"first_place_rate,omitempty"` // Arena 1st-place %
	AvgPlace       float64                `json:"avg_place,omitempty"`        // Arena average placement
	Counters       []CounterMiniRef       `json:"counters,omitempty"`
}

// TierListResponse is returned by GET /api/v1/meta/tierlist.
type TierListResponse struct {
	Region     string          `json:"region"`
	RegionZh   string          `json:"region_zh"`
	Mode       string          `json:"mode"`
	ModeZh     string          `json:"mode_zh"`
	TierFilter string          `json:"tier_filter"`
	TierZh     string          `json:"tier_zh"`
	Position   string          `json:"position"`
	Patch      string          `json:"patch"`
	UpdatedAt  string          `json:"updated_at"`
	DataSource string          `json:"data_source"`
	Items      []TierListEntry `json:"items"`
}

// BuildOption represents one item/boots/spell build cluster with match metrics.
type BuildOption struct {
	Items          []EntityIconRef `json:"items"`
	Play           int             `json:"play"`
	Win            int             `json:"win"`
	WinRate        float64         `json:"win_rate"`
	PickRate       float64         `json:"pick_rate"`
	FirstPlaceRate float64         `json:"first_place_rate,omitempty"`
	AvgPlace       float64         `json:"avg_place,omitempty"`
}

// RuneNodeRef describes a single rune stone or stat shard icon.
type RuneNodeRef struct {
	ID          int    `json:"id"`
	NameZh      string `json:"name_zh"`
	IconURL     string `json:"icon_url"`
	Description string `json:"description,omitempty"`
}

// RunePageOption captures primary tree, secondary tree, shards, and performance stats.
type RunePageOption struct {
	PrimaryStyle     RuneNodeRef   `json:"primary_style"`
	PrimaryRunes     []RuneNodeRef `json:"primary_runes"`
	SecondaryStyle   RuneNodeRef   `json:"secondary_style"`
	SecondaryRunes   []RuneNodeRef `json:"secondary_runes"`
	StatShards       []RuneNodeRef `json:"stat_shards"`
	Play             int           `json:"play"`
	Win              int           `json:"win"`
	WinRate          float64       `json:"win_rate"`
	PickRate         float64       `json:"pick_rate"`
}

// SkillBuildOption encodes ability priority (e.g., Q>W>E) and Lv1..15 sequence.
type SkillBuildOption struct {
	PriorityText string   `json:"priority_text"`
	MasteryOrder []string `json:"mastery_order"`
	Order        []string `json:"order"`
	Play         int      `json:"play"`
	Win          int      `json:"win"`
	WinRate      float64  `json:"win_rate"`
	PickRate     float64  `json:"pick_rate"`
}

// MatchupEntry describes head-to-head champion matchup performance.
type MatchupEntry struct {
	OpponentID      int     `json:"opponent_id"`
	OpponentKey     string  `json:"opponent_key"`
	OpponentNameZh  string  `json:"opponent_name_zh"`
	OpponentIconURL string  `json:"opponent_icon_url"`
	Play            int     `json:"play"`
	Win             int     `json:"win"`
	WinRate         float64 `json:"win_rate"`         // Selected hero's win rate vs opponent (%)
	OpponentWinRate float64 `json:"opponent_win_rate"`
	Delta           float64 `json:"delta"` // WinRate - 50.0
}

// SynergyEntry describes ally champion pairing performance.
type SynergyEntry struct {
	AllyID       int     `json:"ally_id"`
	AllyKey      string  `json:"ally_key"`
	AllyNameZh   string  `json:"ally_name_zh"`
	AllyIconURL  string  `json:"ally_icon_url"`
	Position     string  `json:"position"`
	PositionZh   string  `json:"position_zh"`
	Play         int     `json:"play"`
	Win          int     `json:"win"`
	WinRate      float64 `json:"win_rate"`
	TierLabel    string  `json:"tier_label,omitempty"`
}

// TrendPoint holds patch-over-patch champion trajectory metrics.
type TrendPoint struct {
	Version  string  `json:"version"`
	WinRate  float64 `json:"win_rate"`
	PickRate float64 `json:"pick_rate"`
	BanRate  float64 `json:"ban_rate"`
	Rank     int     `json:"rank"`
}

// GameLengthPoint records win rate bucket by match duration (minutes).
type GameLengthPoint struct {
	BucketLabel string  `json:"bucket_label"` // 0-25分, 25-30分...
	MinuteMark  int     `json:"minute_mark"`
	WinRate     float64 `json:"win_rate"`
	AverageRate float64 `json:"average_rate"`
	Rank        int     `json:"rank"`
}

// RegionCompareEntry compares the champion's meta strength across global servers.
type RegionCompareEntry struct {
	Region     string  `json:"region"`
	RegionZh   string  `json:"region_zh"`
	Position   string  `json:"position"`
	TierLabel  string  `json:"tier_label"`
	Rank       int     `json:"rank"`
	WinRate    float64 `json:"win_rate"`
	PickRate   float64 `json:"pick_rate"`
	BanRate    float64 `json:"ban_rate"`
	KDA        float64 `json:"kda"`
	Play       int     `json:"play"`
}

// AugmentEntry describes ARAM Mayhem or Arena Hextech Augments.
type AugmentEntry struct {
	ID          int     `json:"id"`
	Name        string  `json:"name"`
	Description string  `json:"description"`
	Rarity      int     `json:"rarity,omitempty"`
	RarityLabel string  `json:"rarity_label"`
	IconURL     string  `json:"icon_url,omitempty"`
	Tier        int     `json:"tier,omitempty"`
	TierLabel   string  `json:"tier_label,omitempty"`
	WinRate     float64 `json:"win_rate"`
	PickRate    float64 `json:"pick_rate"`
	Play        int     `json:"play"`
	Performance float64 `json:"performance,omitempty"`
}

// MayhemAugmentChampionFit captures how well one champion performs with a Hextech Augment.
type MayhemAugmentChampionFit struct {
	ChampionID  int     `json:"champion_id"`
	Key         string  `json:"key"`
	NameZh      string  `json:"name_zh"`
	IconURL     string  `json:"icon_url"`
	Tier        int     `json:"tier"`
	TierLabel   string  `json:"tier_label"`
	Performance float64 `json:"performance"`
	PickRate    float64 `json:"pick_rate"`
	EstWinRate  float64 `json:"est_win_rate"`
}

// MayhemAugmentCatalogItem represents one Hextech Mayhem augment and its top/full hero matrix.
type MayhemAugmentCatalogItem struct {
	ID          int                        `json:"id"`
	Name        string                     `json:"name"`
	Key         string                     `json:"key,omitempty"`
	Description string                     `json:"description"`
	Rarity      int                        `json:"rarity"`
	RarityLabel string                     `json:"rarity_label"`
	IconURL     string                     `json:"icon_url"`
	Tier        int                        `json:"tier"`
	TierLabel   string                     `json:"tier_label"`
	Performance float64                    `json:"performance"`
	PickRate    float64                    `json:"pick_rate"`
	EstWinRate  float64                    `json:"est_win_rate"`
	IsNew       bool                       `json:"is_new,omitempty"`
	Champions   []MayhemAugmentChampionFit `json:"champions"`
}

// MayhemAugmentCatalogResponse is returned by GET /api/v1/meta/augments.
type MayhemAugmentCatalogResponse struct {
	Patch      string                     `json:"patch"`
	UpdatedAt  string                     `json:"updated_at"`
	DataSource string                     `json:"data_source"`
	Total      int                        `json:"total"`
	Items      []MayhemAugmentCatalogItem `json:"items"`
}

// ProAccountPreset represents a curated or resolved esports pro player soloqueue Riot ID.
type ProAccountPreset struct {
	Player     string `json:"player"`
	Team       string `json:"team"`
	Role       string `json:"role"`
	Region     string `json:"region"`
	RegionZh   string `json:"region_zh"`
	RiotID     string `json:"riot_id"`
	Label      string `json:"label"`
	IsVerified bool   `json:"is_verified"`
}

// ProAccountsResponse is returned by GET /api/v1/meta/pro-accounts.
type ProAccountsResponse struct {
	UpdatedAt string             `json:"updated_at"`
	Items     []ProAccountPreset `json:"items"`
}

// TFTItemRef describes one TFT core item, component, or emblem in zh_CN.
type TFTItemRef struct {
	ApiName     string   `json:"api_name"`
	Name        string   `json:"name"`
	Category    string   `json:"category,omitempty"`
	Description string   `json:"description,omitempty"`
	Composition []string `json:"composition,omitempty"`
	IconURL     string   `json:"icon_url"`
}

// TFTTraitRef describes an active trait badge in a TFT comp.
type TFTTraitRef struct {
	ApiName string `json:"api_name"`
	Name    string `json:"name"`
	Count   int    `json:"count"`
	Style   string `json:"style,omitempty"`
	IconURL string `json:"icon_url"`
}

// TFTDeckUnit captures one unit placed on the 4x7 hex board with its star tier and BIS items.
type TFTDeckUnit struct {
	ApiName  string       `json:"api_name"`
	Name     string       `json:"name"`
	Cost     int          `json:"cost"`
	Tier     int          `json:"tier"` // Star level (e.g. 2 or 3)
	X        int          `json:"x"`    // 1..7 column
	Y        int          `json:"y"`    // 1..4 row
	IsCore   bool         `json:"is_core"`
	Priority int          `json:"priority,omitempty"`
	IconURL  string       `json:"icon_url"`
	Items    []TFTItemRef `json:"items"`
}

// TFTDeckEntry represents one meta TFT composition with placement, win, top4 rates & hex board.
type TFTDeckEntry struct {
	ID           string        `json:"id"`
	Name         string        `json:"name"`
	Tier         string        `json:"tier"` // OP, S, A, B
	OpScore      float64       `json:"op_score"`
	Cost         int           `json:"cost"`
	TeamCode     string        `json:"team_code"`
	AvgPlace     float64       `json:"avg_place"`
	Top4Rate     float64       `json:"top4_rate"`
	WinRate      float64       `json:"win_rate"`
	PickRate     float64       `json:"pick_rate"`
	PlayCount    int           `json:"play_count"`
	Source       string        `json:"source"`
	Traits       []TFTTraitRef `json:"traits"`
	Units        []TFTDeckUnit `json:"units"`
}

// TFTChampionStat describes a TFT unit's cost, meta tier, placement, and BIS builds.
type TFTChampionStat struct {
	ApiName      string       `json:"api_name"`
	Name         string       `json:"name"`
	Cost         int          `json:"cost"`
	IconURL      string       `json:"icon_url"`
	Tier         string       `json:"tier"`
	AvgPlace     float64      `json:"avg_place"`
	Top4Rate     float64      `json:"top4_rate"`
	WinRate      float64      `json:"win_rate"`
	PlayCount    int          `json:"play_count"`
	BisItems     []TFTItemRef `json:"bis_items"`
}

// TFTAugmentEntry represents one TFT hextech/hero/trait augment.
type TFTAugmentEntry struct {
	ApiName     string `json:"api_name"`
	Name        string `json:"name"`
	Tier        string `json:"tier"`      // prismatic, gold, silver
	TierLabel   string `json:"tier_label"` // 棱彩, 黄金, 白银
	Description string `json:"description"`
	IconURL     string `json:"icon_url"`
}

// TFTBootstrapResponse is returned by GET /api/v1/meta/tft/bootstrap.
type TFTBootstrapResponse struct {
	Patch      string            `json:"patch"`
	SetNumber  int               `json:"set_number"`
	UpdatedAt  string            `json:"updated_at"`
	DataSource string            `json:"data_source"`
	Decks      []TFTDeckEntry    `json:"decks"`
	Champions  []TFTChampionStat `json:"champions"`
	Augments   []TFTAugmentEntry `json:"augments"`
	Items      []TFTItemRef      `json:"items"`
}

// SkinStatEntry reflects real-match popularity ranking of champion skins.
type SkinStatEntry struct {
	Rank     int    `json:"rank"`
	SkinID   int    `json:"skin_id"`
	SkinName string `json:"skin_name"`
}

// LeaderboardEntry represents a high-elo champion specialist (OTP) on a server.
type LeaderboardEntry struct {
	Rank        int     `json:"rank"`
	GameName    string  `json:"game_name"`
	TagLine     string  `json:"tag_line"`
	RiotID      string  `json:"riot_id"`
	Tier        string  `json:"tier"`
	Division    string  `json:"division"`
	LP          int     `json:"lp"`
	Play        int     `json:"play"`
	Win         int     `json:"win"`
	Lose        int     `json:"lose"`
	WinRate     float64 `json:"win_rate"`
	KDA         string  `json:"kda"`
	AvgDamage   int     `json:"avg_damage"`
	OpScore     float64 `json:"op_score"`
	IconURL     string  `json:"icon_url"`
	TierIconURL string  `json:"tier_icon_url,omitempty"`
}

// ChampionAnalyticsResponse returns complete champion encyclopedia + mode builds + trends + matchups.
type ChampionAnalyticsResponse struct {
	Encyclopedia       ChampionEncyclopedia `json:"encyclopedia"`
	Region             string               `json:"region"`
	RegionZh           string               `json:"region_zh"`
	Mode               string               `json:"mode"`
	ModeZh             string               `json:"mode_zh"`
	TierFilter         string               `json:"tier_filter"`
	TierZh             string               `json:"tier_zh"`
	Position           string               `json:"position"`
	PositionZh         string               `json:"position_zh"`
	Patch              string               `json:"patch"`
	TierLabel          string               `json:"tier_label"`
	Rank               int                  `json:"rank"`
	WinRate            float64              `json:"win_rate"`
	PickRate           float64              `json:"pick_rate"`
	BanRate            float64              `json:"ban_rate"`
	KDA                float64              `json:"kda"`
	Play               int                  `json:"play"`
	FirstPlaceRate     float64              `json:"first_place_rate,omitempty"`
	AvgPlace           float64              `json:"avg_place,omitempty"`
	Positions          []ChampionPositionMini `json:"positions"`
	StarterItems       []BuildOption        `json:"starter_items"`
	Boots              []BuildOption        `json:"boots"`
	CoreItems          []BuildOption        `json:"core_items"`
	LastItems          []EntityIconRef      `json:"last_items"`
	PrismItems         []BuildOption        `json:"prism_items,omitempty"`
	SummonerSpells     []BuildOption        `json:"summoner_spells"`
	Runes              []RunePageOption     `json:"runes"`
	Skills             []SkillBuildOption   `json:"skills"`
	CountersEasy       []MatchupEntry       `json:"counters_easy"`
	CountersHard       []MatchupEntry       `json:"counters_hard"`
	Synergies          []SynergyEntry       `json:"synergies"`
	Trends             []TrendPoint         `json:"trends"`
	GameLengths        []GameLengthPoint    `json:"game_lengths"`
	RegionComparisons  []RegionCompareEntry `json:"region_comparisons"`
	Augments           []AugmentEntry       `json:"augments,omitempty"`
	Skins              []SkinStatEntry      `json:"skins,omitempty"`
	Leaderboard        []LeaderboardEntry   `json:"leaderboard,omitempty"`
	UpdatedAt          string               `json:"updated_at"`
}

// BootstrapResponse provides full static catalog + default server/mode snapshots on startup preload.
type BootstrapResponse struct {
	Patch          string                 `json:"patch"`
	DataDragonVer  string                 `json:"ddragon_version"`
	UpdatedAt      string                 `json:"updated_at"`
	DataSource     string                 `json:"data_source"`
	Regions        []SelectOption         `json:"regions"`
	Modes          []SelectOption         `json:"modes"`
	Tiers          []SelectOption         `json:"tiers"`
	Positions      []SelectOption         `json:"positions"`
	Champions      []ChampionCatalogEntry `json:"champions"`
	DefaultTier    *TierListResponse      `json:"default_tier_list"`
	KoreaTier      *TierListResponse      `json:"korea_tier_list,omitempty"`
	AramTier       *TierListResponse      `json:"aram_tier_list,omitempty"`
	ArenaTier      *TierListResponse      `json:"arena_tier_list,omitempty"`
}

// SummonerRankEntry represents Solo/Duo or Flex queue rank card.
type SummonerRankEntry struct {
	QueueType   string  `json:"queue_type"`
	Tier        string  `json:"tier"`
	Division    string  `json:"division"`
	LP          int     `json:"lp"`
	Wins        int     `json:"wins"`
	Losses      int     `json:"losses"`
	WinRate     float64 `json:"win_rate"`
	TierIconURL string  `json:"tier_icon_url,omitempty"`
}

// SummonerChampionStat holds ranked mastery summary per champion.
type SummonerChampionStat struct {
	ChampionID   int     `json:"champion_id"`
	Key          string  `json:"key"`
	NameZh       string  `json:"name_zh"`
	IconURL      string  `json:"icon_url"`
	Play         int     `json:"play"`
	Win          int     `json:"win"`
	Lose         int     `json:"lose"`
	WinRate      float64 `json:"win_rate"`
	KDA          string  `json:"kda"`
	AvgDamage    int     `json:"avg_damage"`
	AvgOpScore   float64 `json:"avg_op_score"`
}

// SummonerMatchParticipant represents one player row inside a match.
type SummonerMatchParticipant struct {
	RiotID          string          `json:"riot_id"`
	TeamKey         string          `json:"team_key"`
	Position        string          `json:"position"`
	PositionZh      string          `json:"position_zh"`
	ChampionID      int             `json:"champion_id"`
	ChampionKey     string          `json:"champion_key"`
	ChampionNameZh  string          `json:"champion_name_zh"`
	ChampionIconURL string          `json:"champion_icon_url"`
	Level           int             `json:"level"`
	Kills           int             `json:"kills"`
	Deaths          int             `json:"deaths"`
	Assists         int             `json:"assists"`
	CS              int             `json:"cs"`
	Damage          int             `json:"damage"`
	Gold            int             `json:"gold"`
	DamageTaken     int             `json:"damage_taken,omitempty"`
	VisionScore     int             `json:"vision_score,omitempty"`
	KillParticipation float64       `json:"kill_participation,omitempty"`
	DamageShare     float64         `json:"damage_share,omitempty"`
	CsPerMin        float64         `json:"cs_per_min,omitempty"`
	DamagePerMin    int             `json:"dpm,omitempty"`
	GoldPerMin      int             `json:"gpm,omitempty"`
	MultiKillLabel  string          `json:"multi_kill_label,omitempty"`
	IsMvp           bool            `json:"is_mvp,omitempty"`
	IsSvp           bool            `json:"is_svp,omitempty"`
	OpScore         float64         `json:"op_score"`
	OpScoreRank     int             `json:"op_score_rank"`
	Result          string          `json:"result"`
	Items           []EntityIconRef `json:"items"`
	Spells          []EntityIconRef `json:"spells"`
	PrimaryRune     *RuneNodeRef    `json:"primary_rune,omitempty"`
}

// SummonerMatchEntry describes one recent match card.
type SummonerMatchEntry struct {
	GameID          string                     `json:"game_id"`
	CreatedAt       string                     `json:"created_at"`
	GameType        string                     `json:"game_type"`
	GameMap         string                     `json:"game_map"`
	DurationSec     int                        `json:"duration_sec"`
	AverageTier     string                     `json:"average_tier"`
	Result          string                     `json:"result"` // WIN | LOSE | REMAKE
	Focus           SummonerMatchParticipant   `json:"focus"`
	Participants    []SummonerMatchParticipant `json:"participants,omitempty"`
}

// SummonerProfileResponse is returned by GET /api/v1/meta/summoner.
type SummonerProfileResponse struct {
	RiotID          string                 `json:"riot_id"`
	GameName        string                 `json:"game_name"`
	TagLine         string                 `json:"tag_line"`
	Region          string                 `json:"region"`
	RegionZh        string                 `json:"region_zh"`
	Level           int                    `json:"level"`
	ProfileIconURL  string                 `json:"profile_icon_url"`
	ProNickname     string                 `json:"pro_nickname,omitempty"`
	ProTeam         string                 `json:"pro_team,omitempty"`
	EstimatedMmr    int                    `json:"estimated_mmr,omitempty"`
	MmrGrade        string                 `json:"mmr_grade,omitempty"`
	MmrTierHint     string                 `json:"mmr_tier_hint,omitempty"`
	AvgOpScore      float64                `json:"avg_op_score,omitempty"`
	RecentWinRate   float64                `json:"recent_win_rate,omitempty"`
	AvgKdaRatio     float64                `json:"avg_kda_ratio,omitempty"`
	AvgKdaLine      string                 `json:"avg_kda_line,omitempty"`
	AvgKp           float64                `json:"avg_kp,omitempty"`
	AvgDmgShare     float64                `json:"avg_dmg_share,omitempty"`
	AvgCsPerMin     float64                `json:"avg_cs_per_min,omitempty"`
	AvgDpm          int                    `json:"avg_dpm,omitempty"`
	AvgGpm          int                    `json:"avg_gpm,omitempty"`
	AvgVision       float64                `json:"avg_vision,omitempty"`
	MvpCount        int                    `json:"mvp_count,omitempty"`
	SvpCount        int                    `json:"svp_count,omitempty"`
	CurrentStreak   int                    `json:"current_streak,omitempty"`
	Ranks           []SummonerRankEntry    `json:"ranks"`
	TopChampions    []SummonerChampionStat `json:"top_champions"`
	RecentMatches   []SummonerMatchEntry   `json:"recent_matches"`
	UpdatedAt       string                 `json:"updated_at"`
}

// HandlerRegistrar exposes clean image proxy handler alongside JSON endpoints.
type ServiceHTTP interface {
	ServeImageProxy(w http.ResponseWriter, r *http.Request)
	StartSnapshotDaemon(ctx context.Context)
}
