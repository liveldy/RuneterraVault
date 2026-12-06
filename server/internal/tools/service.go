package tools

import (
	"context"
	"encoding/json"
	"fmt"
	"io"
	"net/http"
	"net/url"
	"os"
	"path/filepath"
	"regexp"
	"sort"
	"strings"
	"sync"
	"time"
)

const (
	defaultStemCDNBase = "https://stems.tftmixer.download/set19/v1/"
	defaultDDragonVer  = "16.23.1"
)

var validStemFile = regexp.MustCompile(`^A_Music_ME_Set19_[A-Za-z0-9_]+\.ogg$`)

type Config struct {
	CacheDir    string
	StemBaseURL string
	DDragonVer  string
}

type Service struct {
	cfg        Config
	httpClient *http.Client

	mu               sync.RWMutex
	stemFilesSet     map[string]struct{}
	catalogCache     *MixerCatalogResponse
	catalogAt        time.Time
	quoteChampsCache []QuoteChampionItem
	quoteChampsAt    time.Time
}

type remoteIndexJSON struct {
	Files []string `json:"files"`
}

type remoteFactsJSON struct {
	Bpm   map[string]int `json:"bpm"`
	Key   map[string]string `json:"key"`
	Files map[string]struct {
		Bpm         int     `json:"bpm"`
		LoopBars    int     `json:"loopBars"`
		LoopSeconds float64 `json:"loopSeconds"`
	} `json:"files"`
}

func New(cfg Config) (*Service, error) {
	if strings.TrimSpace(cfg.StemBaseURL) == "" {
		cfg.StemBaseURL = defaultStemCDNBase
	}
	if !strings.HasSuffix(cfg.StemBaseURL, "/") {
		cfg.StemBaseURL += "/"
	}
	if strings.TrimSpace(cfg.DDragonVer) == "" {
		cfg.DDragonVer = defaultDDragonVer
	}
	if cfg.CacheDir != "" {
		for _, sub := range []string{"", "stems", "images", "meta", "quote_audio", "pets"} {
			if err := os.MkdirAll(filepath.Join(cfg.CacheDir, sub), 0o700); err != nil {
				return nil, fmt.Errorf("create tools cache dir: %w", err)
			}
		}
	}
	return &Service{
		cfg:          cfg,
		httpClient:   &http.Client{Timeout: 25 * time.Second},
		stemFilesSet: make(map[string]struct{}),
	}, nil
}

func (s *Service) ListTools() ToolsListResponse {
	return ToolsListResponse{
		Ok: true,
		Tools: []ToolDescriptor{
			{
				ID:          "s19-mixer",
				Name:        "棱彩音乐盛典调音器",
				EnglishName: "TFT Set 19 Prismatic Tour Mixer",
				Subtitle:    "云顶之弈 S19 多轨实时混音引擎",
				Description: "还原云顶之弈 S19「棱彩音乐盛典」动态分轨配乐机制：自由组合 24 羁绊与 79 音轨，实时混合并同步五声谱面。",
				Badge:       "S19 全量 24 羁绊",
				IconKey:     "tool_mixer",
				IconUrl:     "/tool-icons/tool_mixer.png",
				DesktopOnly: false,
				Tags:        []string{"S19 棱彩音乐盛典", "24 羁绊 678 分轨", "多轨实时混音"},
			},
			{
				ID:          "match-scout",
				Name:        "对局辅助工具",
				EnglishName: "Live Match Scout & ELO Advisor",
				Subtitle:    "官方 LCU + SGP + 2999 实时对局分析",
				Description: "基于官方只读客户端接口（LCU / SGP / Live Client Data 2999）实时分析双方 10 名召唤师战绩、出装、经济与动态胜率。",
				Badge:       "100% 合规只读",
				IconKey:     "tool_scout",
				IconUrl:     "/tool-icons/tool_scout.png",
				DesktopOnly: true,
				Tags:        []string{"LCU/SGP", "2999 实时胜率", "人机检测"},
			},
			{
				ID:          "quotes",
				Name:        "联盟语录集锦",
				EnglishName: "Runeterra Champion Voice Quotes",
				Subtitle:    "全英雄经典台词与官方语音朗读库",
				Description: "收录英雄联盟全英雄经典选人/禁用台词与官方语音播报，支持多维过滤与关键词检索，Holos 管理员可在线编辑并保存至云端。",
				Badge:       "Holos 协同编辑",
				IconKey:     "tool_quotes",
				IconUrl:     "/tool-icons/tool_quotes.png",
				DesktopOnly: false,
				Tags:        []string{"官方语音", "过滤搜索", "管理员云编辑"},
			},
			{
				ID:          "pet",
				Name:        "联盟桌宠",
				EnglishName: "Runeterra Desktop Companion",
				Subtitle:    "小小格温 & 小小阿狸 3D 透明桌宠",
				Description: "直接加载 Khada 完整骨骼、附属物与贴图的小小英雄 3D 模型，支持待机、跳舞、嘲讽、玩笑、施法等动作及桌面悬浮互动。",
				Badge:       "3D 骨骼悬浮",
				IconKey:     "tool_pet",
				IconUrl:     "/tool-icons/tool_pet.png",
				DesktopOnly: true,
				Tags:        []string{"小小格温", "小小阿狸", "多动作交互"},
			},
		},
	}
}

func (s *Service) GetScoutingRules() ScoutingRulesResponse {
	return ScoutingRulesResponse{
		Ok:          true,
		FormulaName: "LeagueAkari 17-Point Weighted Performance & Tier ELO Model",
		MaxScore:    17.0,
		SafetySpec:  "Read-Only Official LCU + SGP JWT + Local Port 2999 LiveClientData (Zero Memory Hooks / Zero Automation)",
		Servers: []SgpServerRule{
			{ServerID: "TENCENT_HN1", SubID: "HN1", NameZh: "艾欧尼亚", Endpoint: "https://hn1-k8s-sgp.lol.qq.com:21019", IsTencent: true},
			{ServerID: "TENCENT_HN10", SubID: "HN10", NameZh: "黑色玫瑰", Endpoint: "https://hn10-k8s-sgp.lol.qq.com:21019", IsTencent: true},
			{ServerID: "TENCENT_TJ100", SubID: "TJ100", NameZh: "联盟一区", Endpoint: "https://tj100-sgp.lol.qq.com:21019", IsTencent: true},
			{ServerID: "TENCENT_TJ101", SubID: "TJ101", NameZh: "联盟二区", Endpoint: "https://tj101-sgp.lol.qq.com:21019", IsTencent: true},
			{ServerID: "TENCENT_NJ100", SubID: "NJ100", NameZh: "联盟三区", Endpoint: "https://nj100-sgp.lol.qq.com:21019", IsTencent: true},
			{ServerID: "TENCENT_GZ100", SubID: "GZ100", NameZh: "联盟四区", Endpoint: "https://gz100-sgp.lol.qq.com:21019", IsTencent: true},
			{ServerID: "TENCENT_CQ100", SubID: "CQ100", NameZh: "联盟五区", Endpoint: "https://cq100-sgp.lol.qq.com:21019", IsTencent: true},
			{ServerID: "TENCENT_BGP2", SubID: "BGP2", NameZh: "峡谷之巅", Endpoint: "https://bgp2-k8s-sgp.lol.qq.com:21019", IsTencent: true},
			{ServerID: "KR", SubID: "KR", NameZh: "韩服 KR", Endpoint: "https://kr-red.lol.sgp.pvp.net", IsTencent: false},
			{ServerID: "TW2", SubID: "TW2", NameZh: "台服 TW2", Endpoint: "https://tw2-red.lol.sgp.pvp.net", IsTencent: false},
			{ServerID: "JP1", SubID: "JP1", NameZh: "日服 JP1", Endpoint: "https://jp1-red.lol.sgp.pvp.net", IsTencent: false},
		},
		Weights: []EloWeightItem{
			{Key: "damageShare", Label: "团队伤害占比", Weight: 3.0},
			{Key: "takenShare", Label: "团队承伤占比", Weight: 2.0},
			{Key: "healShare", Label: "团队治疗护盾", Weight: 2.0},
			{Key: "csPerMin", Label: "分均补刀", Weight: 2.0},
			{Key: "goldShare", Label: "团队经济占比", Weight: 2.0},
			{Key: "killParticipation", Label: "参团率 KP", Weight: 2.0},
			{Key: "visionPerMin", Label: "分均视野得分", Weight: 2.0},
			{Key: "kda", Label: "综合 KDA", Weight: 1.0},
			{Key: "winRate", Label: "胜率与胜败状态", Weight: 1.0},
		},
	}
}

func (s *Service) GetMixerCatalog(ctx context.Context) (MixerCatalogResponse, error) {
	s.mu.RLock()
	if s.catalogCache != nil && time.Since(s.catalogAt) < 12*time.Hour {
		cpy := *s.catalogCache
		s.mu.RUnlock()
		return cpy, nil
	}
	s.mu.RUnlock()

	files, facts := s.loadRemoteManifestOrFallback(ctx)

	s.mu.Lock()
	s.stemFilesSet = make(map[string]struct{}, len(files))
	for _, f := range files {
		s.stemFilesSet[f] = struct{}{}
	}
	cat := s.buildCatalog(files, facts)
	s.catalogCache = &cat
	s.catalogAt = time.Now()
	s.mu.Unlock()
	return cat, nil
}

