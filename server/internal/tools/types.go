package tools

// ToolDescriptor describes one utility available inside the "工具" (Tools) module.
type ToolDescriptor struct {
	ID          string   `json:"id"`
	Name        string   `json:"name"`
	EnglishName string   `json:"englishName"`
	Subtitle    string   `json:"subtitle"`
	Description string   `json:"description"`
	Badge       string   `json:"badge"`
	IconKey     string   `json:"iconKey"`
	IconUrl     string   `json:"iconUrl"`
	DesktopOnly bool     `json:"desktopOnly"`
	Tags        []string `json:"tags"`
	SafeNotice  string   `json:"safeNotice,omitempty"`
}

// QuoteChampionItem provides champion options for quote filtering and admin editing.
type QuoteChampionItem struct {
	ChampionID    string `json:"championId"`
	Alias         string `json:"alias"`
	NameZh        string `json:"nameZh"`
	IconUrl       string `json:"iconUrl"`
	ChooseAudio   string `json:"chooseAudio"`
	BanAudio      string `json:"banAudio"`
}

// PetAnimationSpec labels one animation state available for a Khada tactician pet.
type PetAnimationSpec struct {
	Key       string `json:"key"`
	LabelZh   string `json:"labelZh"`
	MatchHint string `json:"matchHint"`
}

// PetDescriptor describes one desktop pet exported/cached from Khada (modelviewer.lol).
type PetDescriptor struct {
	ID          string             `json:"id"`
	PetID       string             `json:"petId"`
	Alias       string             `json:"alias"`
	NameZh      string             `json:"nameZh"`
	EnglishName string             `json:"englishName"`
	IconUrl     string             `json:"iconUrl"`
	ModelUrl    string             `json:"modelUrl"`
	Source      string             `json:"source"`
	Actions     []PetAnimationSpec `json:"actions"`
}

// ToolsListResponse is returned by GET /api/v1/tools/list.
type ToolsListResponse struct {
	Ok    bool             `json:"ok"`
	Tools []ToolDescriptor `json:"tools"`
}

// StemVariant points to an exact .ogg audio stem for a band + layer + act + phase + tier.
type StemVariant struct {
	Band        string  `json:"band"`
	Layer       string  `json:"layer"` // Top | Chord | Bottom | Melody | MonsterBand
	Act         string  `json:"act"`   // Act1 | Act2
	Phase       string  `json:"phase"` // Prep | Battle | Combat
	Tier        string  `json:"tier"`  // Bronze | Silver | Gold | Prismatic
	File        string  `json:"file"`
	AudioPath   string  `json:"audioPath"` // /api/v1/tools/mixer/stem?file=...
	Bpm         int     `json:"bpm"`
	LoopSeconds float64 `json:"loopSeconds"`
	LoopBars    int     `json:"loopBars"`
}

// MixerUnitTrack represents one trait-bound unit & instrument layer lane (e.g., 迦娜 · 旋律 Top · 国风).
type MixerUnitTrack struct {
	ID            string        `json:"id"`
	ChampionID    string        `json:"championId"`
	ChampionName  string        `json:"championName"`
	BandKey       string        `json:"bandKey"`
	TraitNameZh   string        `json:"traitNameZh"`
	TraitIconUrl  string        `json:"traitIconUrl"`
	ChampionIcon  string        `json:"championIcon"`
	LayerRole     string        `json:"layerRole"`     // Top | Chord | Bottom | Drums
	LayerLabelZh  string        `json:"layerLabelZh"`  // 旋律 Top / 和声 Chord / 低音 Bottom / 鼓点 Bottom
	InstrumentZh  string        `json:"instrumentZh"`  // 笛箫主奏 / 古筝泛音 / 琵琶低吟 / 大鼓律动
	DefaultTier   string        `json:"defaultTier"`   // 铜 | 银 | 金 | 彩
	AccentHex     string        `json:"accentHex"`     // Strict anti-slop palette (cyan/teal/coral/sky/platinum)
	DefaultActive bool          `json:"defaultActive"`
	PitchMode     string        `json:"pitchMode"` // pentatonic | percussion | bass
	Stems         []StemVariant `json:"stems"`
}

// MixerBandSummary groups selectable Set 19 traits & unit stems.
type MixerBandSummary struct {
	BandKey      string `json:"bandKey"`
	TraitNameZh  string `json:"traitNameZh"`
	TraitIconUrl string `json:"traitIconUrl"`
	GenreZh      string `json:"genreZh"`
	AccentHex    string `json:"accentHex"`
	TierSteps    string `json:"tierSteps"` // e.g., "3/5/7"
}

// MixerPreset defines a one-click Set 19 synergy preset lineup.
type MixerPreset struct {
	ID          string   `json:"id"`
	Name        string   `json:"name"`
	Subtitle    string   `json:"subtitle"`
	TrackIDs    []string `json:"trackIds"`
	Act         string   `json:"act"`
	Phase       string   `json:"phase"`
	Tier        string   `json:"tier"`
}

// MixerCatalogResponse is returned by GET /api/v1/tools/mixer/catalog.
type MixerCatalogResponse struct {
	Ok          bool               `json:"ok"`
	Season      string             `json:"season"`
	Title       string             `json:"title"`
	StemBaseUrl string             `json:"stemBaseUrl"`
	ActMeta     map[string]ActInfo `json:"actMeta"`
	Bands       []MixerBandSummary `json:"bands"`
	Tracks      []MixerUnitTrack   `json:"tracks"`
	Presets     []MixerPreset      `json:"presets"`
	TotalStems  int                `json:"totalStems"`
}

type ActInfo struct {
	Act         string  `json:"act"`
	LabelZh     string  `json:"labelZh"`
	Bpm         int     `json:"bpm"`
	Key         string  `json:"key"`
	LoopSeconds float64 `json:"loopSeconds"`
	LoopBars    int     `json:"loopBars"`
}

// ScoutingRulesResponse is returned by GET /api/v1/tools/scouting/rules.
type ScoutingRulesResponse struct {
	Ok          bool             `json:"ok"`
	FormulaName string           `json:"formulaName"`
	MaxScore    float64          `json:"maxScore"`
	SafetySpec  string           `json:"safetySpec"`
	Servers     []SgpServerRule  `json:"servers"`
	Weights     []EloWeightItem  `json:"weights"`
}

type SgpServerRule struct {
	ServerID  string `json:"serverId"`
	SubID     string `json:"subId"`
	NameZh    string `json:"nameZh"`
	Endpoint  string `json:"endpoint"`
	IsTencent bool   `json:"isTencent"`
}

type EloWeightItem struct {
	Key    string  `json:"key"`
	Label  string  `json:"label"`
	Weight float64 `json:"weight"`
}