func (s *Service) loadRemoteManifestOrFallback(ctx context.Context) ([]string, remoteFactsJSON) {
	var idx remoteIndexJSON
	var facts remoteFactsJSON

	if s.cfg.CacheDir != "" {
		if raw, err := os.ReadFile(filepath.Join(s.cfg.CacheDir, "meta", "index.json")); err == nil {
			_ = json.Unmarshal(raw, &idx)
		}
		if raw, err := os.ReadFile(filepath.Join(s.cfg.CacheDir, "meta", "facts.json")); err == nil {
			_ = json.Unmarshal(raw, &facts)
		}
	}

	if len(idx.Files) == 0 && !strings.Contains(s.cfg.StemBaseURL, "127.0.0.1") {
		if raw, err := s.fetchBytes(ctx, s.cfg.StemBaseURL+"index.json"); err == nil {
			if json.Unmarshal(raw, &idx) == nil && len(idx.Files) > 0 && s.cfg.CacheDir != "" {
				_ = os.WriteFile(filepath.Join(s.cfg.CacheDir, "meta", "index.json"), raw, 0o600)
			}
		}
	}
	if len(facts.Files) == 0 && !strings.Contains(s.cfg.StemBaseURL, "127.0.0.1") {
		if raw, err := s.fetchBytes(ctx, s.cfg.StemBaseURL+"facts.json"); err == nil {
			if json.Unmarshal(raw, &facts) == nil && len(facts.Files) > 0 && s.cfg.CacheDir != "" {
				_ = os.WriteFile(filepath.Join(s.cfg.CacheDir, "meta", "facts.json"), raw, 0o600)
			}
		}
	}

	if len(idx.Files) == 0 {
		idx.Files = defaultCuratedStemFiles()
	}
	if len(facts.Bpm) == 0 {
		facts.Bpm = map[string]int{"Act1": 94, "Act2": 124}
	}
	if len(facts.Key) == 0 {
		facts.Key = map[string]string{"Act1": "A minor", "Act2": "Bb minor"}
	}
	return idx.Files, facts
}

func (s *Service) fetchBytes(ctx context.Context, rawURL string) ([]byte, error) {
	req, err := http.NewRequestWithContext(ctx, http.MethodGet, rawURL, nil)
	if err != nil {
		return nil, err
	}
	req.Header.Set("User-Agent", "RuneterraVault/1.0")
	resp, err := s.httpClient.Do(req)
	if err != nil {
		return nil, err
	}
	defer resp.Body.Close()
	if resp.StatusCode != http.StatusOK {
		return nil, fmt.Errorf("http %d", resp.StatusCode)
	}
	return io.ReadAll(io.LimitReader(resp.Body, 24<<20))
}

func (s *Service) buildCatalog(files []string, facts remoteFactsJSON) MixerCatalogResponse {
	ddVer := s.cfg.DDragonVer
	champIcon := func(img string) string {
		u := fmt.Sprintf("https://ddragon.leagueoflegends.com/cdn/%s/img/tft-champion/%s", ddVer, img)
		return "/api/v1/tools/img?u=" + url.QueryEscape(u)
	}
	traitIcon := func(img string) string {
		u := fmt.Sprintf("https://ddragon.leagueoflegends.com/cdn/%s/img/tft-trait/%s", ddVer, img)
		return "/api/v1/tools/img?u=" + url.QueryEscape(u)
	}

	parsed := make([]parsedStem, 0, len(files))
	for _, f := range files {
		if !validStemFile.MatchString(f) {
			continue
		}
		parsed = append(parsed, parseStemFilename(f, facts))
	}

	collectStems := func(band, layer string) []StemVariant {
		bLower := strings.ToLower(band)
		lLower := strings.ToLower(layer)
		out := make([]StemVariant, 0, 12)
		seenFile := make(map[string]struct{}, 12)

		for _, st := range parsed {
			if st.bandLower != bLower || st.layerLower != lLower {
				continue
			}
			if _, dup := seenFile[st.file]; dup {
				continue
			}
			seenFile[st.file] = struct{}{}
			bpm := facts.Bpm[st.act]
			if bpm == 0 {
				if st.act == "Act2" {
					bpm = 124
				} else {
					bpm = 94
				}
			}
			tierVal := st.tier
			if tierVal == "" {
				tierVal = "Gold"
			}
			out = append(out, StemVariant{
				Band:        band,
				Layer:       layer,
				Act:         st.act,
				Phase:       st.phase,
				Tier:        tierVal,
				File:        st.file,
				AudioPath:   "/api/v1/tools/mixer/stem?file=" + url.QueryEscape(st.file),
				Bpm:         bpm,
				LoopSeconds: st.loopSeconds,
				LoopBars:    st.loopBars,
			})
		}

		// Sort deterministically: Act1->Act2, Battle->Prep, Bronze->Silver->Gold
		rankAct := func(a string) int {
			if a == "Act1" {
				return 0
			}
			return 1
		}
		rankPhase := func(p string) int {
			if p == "Battle" {
				return 0
			}
			return 1
		}
		rankTier := func(t string) int {
			switch t {
			case "Bronze":
				return 0
			case "Silver":
				return 1
			default:
				return 2
			}
		}
		sort.SliceStable(out, func(i, j int) bool {
			if ra, rb := rankAct(out[i].Act), rankAct(out[j].Act); ra != rb {
				return ra < rb
			}
			if pa, pb := rankPhase(out[i].Phase), rankPhase(out[j].Phase); pa != pb {
				return pa < pb
			}
			if ta, tb := rankTier(out[i].Tier), rankTier(out[j].Tier); ta != tb {
				return ta < tb
			}
			return out[i].File < out[j].File
		})
		return out
	}

	bands := []MixerBandSummary{
		{BandKey: "Guofeng", TraitNameZh: "国风", TraitIconUrl: traitIcon("DA_Heavenscale19.png"), GenreZh: "东方国乐 · 五声韵律", AccentHex: "#0AC8B9", TierSteps: "铜 / 银 / 金"},
		{BandKey: "KDA", TraitNameZh: "K/DA", TraitIconUrl: traitIcon("DA_KDA19.png"), GenreZh: "流行电音 · 女团主舞", AccentHex: "#F472B6", TierSteps: "3 / 5 / 7"},
		{BandKey: "Heartsteel", TraitNameZh: "心之钢", TraitIconUrl: traitIcon("DA_Heartsteel19.png"), GenreZh: "嘻哈流行 · 男团脉冲", AccentHex: "#38BDF8", TierSteps: "3 / 5 / 7"},
		{BandKey: "Pentakill", TraitNameZh: "五杀乐队", TraitIconUrl: traitIcon("DA_Pentakill19.png"), GenreZh: "重金属摇滚", AccentHex: "#E84057", TierSteps: "3 / 5 / 7"},
		{BandKey: "TrueDamage", TraitNameZh: "真实伤害", TraitIconUrl: traitIcon("DA_TrueDamage19.png"), GenreZh: "潮流说唱 · 街头节拍", AccentHex: "#2DD4BF", TierSteps: "2 / 4 / 6"},
		{BandKey: "IonicSpark", TraitNameZh: "离子火花", TraitIconUrl: traitIcon("DA_IonicSpark19.png"), GenreZh: "高燃流行舞台", AccentHex: "#38E2D4", TierSteps: "3 / 5 / 7 / 10"},
		{BandKey: "Classical", TraitNameZh: "古典乐", TraitIconUrl: traitIcon("DA_Virtuosos19.png"), GenreZh: "弦乐四重奏", AccentHex: "#CBD5E1", TierSteps: "2 / 4 / 6"},
		{BandKey: "Jazz", TraitNameZh: "爵士乐", TraitIconUrl: traitIcon("DA_Jazz19.png"), GenreZh: "铜管即兴 · 萨克斯风", AccentHex: "#34D399", TierSteps: "2 / 4"},
		{BandKey: "EDM", TraitNameZh: "电子舞曲", TraitIconUrl: traitIcon("DA_EDM19.png"), GenreZh: "脉冲合成器", AccentHex: "#06B6D4", TierSteps: "2 / 4 / 6"},
		{BandKey: "Hyperpop", TraitNameZh: "高能流行", TraitIconUrl: traitIcon("DA_GlitterBomb19.png"), GenreZh: "甜酷电波合成音", AccentHex: "#FB7185", TierSteps: "1 / 2"},
		{BandKey: "OceanSong", TraitNameZh: "海之歌", TraitIconUrl: traitIcon("DA_OceanSong19.png"), GenreZh: "海滨流行 · 专属热带器乐", AccentHex: "#2DD4BF", TierSteps: "3 / 5 / 7"},
		{BandKey: "Disco", TraitNameZh: "迪斯科", TraitIconUrl: traitIcon("DA_Nunu19_UniqueTrait.png"), GenreZh: "复古舞厅贝斯线", AccentHex: "#38BDF8", TierSteps: "1"},
		{BandKey: "8Bit", TraitNameZh: "8比特音乐", TraitIconUrl: traitIcon("DA_MissFortune19_UniqueTrait.png"), GenreZh: "街机芯片方波", AccentHex: "#10B981", TierSteps: "1"},
		{BandKey: "Goth", TraitNameZh: "哥特", TraitIconUrl: traitIcon("DA_Zeri19_UniqueTrait.png"), GenreZh: "暗夜电摇弦音", AccentHex: "#F43F5E", TierSteps: "1"},
		{BandKey: "RnB", TraitNameZh: "R&B", TraitIconUrl: traitIcon("DA_RnB19.png"), GenreZh: "都市灵韵律动", AccentHex: "#60A5FA", TierSteps: "2 / 4"},
		{BandKey: "Rock", TraitNameZh: "摇滚恶魔", TraitIconUrl: traitIcon("DA_DemonVision19.png"), GenreZh: "硬核摇滚音浪", AccentHex: "#FB7185", TierSteps: "2 / 4"},
		{BandKey: "Tango", TraitNameZh: "探戈", TraitIconUrl: traitIcon("DA_TwistedFate19_UniqueTrait.png"), GenreZh: "拉丁手风琴与弦舞", AccentHex: "#F43F5E", TierSteps: "1"},
		{BandKey: "Mariachi", TraitNameZh: "马里亚奇", TraitIconUrl: traitIcon("DA_Nidalee19_UniqueTrait.png"), GenreZh: "街头拉丁管弦", AccentHex: "#34D399", TierSteps: "1"},
		{BandKey: "Illbeats", TraitNameZh: "大触打击乐", TraitIconUrl: traitIcon("DA_Illbeats19.png"), GenreZh: "触手律动与滑音", AccentHex: "#22D3EE", TierSteps: "2 / 4"},
		{BandKey: "DJSona", TraitNameZh: "音乐总监", TraitIconUrl: traitIcon("DA_Sona19_UniqueTrait.png"), GenreZh: "娑娜全局多羁绊混响", AccentHex: "#0AC8B9", TierSteps: "7费独奏"},
		{BandKey: "Baron", TraitNameZh: "一只怪乐团", TraitIconUrl: traitIcon("DA_BaronNashor19_UniqueTrait.png"), GenreZh: "虚空低音怪兽合唱", AccentHex: "#FB7185", TierSteps: "7费独奏"},
		{BandKey: "Garen", TraitNameZh: "合成器浪潮", TraitIconUrl: traitIcon("DA_Garen19_UniqueTrait.png"), GenreZh: "复古 Synthwave 主奏", AccentHex: "#38BDF8", TierSteps: "独奏"},
		{BandKey: "Alistar", TraitNameZh: "乡村音乐", TraitIconUrl: traitIcon("DA_Alistar19_UniqueTrait.png"), GenreZh: "西部木吉他和弦", AccentHex: "#2DD4BF", TierSteps: "独奏"},
		{BandKey: "Emo", TraitNameZh: "EMO", TraitIconUrl: traitIcon("DA_Amumu19_UniqueTrait.png"), GenreZh: "情绪吉他旋律", AccentHex: "#94A3B8", TierSteps: "独奏"},
	}

	tracks := []MixerUnitTrack{
		// 1. 国风 Guofeng + Base 基础鼓组
		{ID: "gf-top", ChampionID: "DA_Janna19", ChampionName: "迦娜", BandKey: "Guofeng", TraitNameZh: "国风", TraitIconUrl: traitIcon("DA_Heavenscale19.png"), ChampionIcon: champIcon("DA_Janna19.png"), LayerRole: "Top", LayerLabelZh: "旋律 Top", InstrumentZh: "竹笛清韵主奏", DefaultTier: "铜", AccentHex: "#38BDF8", DefaultActive: true, PitchMode: "pentatonic", Stems: collectStems("Guofeng", "Top")},
		{ID: "gf-chord", ChampionID: "DA_Xayah19", ChampionName: "霞", BandKey: "Guofeng", TraitNameZh: "国风", TraitIconUrl: traitIcon("DA_Heavenscale19.png"), ChampionIcon: champIcon("DA_Xayah19.png"), LayerRole: "Chord", LayerLabelZh: "和声 Chord", InstrumentZh: "古筝流水织体", DefaultTier: "铜", AccentHex: "#2DD4BF", DefaultActive: true, PitchMode: "pentatonic", Stems: collectStems("Guofeng", "Chord")},
		{ID: "gf-bottom", ChampionID: "DA_LeeSin19", ChampionName: "李青", BandKey: "Guofeng", TraitNameZh: "国风", TraitIconUrl: traitIcon("DA_Heavenscale19.png"), ChampionIcon: champIcon("DA_LeeSin19.png"), LayerRole: "Bottom", LayerLabelZh: "低音 Bottom", InstrumentZh: "大阮 / 贝斯共鸣", DefaultTier: "铜", AccentHex: "#FB7185", DefaultActive: true, PitchMode: "bass", Stems: collectStems("Guofeng", "Bottom")},
		{ID: "gf-drums", ChampionID: "DA_Wukong19", ChampionName: "孙悟空", BandKey: "Guofeng", TraitNameZh: "国风", TraitIconUrl: traitIcon("DA_Heavenscale19.png"), ChampionIcon: champIcon("DA_Wukong19.png"), LayerRole: "Drums", LayerLabelZh: "鼓点 Bottom", InstrumentZh: "堂鼓 / 磐石脉冲", DefaultTier: "铜", AccentHex: "#E2E8F0", DefaultActive: true, PitchMode: "percussion", Stems: collectStems("Base", "Bottom")},
		{ID: "gf-base", ChampionID: "DA_Wukong19", ChampionName: "基础鼓组", BandKey: "Guofeng", TraitNameZh: "国风底座", TraitIconUrl: traitIcon("DA_Heavenscale19.png"), ChampionIcon: champIcon("DA_Wukong19.png"), LayerRole: "Drums", LayerLabelZh: "全域节奏 Base", InstrumentZh: "全场底鼓与军鼓节拍底座", DefaultTier: "铜", AccentHex: "#94A3B8", DefaultActive: false, PitchMode: "percussion", Stems: collectStems("Base", "Base")},

		// 2. K/DA
		{ID: "kda-top", ChampionID: "DA_19_Ahri", ChampionName: "阿狸", BandKey: "KDA", TraitNameZh: "K/DA", TraitIconUrl: traitIcon("DA_KDA19.png"), ChampionIcon: champIcon("DA_19_Ahri.png"), LayerRole: "Top", LayerLabelZh: "主唱 Top", InstrumentZh: "霓虹合成主音", DefaultTier: "金", AccentHex: "#F472B6", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("KDA", "Top")},
		{ID: "kda-chord", ChampionID: "DA_Kaisa19", ChampionName: "卡莎", BandKey: "KDA", TraitNameZh: "K/DA", TraitIconUrl: traitIcon("DA_KDA19.png"), ChampionIcon: champIcon("DA_Kaisa19.png"), LayerRole: "Chord", LayerLabelZh: "和声 Chord", InstrumentZh: "流行和弦铺底", DefaultTier: "银", AccentHex: "#2DD4BF", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("KDA", "Chord")},
		{ID: "kda-bottom", ChampionID: "DA_AkaliKDA19", ChampionName: "阿卡丽", BandKey: "KDA", TraitNameZh: "K/DA", TraitIconUrl: traitIcon("DA_KDA19.png"), ChampionIcon: champIcon("DA_AkaliKDA19.png"), LayerRole: "Bottom", LayerLabelZh: "鼓贝 Bottom", InstrumentZh: "808 底鼓律动", DefaultTier: "金", AccentHex: "#FB7185", DefaultActive: false, PitchMode: "percussion", Stems: collectStems("KDA", "Bottom")},

		// 3. 心之钢 Heartsteel
		{ID: "hs-top", ChampionID: "DA_Ezreal19", ChampionName: "伊泽瑞尔", BandKey: "Heartsteel", TraitNameZh: "心之钢", TraitIconUrl: traitIcon("DA_Heartsteel19.png"), ChampionIcon: champIcon("DA_Ezreal19.png"), LayerRole: "Top", LayerLabelZh: "旋律 Top", InstrumentZh: "流行说唱 Lead", DefaultTier: "金", AccentHex: "#38BDF8", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("Heartsteel", "Top")},
		{ID: "hs-chord", ChampionID: "DA_Sett19", ChampionName: "瑟提", BandKey: "Heartsteel", TraitNameZh: "心之钢", TraitIconUrl: traitIcon("DA_Heartsteel19.png"), ChampionIcon: champIcon("DA_Sett19.png"), LayerRole: "Chord", LayerLabelZh: "和声 Chord", InstrumentZh: "钢弦和声", DefaultTier: "银", AccentHex: "#22D3EE", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("Heartsteel", "Chord")},
		{ID: "hs-bottom", ChampionID: "DA_Kayn19", ChampionName: "凯隐", BandKey: "Heartsteel", TraitNameZh: "心之钢", TraitIconUrl: traitIcon("DA_Heartsteel19.png"), ChampionIcon: champIcon("DA_Kayn19.png"), LayerRole: "Bottom", LayerLabelZh: "重低音 Bottom", InstrumentZh: "次低音贝斯脉冲", DefaultTier: "金", AccentHex: "#E2E8F0", DefaultActive: false, PitchMode: "percussion", Stems: collectStems("Heartsteel", "Bottom")},

		// 4. 五杀乐队 Pentakill
		{ID: "pk-top", ChampionID: "DA_Karthus19", ChampionName: "卡尔萨斯", BandKey: "Pentakill", TraitNameZh: "五杀乐队", TraitIconUrl: traitIcon("DA_Pentakill19.png"), ChampionIcon: champIcon("DA_Karthus19.png"), LayerRole: "Top", LayerLabelZh: "主音吉他 Top", InstrumentZh: "失真电吉他啸叫", DefaultTier: "金", AccentHex: "#E84057", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("Pentakill", "Top")},
		{ID: "pk-chord", ChampionID: "DA_Viego19", ChampionName: "佛耶戈", BandKey: "Pentakill", TraitNameZh: "五杀乐队", TraitIconUrl: traitIcon("DA_Pentakill19.png"), ChampionIcon: champIcon("DA_Viego19.png"), LayerRole: "Chord", LayerLabelZh: "节奏吉他 Chord", InstrumentZh: "重金属强力和弦", DefaultTier: "银", AccentHex: "#FB7185", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("Pentakill", "Chord")},
		{ID: "pk-bottom", ChampionID: "DA_Mordekaiser19", ChampionName: "莫德凯撒", BandKey: "Pentakill", TraitNameZh: "五杀乐队", TraitIconUrl: traitIcon("DA_Pentakill19.png"), ChampionIcon: champIcon("DA_Mordekaiser19.png"), LayerRole: "Bottom", LayerLabelZh: "双踩底鼓 Bottom", InstrumentZh: "重型低频贝斯", DefaultTier: "金", AccentHex: "#E2E8F0", DefaultActive: false, PitchMode: "percussion", Stems: collectStems("Pentakill", "Bottom")},

		// 5. 真实伤害 TrueDamage
		{ID: "td-top", ChampionID: "DA_Ekko19", ChampionName: "艾克", BandKey: "TrueDamage", TraitNameZh: "真实伤害", TraitIconUrl: traitIcon("DA_TrueDamage19.png"), ChampionIcon: champIcon("DA_Ekko19.png"), LayerRole: "Top", LayerLabelZh: "电声主调 Top", InstrumentZh: "先锋合成韵律", DefaultTier: "金", AccentHex: "#2DD4BF", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("TrueDamage", "Top")},
		{ID: "td-chord", ChampionID: "DA_Senna19", ChampionName: "赛娜", BandKey: "TrueDamage", TraitNameZh: "真实伤害", TraitIconUrl: traitIcon("DA_TrueDamage19.png"), ChampionIcon: champIcon("DA_Senna19.png"), LayerRole: "Chord", LayerLabelZh: "嘻哈和弦 Chord", InstrumentZh: "街头爵士风电钢琴", DefaultTier: "银", AccentHex: "#38BDF8", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("TrueDamage", "Chord")},
		{ID: "td-bottom", ChampionID: "DA_Akali_TrueDamage19", ChampionName: "阿卡丽·真伤", BandKey: "TrueDamage", TraitNameZh: "真实伤害", TraitIconUrl: traitIcon("DA_TrueDamage19.png"), ChampionIcon: champIcon("DA_Akali_TrueDamage19.png"), LayerRole: "Bottom", LayerLabelZh: "说唱鼓组 Bottom", InstrumentZh: "黑胶切分 Trap 鼓组", DefaultTier: "金", AccentHex: "#FB7185", DefaultActive: false, PitchMode: "percussion", Stems: collectStems("TrueDamage", "Bottom")},

		// 6. 离子火花 IonicSpark
		{ID: "ionic-top", ChampionID: "DA_Jinx19", ChampionName: "金克丝", BandKey: "IonicSpark", TraitNameZh: "离子火花", TraitIconUrl: traitIcon("DA_IonicSpark19.png"), ChampionIcon: champIcon("DA_Jinx19.png"), LayerRole: "Top", LayerLabelZh: "主唱旋律 Top", InstrumentZh: "火花电吉他人声脉冲", DefaultTier: "金", AccentHex: "#38E2D4", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("IonicSpark", "Top")},
		{ID: "ionic-chord", ChampionID: "DA_Annie19", ChampionName: "安妮", BandKey: "IonicSpark", TraitNameZh: "离子火花", TraitIconUrl: traitIcon("DA_IonicSpark19.png"), ChampionIcon: champIcon("DA_Annie19.png"), LayerRole: "Chord", LayerLabelZh: "流行和弦 Chord", InstrumentZh: "闪耀和声合成器", DefaultTier: "银", AccentHex: "#22D3EE", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("IonicSpark", "Chord")},
		{ID: "ionic-bottom", ChampionID: "DA_Briar19", ChampionName: "贝蕾亚", BandKey: "IonicSpark", TraitNameZh: "离子火花", TraitIconUrl: traitIcon("DA_IonicSpark19.png"), ChampionIcon: champIcon("DA_Briar19.png"), LayerRole: "Bottom", LayerLabelZh: "冲击底鼓 Bottom", InstrumentZh: "脉冲低音与电鼓", DefaultTier: "金", AccentHex: "#F472B6", DefaultActive: false, PitchMode: "percussion", Stems: collectStems("IonicSpark", "Bottom")},

		// 7. 古典乐 Classical
		{ID: "cl-top", ChampionID: "DA_Jhin19", ChampionName: "烬", BandKey: "Classical", TraitNameZh: "古典乐", TraitIconUrl: traitIcon("DA_Virtuosos19.png"), ChampionIcon: champIcon("DA_Jhin19.png"), LayerRole: "Top", LayerLabelZh: "小提琴 Top", InstrumentZh: "首席独奏弦乐", DefaultTier: "金", AccentHex: "#CBD5E1", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("Classical", "Top")},
		{ID: "cl-chord", ChampionID: "DA_Gwen19", ChampionName: "格温", BandKey: "Classical", TraitNameZh: "古典乐", TraitIconUrl: traitIcon("DA_Virtuosos19.png"), ChampionIcon: champIcon("DA_Gwen19.png"), LayerRole: "Chord", LayerLabelZh: "大提琴 Chord", InstrumentZh: "赋格交响织体", DefaultTier: "银", AccentHex: "#2DD4BF", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("Classical", "Chord")},
		{ID: "cl-bottom", ChampionID: "DA_Thresh19", ChampionName: "锤石", BandKey: "Classical", TraitNameZh: "古典乐", TraitIconUrl: traitIcon("DA_Virtuosos19.png"), ChampionIcon: champIcon("DA_Thresh19.png"), LayerRole: "Bottom", LayerLabelZh: "低音提琴 Bottom", InstrumentZh: "低音大提琴定音鼓", DefaultTier: "金", AccentHex: "#94A3B8", DefaultActive: false, PitchMode: "bass", Stems: collectStems("Classical", "Bottom")},

		// 8. 爵士乐 Jazz
		{ID: "jz-top", ChampionID: "DA_Lucian19", ChampionName: "卢锡安", BandKey: "Jazz", TraitNameZh: "爵士乐", TraitIconUrl: traitIcon("DA_Jazz19.png"), ChampionIcon: champIcon("DA_Lucian19.png"), LayerRole: "Top", LayerLabelZh: "萨克斯 Top", InstrumentZh: "爵士铜管即兴", DefaultTier: "金", AccentHex: "#34D399", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("Jazz", "Top")},
		{ID: "jz-chord", ChampionID: "DA_Bard19", ChampionName: "巴德", BandKey: "Jazz", TraitNameZh: "爵士乐", TraitIconUrl: traitIcon("DA_Jazz19.png"), ChampionIcon: champIcon("DA_Bard19.png"), LayerRole: "Chord", LayerLabelZh: "七和弦 Chord", InstrumentZh: "爵士电钢和弦", DefaultTier: "银", AccentHex: "#2DD4BF", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("Jazz", "Chord")},
		{ID: "jz-bottom", ChampionID: "DA_Galio19", ChampionName: "加里奥", BandKey: "Jazz", TraitNameZh: "爵士乐", TraitIconUrl: traitIcon("DA_Jazz19.png"), ChampionIcon: champIcon("DA_Galio19.png"), LayerRole: "Bottom", LayerLabelZh: "摇摆贝斯 Bottom", InstrumentZh: "Walking Bass 与刷鼓", DefaultTier: "金", AccentHex: "#64748B", DefaultActive: false, PitchMode: "bass", Stems: collectStems("Jazz", "Bottom")},

		// 9. 电子舞曲 EDM
		{ID: "edm-top", ChampionID: "DA_Ziggs19", ChampionName: "吉格斯", BandKey: "EDM", TraitNameZh: "电子舞曲", TraitIconUrl: traitIcon("DA_EDM19.png"), ChampionIcon: champIcon("DA_Ziggs19.png"), LayerRole: "Top", LayerLabelZh: "电音主音 Top", InstrumentZh: "锯齿波合成主旋律", DefaultTier: "金", AccentHex: "#06B6D4", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("EDM", "Top")},
		{ID: "edm-chord", ChampionID: "DA_Jax19", ChampionName: "贾克斯", BandKey: "EDM", TraitNameZh: "电子舞曲", TraitIconUrl: traitIcon("DA_EDM19.png"), ChampionIcon: champIcon("DA_Jax19.png"), LayerRole: "Chord", LayerLabelZh: "脉冲和弦 Chord", InstrumentZh: "侧链琶音铺底", DefaultTier: "银", AccentHex: "#22D3EE", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("EDM", "Chord")},
		{ID: "edm-bottom", ChampionID: "DA_Lux19", ChampionName: "拉克丝", BandKey: "EDM", TraitNameZh: "电子舞曲", TraitIconUrl: traitIcon("DA_EDM19.png"), ChampionIcon: champIcon("DA_Lux19.png"), LayerRole: "Bottom", LayerLabelZh: "舞曲低频 Bottom", InstrumentZh: "四四拍 Drop 脉冲", DefaultTier: "金", AccentHex: "#38BDF8", DefaultActive: false, PitchMode: "percussion", Stems: collectStems("EDM", "Bottom")},

		// 10. 高能流行 Hyperpop
		{ID: "hp-top", ChampionID: "DA_Seraphine19_Indie", ChampionName: "萨勒芬妮", BandKey: "Hyperpop", TraitNameZh: "高能流行", TraitIconUrl: traitIcon("DA_GlitterBomb19.png"), ChampionIcon: champIcon("DA_Seraphine19_Indie.png"), LayerRole: "Top", LayerLabelZh: "高亮人声 Top", InstrumentZh: "高能流行主唱切片", DefaultTier: "金", AccentHex: "#FB7185", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("Hyperpop", "Top")},
		{ID: "hp-chord", ChampionID: "DA_Lulu19", ChampionName: "璐璐", BandKey: "Hyperpop", TraitNameZh: "高能流行", TraitIconUrl: traitIcon("DA_GlitterBomb19.png"), ChampionIcon: champIcon("DA_Lulu19.png"), LayerRole: "Chord", LayerLabelZh: "闪耀和弦 Chord", InstrumentZh: "甜酷电波音色", DefaultTier: "银", AccentHex: "#F472B6", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("Hyperpop", "Chord")},
		{ID: "hp-bottom", ChampionID: "DA_Kobuko19", ChampionName: "可酷伯", BandKey: "Hyperpop", TraitNameZh: "高能流行", TraitIconUrl: traitIcon("DA_GlitterBomb19.png"), ChampionIcon: champIcon("DA_Kobuko19.png"), LayerRole: "Bottom", LayerLabelZh: "电子碎拍 Bottom", InstrumentZh: "高能碎拍底鼓", DefaultTier: "金", AccentHex: "#38BDF8", DefaultActive: false, PitchMode: "percussion", Stems: collectStems("Hyperpop", "Bottom")},

		// 11. 海之歌 OceanSong (包含核心 3 轨 + 6 种可放置海岸乐器！)
		{ID: "os-top", ChampionID: "DA_Syndra19", ChampionName: "辛德拉", BandKey: "OceanSong", TraitNameZh: "海之歌", TraitIconUrl: traitIcon("DA_OceanSong19.png"), ChampionIcon: champIcon("DA_Syndra19.png"), LayerRole: "Top", LayerLabelZh: "海岸主音 Top", InstrumentZh: "热带合成主旋律", DefaultTier: "金", AccentHex: "#2DD4BF", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("OceanSong", "Top")},
		{ID: "os-chord", ChampionID: "DA_Zoe19", ChampionName: "佐伊", BandKey: "OceanSong", TraitNameZh: "海之歌", TraitIconUrl: traitIcon("DA_OceanSong19.png"), ChampionIcon: champIcon("DA_Zoe19.png"), LayerRole: "Chord", LayerLabelZh: "热带和声 Chord", InstrumentZh: "海风吉他铺底", DefaultTier: "银", AccentHex: "#38BDF8", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("OceanSong", "Chord")},
		{ID: "os-bottom", ChampionID: "DA_Graves19", ChampionName: "格雷福斯", BandKey: "OceanSong", TraitNameZh: "海之歌", TraitIconUrl: traitIcon("DA_OceanSong19.png"), ChampionIcon: champIcon("DA_Graves19.png"), LayerRole: "Bottom", LayerLabelZh: "海浪低音 Bottom", InstrumentZh: "沙滩鼓与雷鬼贝斯", DefaultTier: "金", AccentHex: "#0AC8B9", DefaultActive: false, PitchMode: "percussion", Stems: collectStems("OceanSong", "Bottom")},
		{ID: "os-ukelele", ChampionID: "DA_Zoe19", ChampionName: "尤克里里", BandKey: "OceanSong", TraitNameZh: "海之歌 · 乐器", TraitIconUrl: traitIcon("DA_OceanSong19.png"), ChampionIcon: champIcon("DA_Zoe19.png"), LayerRole: "Top", LayerLabelZh: "夏威夷拨弦 Ukelele", InstrumentZh: "尤克里里轻快和弦", DefaultTier: "金", AccentHex: "#38E2D4", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("OceanSong", "Ukelele")},
		{ID: "os-panflute", ChampionID: "DA_Taliyah19", ChampionName: "塔莉垭 · 排箫", BandKey: "OceanSong", TraitNameZh: "海之歌 · 乐器", TraitIconUrl: traitIcon("DA_OceanSong19.png"), ChampionIcon: champIcon("DA_Taliyah19.png"), LayerRole: "Top", LayerLabelZh: "热带排箫 Panflute", InstrumentZh: "海风排箫独奏", DefaultTier: "金", AccentHex: "#22D3EE", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("OceanSong", "Panflute")},
		{ID: "os-steeldrum", ChampionID: "DA_Taric19", ChampionName: "塔里克 · 钢鼓", BandKey: "OceanSong", TraitNameZh: "海之歌 · 乐器", TraitIconUrl: traitIcon("DA_OceanSong19.png"), ChampionIcon: champIcon("DA_Taric19.png"), LayerRole: "Chord", LayerLabelZh: "加勒比钢鼓 Steeldrum", InstrumentZh: "清脆钢鼓旋律", DefaultTier: "金", AccentHex: "#34D399", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("OceanSong", "Steeldrum")},
		{ID: "os-bongos", ChampionID: "DA_Ashe19", ChampionName: "艾希 · 邦戈鼓", BandKey: "OceanSong", TraitNameZh: "海之歌 · 打击", TraitIconUrl: traitIcon("DA_OceanSong19.png"), ChampionIcon: champIcon("DA_Ashe19.png"), LayerRole: "Drums", LayerLabelZh: "手拍邦戈鼓 Bongos", InstrumentZh: "热带邦戈手鼓切分", DefaultTier: "金", AccentHex: "#E2E8F0", DefaultActive: false, PitchMode: "percussion", Stems: collectStems("OceanSong", "Bongos")},
		{ID: "os-maracas", ChampionID: "DA_Renekton19", ChampionName: "雷克顿 · 沙锤", BandKey: "OceanSong", TraitNameZh: "海之歌 · 打击", TraitIconUrl: traitIcon("DA_OceanSong19.png"), ChampionIcon: champIcon("DA_Renekton19.png"), LayerRole: "Drums", LayerLabelZh: "沙滩沙锤 Maracas", InstrumentZh: "沙锤切分沙沙声", DefaultTier: "金", AccentHex: "#94A3B8", DefaultActive: false, PitchMode: "percussion", Stems: collectStems("OceanSong", "Maracas")},
		{ID: "os-rainstick", ChampionID: "DA_Zac19", ChampionName: "扎克 · 雨棍", BandKey: "OceanSong", TraitNameZh: "海之歌 · 打击", TraitIconUrl: traitIcon("DA_OceanSong19.png"), ChampionIcon: champIcon("DA_Zac19.png"), LayerRole: "Drums", LayerLabelZh: "海浪雨棍 Rainstick", InstrumentZh: "浪潮氛围沙响", DefaultTier: "金", AccentHex: "#CBD5E1", DefaultActive: false, PitchMode: "percussion", Stems: collectStems("OceanSong", "Rainstick")},

		// 12. 迪斯科 Disco
		{ID: "disco-top", ChampionID: "DA_Nunu19", ChampionName: "努努和威朗普", BandKey: "Disco", TraitNameZh: "迪斯科", TraitIconUrl: traitIcon("DA_Nunu19_UniqueTrait.png"), ChampionIcon: champIcon("DA_Nunu19.png"), LayerRole: "Top", LayerLabelZh: "灯球主音 Top", InstrumentZh: "复古铜管舞曲主调", DefaultTier: "金", AccentHex: "#38BDF8", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("Disco", "Top")},
		{ID: "disco-chord", ChampionID: "DA_Leona19", ChampionName: "蕾欧娜", BandKey: "Disco", TraitNameZh: "迪斯科", TraitIconUrl: traitIcon("DA_Nunu19_UniqueTrait.png"), ChampionIcon: champIcon("DA_Leona19.png"), LayerRole: "Chord", LayerLabelZh: "舞厅吉他 Chord", InstrumentZh: "放克清音电吉他", DefaultTier: "银", AccentHex: "#2DD4BF", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("Disco", "Chord")},
		{ID: "disco-bottom", ChampionID: "DA_Braum19", ChampionName: "布隆", BandKey: "Disco", TraitNameZh: "迪斯科", TraitIconUrl: traitIcon("DA_Nunu19_UniqueTrait.png"), ChampionIcon: champIcon("DA_Braum19.png"), LayerRole: "Bottom", LayerLabelZh: "放克贝斯 Bottom", InstrumentZh: "八度跳跃舞池贝斯", DefaultTier: "金", AccentHex: "#E2E8F0", DefaultActive: false, PitchMode: "bass", Stems: collectStems("Disco", "Bottom")},

		// 13. 8比特音乐 8Bit
		{ID: "8bit-top", ChampionID: "DA_MissFortune19", ChampionName: "厄运小姐", BandKey: "8Bit", TraitNameZh: "8比特音乐", TraitIconUrl: traitIcon("DA_MissFortune19_UniqueTrait.png"), ChampionIcon: champIcon("DA_MissFortune19.png"), LayerRole: "Top", LayerLabelZh: "芯片主调 Top", InstrumentZh: "8-Bit 方波像素主旋律", DefaultTier: "金", AccentHex: "#10B981", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("8Bit", "Top")},
		{ID: "8bit-chord", ChampionID: "DA_Tristana19", ChampionName: "崔丝塔娜", BandKey: "8Bit", TraitNameZh: "8比特音乐", TraitIconUrl: traitIcon("DA_MissFortune19_UniqueTrait.png"), ChampionIcon: champIcon("DA_Tristana19.png"), LayerRole: "Chord", LayerLabelZh: "芯片琶音 Chord", InstrumentZh: "街机高速分解和弦", DefaultTier: "银", AccentHex: "#34D399", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("8Bit", "Chord")},
		{ID: "8bit-bottom", ChampionID: "DA_MissFortune19", ChampionName: "像素低音", BandKey: "8Bit", TraitNameZh: "8比特音乐", TraitIconUrl: traitIcon("DA_MissFortune19_UniqueTrait.png"), ChampionIcon: champIcon("DA_MissFortune19.png"), LayerRole: "Bottom", LayerLabelZh: "三角波低音 Bottom", InstrumentZh: "红白机噪声鼓点", DefaultTier: "金", AccentHex: "#CBD5E1", DefaultActive: false, PitchMode: "percussion", Stems: collectStems("8Bit", "Bottom")},

		// 14. 哥特 Goth
		{ID: "goth-top", ChampionID: "DA_Zeri19", ChampionName: "泽丽", BandKey: "Goth", TraitNameZh: "哥特", TraitIconUrl: traitIcon("DA_Zeri19_UniqueTrait.png"), ChampionIcon: champIcon("DA_Zeri19.png"), LayerRole: "Top", LayerLabelZh: "哥特主音 Top", InstrumentZh: "暗影哨音与锐利主奏", DefaultTier: "金", AccentHex: "#F43F5E", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("Goth", "Top")},
		{ID: "goth-chord", ChampionID: "DA_Zeri19", ChampionName: "泽丽 · 弦音", BandKey: "Goth", TraitNameZh: "哥特", TraitIconUrl: traitIcon("DA_Zeri19_UniqueTrait.png"), ChampionIcon: champIcon("DA_Zeri19.png"), LayerRole: "Chord", LayerLabelZh: "哥特和声 Chord", InstrumentZh: "冷调钢琴与哥特弦乐", DefaultTier: "银", AccentHex: "#FB7185", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("Goth", "Chord")},
		{ID: "goth-bottom", ChampionID: "DA_Zeri19", ChampionName: "泽丽 · 低频", BandKey: "Goth", TraitNameZh: "哥特", TraitIconUrl: traitIcon("DA_Zeri19_UniqueTrait.png"), ChampionIcon: champIcon("DA_Zeri19.png"), LayerRole: "Bottom", LayerLabelZh: "暗夜底鼓 Bottom", InstrumentZh: "工业风低音脉冲", DefaultTier: "金", AccentHex: "#E2E8F0", DefaultActive: false, PitchMode: "percussion", Stems: collectStems("Goth", "Bottom")},

		// 15. R&B
		{ID: "rnb-top", ChampionID: "DA_Mel19", ChampionName: "梅尔", BandKey: "RnB", TraitNameZh: "R&B", TraitIconUrl: traitIcon("DA_RnB19.png"), ChampionIcon: champIcon("DA_Mel19.png"), LayerRole: "Top", LayerLabelZh: "灵韵声线 Top", InstrumentZh: "丝滑 R&B 旋律", DefaultTier: "金", AccentHex: "#60A5FA", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("RnB", "Top")},
		{ID: "rnb-chord", ChampionID: "DA_Swain19", ChampionName: "斯维因", BandKey: "RnB", TraitNameZh: "R&B", TraitIconUrl: traitIcon("DA_RnB19.png"), ChampionIcon: champIcon("DA_Swain19.png"), LayerRole: "Chord", LayerLabelZh: "九和弦 Chord", InstrumentZh: "温暖 Rhodes 电钢和声", DefaultTier: "银", AccentHex: "#38BDF8", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("RnB", "Chord")},
		{ID: "rnb-bottom", ChampionID: "DA_Camille19", ChampionName: "卡蜜尔", BandKey: "RnB", TraitNameZh: "R&B", TraitIconUrl: traitIcon("DA_RnB19.png"), ChampionIcon: champIcon("DA_Camille19.png"), LayerRole: "Bottom", LayerLabelZh: "律动贝斯 Bottom", InstrumentZh: "懒拍指响与圆润 Bass", DefaultTier: "金", AccentHex: "#94A3B8", DefaultActive: false, PitchMode: "bass", Stems: collectStems("RnB", "Bottom")},

		// 16. 摇滚恶魔 Rock
		{ID: "rock-top", ChampionID: "DA_Locke19", ChampionName: "洛克", BandKey: "Rock", TraitNameZh: "摇滚恶魔", TraitIconUrl: traitIcon("DA_DemonVision19.png"), ChampionIcon: champIcon("DA_Locke19.png"), LayerRole: "Top", LayerLabelZh: "主奏吉他 Top", InstrumentZh: "高增益狂飙 Solo", DefaultTier: "金", AccentHex: "#FB7185", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("Rock", "Top")},
		{ID: "rock-chord", ChampionID: "DA_Yasuo19", ChampionName: "亚索", BandKey: "Rock", TraitNameZh: "摇滚恶魔", TraitIconUrl: traitIcon("DA_DemonVision19.png"), ChampionIcon: champIcon("DA_Yasuo19.png"), LayerRole: "Chord", LayerLabelZh: "摇滚和弦 Chord", InstrumentZh: "过载强力扫弦", DefaultTier: "银", AccentHex: "#E84057", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("Rock", "Chord")},
		{ID: "rock-bottom", ChampionID: "DA_Yone19", ChampionName: "永恩", BandKey: "Rock", TraitNameZh: "摇滚恶魔", TraitIconUrl: traitIcon("DA_DemonVision19.png"), ChampionIcon: champIcon("DA_Yone19.png"), LayerRole: "Bottom", LayerLabelZh: "摇滚鼓组 Bottom", InstrumentZh: "暴风骤雨原声套鼓", DefaultTier: "金", AccentHex: "#CBD5E1", DefaultActive: false, PitchMode: "percussion", Stems: collectStems("Rock", "Bottom")},

		// 17. 探戈 Tango
		{ID: "tango-top", ChampionID: "DA_TwistedFate19", ChampionName: "崔斯特", BandKey: "Tango", TraitNameZh: "探戈", TraitIconUrl: traitIcon("DA_TwistedFate19_UniqueTrait.png"), ChampionIcon: champIcon("DA_TwistedFate19.png"), LayerRole: "Top", LayerLabelZh: "班多钮琴 Top", InstrumentZh: "魅影探戈手风琴主奏", DefaultTier: "金", AccentHex: "#F43F5E", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("Tango", "Top")},
		{ID: "tango-chord", ChampionID: "DA_Katarina19", ChampionName: "卡特琳娜", BandKey: "Tango", TraitNameZh: "探戈", TraitIconUrl: traitIcon("DA_TwistedFate19_UniqueTrait.png"), ChampionIcon: champIcon("DA_Katarina19.png"), LayerRole: "Chord", LayerLabelZh: "弦乐切分 Chord", InstrumentZh: "拉丁探戈顿音提琴", DefaultTier: "银", AccentHex: "#FB7185", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("Tango", "Chord")},
		{ID: "tango-bottom", ChampionID: "DA_Pyke19", ChampionName: "派克", BandKey: "Tango", TraitNameZh: "探戈", TraitIconUrl: traitIcon("DA_TwistedFate19_UniqueTrait.png"), ChampionIcon: champIcon("DA_Pyke19.png"), LayerRole: "Bottom", LayerLabelZh: "探戈低频 Bottom", InstrumentZh: "探戈重音与低音提琴", DefaultTier: "金", AccentHex: "#94A3B8", DefaultActive: false, PitchMode: "bass", Stems: collectStems("Tango", "Bottom")},

		// 18. 马里亚奇 Mariachi
		{ID: "mariachi-top", ChampionID: "DA_Nidalee19", ChampionName: "奈德丽", BandKey: "Mariachi", TraitNameZh: "马里亚奇", TraitIconUrl: traitIcon("DA_Nidalee19_UniqueTrait.png"), ChampionIcon: champIcon("DA_Nidalee19.png"), LayerRole: "Top", LayerLabelZh: "小号独奏 Top", InstrumentZh: "墨西哥街头双小号", DefaultTier: "金", AccentHex: "#34D399", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("Mariachi", "Top")},
		{ID: "mariachi-chord", ChampionID: "DA_Teemo19", ChampionName: "提莫", BandKey: "Mariachi", TraitNameZh: "马里亚奇", TraitIconUrl: traitIcon("DA_Nidalee19_UniqueTrait.png"), ChampionIcon: champIcon("DA_Teemo19.png"), LayerRole: "Chord", LayerLabelZh: "尼龙吉他 Chord", InstrumentZh: "维韦拉琴欢快扫弦", DefaultTier: "银", AccentHex: "#2DD4BF", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("Mariachi", "Chord")},
		{ID: "mariachi-bottom", ChampionID: "DA_DrMundo19", ChampionName: "蒙多医生", BandKey: "Mariachi", TraitNameZh: "马里亚奇", TraitIconUrl: traitIcon("DA_Nidalee19_UniqueTrait.png"), ChampionIcon: champIcon("DA_DrMundo19.png"), LayerRole: "Bottom", LayerLabelZh: "大型贝斯吉他", InstrumentZh: "Guitarrón 街头低音", DefaultTier: "金", AccentHex: "#CBD5E1", DefaultActive: false, PitchMode: "bass", Stems: collectStems("Mariachi", "Bottom")},

		// 19. 大触打击乐 Illbeats (全 4 层：Top / Chord / Bottom / Slider)
		{ID: "illbeats-top", ChampionID: "DA_Illaoi19", ChampionName: "俄洛伊 · 主音", BandKey: "Illbeats", TraitNameZh: "大触打击乐", TraitIconUrl: traitIcon("DA_Illbeats19.png"), ChampionIcon: champIcon("DA_Illaoi19.png"), LayerRole: "Top", LayerLabelZh: "打击旋律 Top", InstrumentZh: "金属电子马林巴主调", DefaultTier: "金", AccentHex: "#22D3EE", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("Illbeats", "Top")},
		{ID: "illbeats-chord", ChampionID: "DA_Illaoi19", ChampionName: "俄洛伊 · 和声", BandKey: "Illbeats", TraitNameZh: "大触打击乐", TraitIconUrl: traitIcon("DA_Illbeats19.png"), ChampionIcon: champIcon("DA_Illaoi19.png"), LayerRole: "Chord", LayerLabelZh: "触手和声 Chord", InstrumentZh: "深海共鸣音墙", DefaultTier: "银", AccentHex: "#38BDF8", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("Illbeats", "Chord")},
		{ID: "illbeats-bottom", ChampionID: "DA_Illaoi19", ChampionName: "俄洛伊 · 重鼓", BandKey: "Illbeats", TraitNameZh: "大触打击乐", TraitIconUrl: traitIcon("DA_Illbeats19.png"), ChampionIcon: champIcon("DA_Illaoi19.png"), LayerRole: "Bottom", LayerLabelZh: "重低音鼓 Bottom", InstrumentZh: "沉重海底脉冲鼓", DefaultTier: "金", AccentHex: "#E2E8F0", DefaultActive: false, PitchMode: "percussion", Stems: collectStems("Illbeats", "Bottom")},
		{ID: "illbeats-slider", ChampionID: "DA_Illaoi19", ChampionName: "俄洛伊 · 滑音", BandKey: "Illbeats", TraitNameZh: "大触打击乐", TraitIconUrl: traitIcon("DA_Illbeats19.png"), ChampionIcon: champIcon("DA_Illaoi19.png"), LayerRole: "Top", LayerLabelZh: "效果滑音 Slider", InstrumentZh: "触手搓盘滑音特效", DefaultTier: "银", AccentHex: "#2DD4BF", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("Illbeats", "Slider")},

		// 20-23. 独奏羁绊：乡村 / EMO / 合成器浪潮 / 一只怪乐团
		{ID: "alistar-chord", ChampionID: "DA_Alistar19", ChampionName: "阿利斯塔", BandKey: "Alistar", TraitNameZh: "乡村音乐", TraitIconUrl: traitIcon("DA_Alistar19_UniqueTrait.png"), ChampionIcon: champIcon("DA_Alistar19.png"), LayerRole: "Chord", LayerLabelZh: "乡村木琴 Chord", InstrumentZh: "乡村滑棒吉他与手鼓", DefaultTier: "金", AccentHex: "#2DD4BF", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("Alistar", "Chord")},
		{ID: "emo-chord", ChampionID: "DA_Amumu19", ChampionName: "阿木木", BandKey: "Emo", TraitNameZh: "EMO", TraitIconUrl: traitIcon("DA_Amumu19_UniqueTrait.png"), ChampionIcon: champIcon("DA_Amumu19.png"), LayerRole: "Chord", LayerLabelZh: "情绪弦线 Chord", InstrumentZh: "忧郁清音分解吉他", DefaultTier: "金", AccentHex: "#94A3B8", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("Emo", "Chord")},
		{ID: "garen-melody", ChampionID: "DA_Garen19", ChampionName: "盖伦", BandKey: "Garen", TraitNameZh: "合成器浪潮", TraitIconUrl: traitIcon("DA_Garen19_UniqueTrait.png"), ChampionIcon: champIcon("DA_Garen19.png"), LayerRole: "Top", LayerLabelZh: "合成主奏 Melody", InstrumentZh: "80 年代模拟合成器", DefaultTier: "金", AccentHex: "#38BDF8", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("Garen", "Melody")},
		{ID: "baron-bottom", ChampionID: "DA_BaronNashor19", ChampionName: "纳什男爵 · 低频", BandKey: "Baron", TraitNameZh: "一只怪乐团", TraitIconUrl: traitIcon("DA_BaronNashor19_UniqueTrait.png"), ChampionIcon: champIcon("DA_BaronNashor19.png"), LayerRole: "Bottom", LayerLabelZh: "虚空重贝斯 Bottom", InstrumentZh: "巨兽怒吼重低音", DefaultTier: "金", AccentHex: "#FB7185", DefaultActive: false, PitchMode: "bass", Stems: collectStems("Baron", "Bottom")},
		{ID: "baron-monster", ChampionID: "DA_BaronNashor19", ChampionName: "纳什男爵 · 乐团", BandKey: "Baron", TraitNameZh: "一只怪乐团", TraitIconUrl: traitIcon("DA_BaronNashor19_UniqueTrait.png"), ChampionIcon: champIcon("DA_BaronNashor19.png"), LayerRole: "Chord", LayerLabelZh: "怪兽合唱 MonsterBand", InstrumentZh: "全场交响怪兽音墙", DefaultTier: "金", AccentHex: "#E84057", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("Baron", "MonsterBand")},

		// 24. 音乐总监 DJ 娑娜 (全部 8 层音轨)
		{ID: "djsona-top", ChampionID: "DA_Sona19", ChampionName: "娑娜 · 主音", BandKey: "DJSona", TraitNameZh: "音乐总监", TraitIconUrl: traitIcon("DA_Sona19_UniqueTrait.png"), ChampionIcon: champIcon("DA_Sona19.png"), LayerRole: "Top", LayerLabelZh: "音墙主控 Top", InstrumentZh: "DJ 霓虹电声主奏", DefaultTier: "金", AccentHex: "#0AC8B9", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("DJSona", "Top")},
		{ID: "djsona-chord", ChampionID: "DA_Sona19", ChampionName: "娑娜 · 和声", BandKey: "DJSona", TraitNameZh: "音乐总监", TraitIconUrl: traitIcon("DA_Sona19_UniqueTrait.png"), ChampionIcon: champIcon("DA_Sona19.png"), LayerRole: "Chord", LayerLabelZh: "立体和声 Chord", InstrumentZh: "动感霓虹音墙铺底", DefaultTier: "金", AccentHex: "#38BDF8", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("DJSona", "Chord")},
		{ID: "djsona-bottom", ChampionID: "DA_Sona19", ChampionName: "娑娜 · 脉冲", BandKey: "DJSona", TraitNameZh: "音乐总监", TraitIconUrl: traitIcon("DA_Sona19_UniqueTrait.png"), ChampionIcon: champIcon("DA_Sona19.png"), LayerRole: "Bottom", LayerLabelZh: "能量重拍 Bottom", InstrumentZh: "电子重低音脉冲", DefaultTier: "金", AccentHex: "#2DD4BF", DefaultActive: false, PitchMode: "percussion", Stems: collectStems("DJSona", "Bottom")},
		{ID: "djsona-kda", ChampionID: "DA_Sona19", ChampionName: "娑娜 × K/DA", BandKey: "DJSona", TraitNameZh: "音乐总监 · 联动", TraitIconUrl: traitIcon("DA_Sona19_UniqueTrait.png"), ChampionIcon: champIcon("DA_Sona19.png"), LayerRole: "Bottom", LayerLabelZh: "联动 K/DA Bottom", InstrumentZh: "K/DA 专属女团共鸣低音", DefaultTier: "金", AccentHex: "#F472B6", DefaultActive: false, PitchMode: "bass", Stems: collectStems("DJSona", "KDA_Bottom")},
		{ID: "djsona-hs", ChampionID: "DA_Sona19", ChampionName: "娑娜 × 心之钢", BandKey: "DJSona", TraitNameZh: "音乐总监 · 联动", TraitIconUrl: traitIcon("DA_Sona19_UniqueTrait.png"), ChampionIcon: champIcon("DA_Sona19.png"), LayerRole: "Bottom", LayerLabelZh: "联动心之钢 Bottom", InstrumentZh: "心之钢男团共鸣节拍", DefaultTier: "金", AccentHex: "#38BDF8", DefaultActive: false, PitchMode: "bass", Stems: collectStems("DJSona", "Heartsteel_Bottom")},
		{ID: "djsona-pk", ChampionID: "DA_Sona19", ChampionName: "娑娜 × 五杀", BandKey: "DJSona", TraitNameZh: "音乐总监 · 联动", TraitIconUrl: traitIcon("DA_Sona19_UniqueTrait.png"), ChampionIcon: champIcon("DA_Sona19.png"), LayerRole: "Bottom", LayerLabelZh: "联动五杀 Bottom", InstrumentZh: "五杀摇滚重拍叠加", DefaultTier: "金", AccentHex: "#E84057", DefaultActive: false, PitchMode: "bass", Stems: collectStems("DJSona", "Pentakill_Bottom")},
		{ID: "djsona-td", ChampionID: "DA_Sona19", ChampionName: "娑娜 × 真伤", BandKey: "DJSona", TraitNameZh: "音乐总监 · 联动", TraitIconUrl: traitIcon("DA_Sona19_UniqueTrait.png"), ChampionIcon: champIcon("DA_Sona19.png"), LayerRole: "Bottom", LayerLabelZh: "联动真伤 Bottom", InstrumentZh: "真实伤害街头节拍叠加", DefaultTier: "金", AccentHex: "#2DD4BF", DefaultActive: false, PitchMode: "bass", Stems: collectStems("DJSona", "Truedamage_Bottom")},
		{ID: "djsona-ionic", ChampionID: "DA_Sona19", ChampionName: "娑娜 × 离子火花", BandKey: "DJSona", TraitNameZh: "音乐总监 · 联动", TraitIconUrl: traitIcon("DA_Sona19_UniqueTrait.png"), ChampionIcon: champIcon("DA_Sona19.png"), LayerRole: "Bottom", LayerLabelZh: "联动离子火花 Bottom", InstrumentZh: "离子火花流行电音叠加", DefaultTier: "金", AccentHex: "#38E2D4", DefaultActive: false, PitchMode: "bass", Stems: collectStems("DJSona", "IonicSpark_Bottom")},
	}

	presets := []MixerPreset{
		{ID: "guofeng-4", Name: "4 国风 · 迦娜/霞/李青/孙悟空", Subtitle: "还原官网效果图：竹笛 + 古筝 + 低音 + 堂鼓", TrackIDs: []string{"gf-top", "gf-chord", "gf-bottom", "gf-drums"}, Act: "Act1", Phase: "Battle", Tier: "Bronze"},
		{ID: "guofeng-jazz", Name: "国风 × 爵士跨界合奏", Subtitle: "东方五声笛筝交融萨克斯风即兴", TrackIDs: []string{"gf-top", "gf-chord", "gf-bottom", "jz-top"}, Act: "Act1", Phase: "Battle", Tier: "Gold"},
		{ID: "kda-heartsteel", Name: "K/DA × 心之钢偶像对撞", Subtitle: "男女团双合成主音与 808 节拍互飙", TrackIDs: []string{"kda-top", "kda-chord", "kda-bottom", "hs-top", "hs-chord", "hs-bottom"}, Act: "Act2", Phase: "Battle", Tier: "Gold"},
		{ID: "ionic-djsona", Name: "离子火花 × DJ 娑娜", Subtitle: "金克丝电音摇滚融合娑娜星域共振", TrackIDs: []string{"ionic-top", "ionic-chord", "ionic-bottom", "djsona-top", "djsona-ionic"}, Act: "Act2", Phase: "Battle", Tier: "Gold"},
		{ID: "oceansong-band", Name: "海之歌夏日全器乐合奏", Subtitle: "排箫 + 尤克里里 + 钢鼓 + 邦戈海岸律动", TrackIDs: []string{"os-top", "os-chord", "os-bottom", "os-ukelele", "os-panflute", "os-steeldrum", "os-bongos"}, Act: "Act1", Phase: "Battle", Tier: "Gold"},
		{ID: "classical-pentakill", Name: "古典弦乐 × 五杀摇滚", Subtitle: "小提琴协奏撞击双踩重金属浪潮", TrackIDs: []string{"cl-top", "cl-chord", "pk-top", "pk-chord", "pk-bottom"}, Act: "Act2", Phase: "Battle", Tier: "Gold"},
		{ID: "rock-goth-baron", Name: "摇滚哥特 × 纳什男爵", Subtitle: "电吉他暴风配合泽丽哥特与虚空低音", TrackIDs: []string{"rock-top", "rock-bottom", "goth-top", "goth-chord", "baron-bottom", "baron-monster"}, Act: "Act2", Phase: "Battle", Tier: "Gold"},
	}

	return MixerCatalogResponse{
		Ok:          true,
		Season:      "TFT Set 19 · 棱彩音乐盛典",
		Title:       "棱彩音乐盛典多轨实时调音器",
		StemBaseUrl: s.cfg.StemBaseURL,
		ActMeta: map[string]ActInfo{
			"Act1": {Act: "Act1", LabelZh: "第一乐章 (1-3 阶段 · 94 BPM)", Bpm: 94, Key: "A minor", LoopSeconds: 81.702, LoopBars: 32},
			"Act2": {Act: "Act2", LabelZh: "终局高潮 (4 阶段+ · 124 BPM)", Bpm: 124, Key: "Bb minor", LoopSeconds: 61.935, LoopBars: 32},
		},
		Bands:      bands,
		Tracks:     tracks,
		Presets:    presets,
		TotalStems: len(files),
	}
}

type parsedStem struct {
	file        string
	bandLower   string
	layerLower  string
	act         string
	phase       string
	tier        string
	loopSeconds float64
	loopBars    int
}

func parseStemFilename(file string, facts remoteFactsJSON) parsedStem {
	stemName := strings.TrimSuffix(file, ".ogg")
	rest := strings.TrimPrefix(stemName, "A_Music_ME_Set19_")
	parts := strings.Split(rest, "_")

	actIdx := -1
	act := "Act1"
	for i, p := range parts {
		if strings.EqualFold(p, "Act1") || strings.EqualFold(p, "Act2") {
			actIdx = i
			if strings.EqualFold(p, "Act2") {
				act = "Act2"
			}
			break
		}
	}

	bandLower := ""
	layerLower := ""
	phase := "Battle"
	tier := ""

	if actIdx >= 1 {
		bandLower = strings.ToLower(parts[0])
		if actIdx == 1 {
			// e.g. Base_Act1_Battle_A
			layerLower = bandLower
		} else {
			layerLower = strings.ToLower(strings.Join(parts[1:actIdx], "_"))
		}
		if actIdx+1 < len(parts) {
			ph := parts[actIdx+1]
			if strings.EqualFold(ph, "Prep") {
				phase = "Prep"
			} else {
				// Combat or Battle both map to Battle
				phase = "Battle"
			}
		}
		if actIdx+2 < len(parts) {
			t := parts[actIdx+2]
			if strings.EqualFold(t, "Bronze") {
				tier = "Bronze"
			} else if strings.EqualFold(t, "Silver") {
				tier = "Silver"
			} else if strings.EqualFold(t, "Gold") {
				tier = "Gold"
			}
		}
	}

	loopSec := 81.702
	if act == "Act2" {
		loopSec = 61.935
	}
	loopBars := 32
	if fMeta, ok := facts.Files[stemName]; ok {
		if fMeta.LoopSeconds > 1 {
			loopSec = fMeta.LoopSeconds
		}
		if fMeta.LoopBars > 0 {
			loopBars = fMeta.LoopBars
		}
	}

	return parsedStem{
		file:        file,
		bandLower:   bandLower,
		layerLower:  layerLower,
		act:         act,
		phase:       phase,
		tier:        tier,
		loopSeconds: loopSec,
		loopBars:    loopBars,
	}
}

// serveCachedRemoteWithFallback checks a local atomic disk cache, fetches from candidate URLs on miss, and serves with headers.
func (s *Service) serveCachedRemoteWithFallback(w http.ResponseWriter, r *http.Request, urls []string, subDir, cacheFile, contentType string, minBytes int) {
	localPath := ""
	if s.cfg.CacheDir != "" && cacheFile != "" {
		localPath = filepath.Join(s.cfg.CacheDir, subDir, cacheFile)
		if info, err := os.Stat(localPath); err == nil && info.Size() >= int64(minBytes) {
			w.Header().Set("Content-Type", contentType)
			w.Header().Set("Cache-Control", "public, max-age=604800")
			http.ServeFile(w, r, localPath)
			return
		}
	}

	var data []byte
	for _, u := range urls {
		if strings.TrimSpace(u) == "" {
			continue
		}
		if fetched, err := s.fetchBytes(r.Context(), u); err == nil && len(fetched) >= minBytes {
			data = fetched
			break
		}
	}
	if len(data) < minBytes {
		http.Error(w, "remote asset unavailable", http.StatusBadGateway)
		return
	}
	if localPath != "" {
		tmp := localPath + ".tmp"
		if os.WriteFile(tmp, data, 0o600) == nil {
			_ = os.Rename(tmp, localPath)
		}
	}
	w.Header().Set("Content-Type", contentType)
	w.Header().Set("Cache-Control", "public, max-age=604800")
	w.WriteHeader(http.StatusOK)
	_, _ = w.Write(data)
}

// ServeStemAudio caches and streams a validated Set 19 .ogg stem cleanly.
func (s *Service) ServeStemAudio(w http.ResponseWriter, r *http.Request) {
	file := strings.TrimSpace(r.URL.Query().Get("file"))
	if !validStemFile.MatchString(file) {
		http.Error(w, "invalid stem file", http.StatusBadRequest)
		return
	}
	remoteURL := s.cfg.StemBaseURL + "low/" + file
	s.serveCachedRemoteWithFallback(w, r, []string{remoteURL}, "stems", file, "audio/ogg", 256)
}

// ServeImageProxy proxies & caches DDragon / CDragon / Khada portraits cleanly.
func (s *Service) ServeImageProxy(w http.ResponseWriter, r *http.Request) {
	rawURL := strings.TrimSpace(r.URL.Query().Get("u"))
	parsed, err := url.Parse(rawURL)
	if err != nil || parsed.Scheme != "https" ||
		(!strings.EqualFold(parsed.Host, "ddragon.leagueoflegends.com") &&
			!strings.EqualFold(parsed.Host, "raw.communitydragon.org") &&
			!strings.EqualFold(parsed.Host, "cdn.modelviewer.lol")) {
		http.Error(w, "forbidden image host", http.StatusBadRequest)
		return
	}
	safeName := regexp.MustCompile(`[^a-zA-Z0-9._-]`).ReplaceAllString(parsed.Path, "_")
	ct := "image/png"
	if strings.HasSuffix(strings.ToLower(parsed.Path), ".webp") {
		ct = "image/webp"
	} else if strings.HasSuffix(strings.ToLower(parsed.Path), ".jpg") || strings.HasSuffix(strings.ToLower(parsed.Path), ".jpeg") {
		ct = "image/jpeg"
	}
	s.serveCachedRemoteWithFallback(w, r, []string{rawURL}, "images", safeName, ct, 65)
}

func defaultCuratedStemFiles() []string {
	return []string{
		"A_Music_ME_Set19_Base_Act1_Battle_A.ogg",
		"A_Music_ME_Set19_Base_Act1_Prep_A.ogg",
		"A_Music_ME_Set19_Base_Act2_Battle_A.ogg",
		"A_Music_ME_Set19_Base_Act2_Prep_A.ogg",
		"A_Music_ME_Set19_Base_Bottom_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Guofeng_Top_Act1_Battle_Bronze_A.ogg",
		"A_Music_ME_Set19_Guofeng_Top_Act1_Battle_Silver_A.ogg",
		"A_Music_ME_Set19_Guofeng_Top_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Guofeng_Top_Act1_Prep_Bronze_A.ogg",
		"A_Music_ME_Set19_Guofeng_Top_Act2_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Guofeng_Chord_Act1_Battle_Bronze_A.ogg",
		"A_Music_ME_Set19_Guofeng_Chord_Act1_Battle_Silver_A.ogg",
		"A_Music_ME_Set19_Guofeng_Chord_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Guofeng_Chord_Act1_Prep_Bronze_A.ogg",
		"A_Music_ME_Set19_Guofeng_Chord_Act2_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Guofeng_Bottom_Act1_Battle_Bronze_A.ogg",
		"A_Music_ME_Set19_Guofeng_Bottom_Act1_Battle_Silver_A.ogg",
		"A_Music_ME_Set19_Guofeng_Bottom_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Guofeng_Bottom_Act1_Prep_Bronze_A.ogg",
		"A_Music_ME_Set19_Guofeng_Bottom_Act2_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_KDA_Top_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_KDA_Top_Act2_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_KDA_Chord_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_KDA_Bottom_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_KDA_Bottom_Act2_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Heartsteel_Top_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Heartsteel_Chord_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Heartsteel_Bottom_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_IonicSpark_Top_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_IonicSpark_Chord_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_IonicSpark_Bottom_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Classical_Top_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Classical_Chord_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Classical_Bottom_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Jazz_Top_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Jazz_Chord_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Jazz_Bottom_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Pentakill_Top_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Pentakill_Chord_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Pentakill_Bottom_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_TrueDamage_Top_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_TrueDamage_Chord_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_TrueDamage_Bottom_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_EDM_Top_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_EDM_Chord_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_EDM_Bottom_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Hyperpop_Top_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Hyperpop_Chord_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Hyperpop_Bottom_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_OceanSong_Top_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_OceanSong_Chord_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_OceanSong_Bottom_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Oceansong_Top_Act2_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Disco_Top_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Disco_Chord_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Disco_Bottom_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_8Bit_Top_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_8Bit_Chord_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_8Bit_Bottom_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Goth_Top_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Goth_Chord_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Goth_Bottom_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_RnB_Top_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_RnB_Chord_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_RnB_Bottom_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Rock_Top_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Rock_Chord_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Rock_Bottom_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Tango_Top_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Tango_Chord_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Tango_Bottom_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Mariachi_Top_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Mariachi_Chord_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Mariachi_Bottom_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Illbeats_Top_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Illbeats_Chord_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Illbeats_Bottom_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Illbeats_Slider_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Alistar_Chord_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Emo_Chord_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Garen_Melody_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Baron_Bottom_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Baron_MonsterBand_Act1_Combat_Gold_A.ogg",
		"A_Music_ME_Set19_DJSona_Top_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_DJSona_Chord_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_DJSona_Bottom_Act1_Battle_Gold_A.ogg",
	}
}
