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

	mu           sync.RWMutex
	stemFilesSet map[string]struct{}
	catalogCache *MixerCatalogResponse
	catalogAt    time.Time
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
		for _, sub := range []string{"", "stems", "images", "meta"} {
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
				Description: "还原云顶之弈 S19「棱彩音乐盛典」动态分轨配乐机制：自由组合国风、K/DA、心之钢、五杀乐队、真实伤害、爵士、古典等羁绊与上场弈子，实时混合旋律/和声/低音/鼓点音轨，并在五声调式卷帘谱面同步呈现",
				Badge:       "S19 真实分轨",
				Tags:        []string{"S19 棱彩音乐盛典", "国风 / K/DA / 心之钢", "多轨实时混音", "五声谱面可视化"},
				SafeNotice:  "云端缓存全套 S19 真实分轨，支持铜 / 银 / 金与战斗 / 备战实时无损混合与点击定位。",
			},
			{
				ID:          "match-scout",
				Name:        "对局辅助工具",
				EnglishName: "Live Match Scout & ELO Advisor",
				Subtitle:    "官方 LCU + SGP 只读战绩分析",
				Description: "基于官方只读客户端接口（LCU / SGP / Live Client Data）在匹配或选人阶段自动拉取双方召唤师历史战绩与段位，按 Akari 17 维评分与 ELO 模型评估综合实力，精准预警高分大腿、连胜车队与连败状态波动",
				Badge:       "100% 合规只读",
				Tags:        []string{"无内存注入", "无自动脚本", "Akari ELO 指数", "国服/全区战绩雷达"},
				SafeNotice:  "仅使用 Riot / 腾讯官方只读本地接口（LCU + SGP + 2999 实时端口），严禁封包篡改、内存读取或自动接单/BP宏操作，零封号风险。",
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

	fileExists := make(map[string]struct{}, len(files))
	for _, f := range files {
		fileExists[f] = struct{}{}
	}
	collectStems := func(band, layer string) []StemVariant {
		out := make([]StemVariant, 0, 12)
		acts := []string{"Act1", "Act2"}
		phases := []string{"Battle", "Prep"}
		tiers := []string{"Bronze", "Silver", "Gold"}
		variants := []string{"A", "B", "C", "D"}
		for _, act := range acts {
			bpm := facts.Bpm[act]
			if bpm == 0 {
				if act == "Act1" {
					bpm = 94
				} else {
					bpm = 124
				}
			}
			for _, phase := range phases {
				for _, tier := range tiers {
					var matched string
					for _, suf := range variants {
						cand := fmt.Sprintf("A_Music_ME_Set19_%s_%s_%s_%s_%s_%s.ogg", band, layer, act, phase, tier, suf)
						if _, ok := fileExists[cand]; ok {
							matched = cand
							break
						}
					}
					if matched == "" && band == "Base" {
						cand := fmt.Sprintf("A_Music_ME_Set19_Base_%s_%s_A.ogg", act, phase)
						if _, ok := fileExists[cand]; ok {
							matched = cand
						}
					}
					if matched == "" {
						continue
					}
					loopSec := 81.702
					loopBars := 32
					if fMeta, ok := facts.Files[strings.TrimSuffix(matched, ".ogg")]; ok {
						if fMeta.LoopSeconds > 1 {
							loopSec = fMeta.LoopSeconds
						}
						if fMeta.LoopBars > 0 {
							loopBars = fMeta.LoopBars
						}
					} else if act == "Act2" {
						loopSec = 61.935
					}
					out = append(out, StemVariant{
						Band:        band,
						Layer:       layer,
						Act:         act,
						Phase:       phase,
						Tier:        tier,
						File:        matched,
						AudioPath:   "/api/v1/tools/mixer/stem?file=" + url.QueryEscape(matched),
						Bpm:         bpm,
						LoopSeconds: loopSec,
						LoopBars:    loopBars,
					})
				}
			}
		}
		return out
	}

	bands := []MixerBandSummary{
		{BandKey: "Guofeng", TraitNameZh: "国风", TraitIconUrl: traitIcon("DA_Heavenscale19.png"), GenreZh: "东方国乐 · 五声韵律", AccentHex: "#22D3EE", TierSteps: "铜 / 银 / 金"},
		{BandKey: "KDA", TraitNameZh: "K/DA", TraitIconUrl: traitIcon("DA_KDA19.png"), GenreZh: "流行电音 · 女团主舞", AccentHex: "#F472B6", TierSteps: "3 / 5 / 7"},
		{BandKey: "Heartsteel", TraitNameZh: "心之钢", TraitIconUrl: traitIcon("DA_Heartsteel19.png"), GenreZh: "嘻哈流行 · 男团脉冲", AccentHex: "#38BDF8", TierSteps: "3 / 5 / 7"},
		{BandKey: "Pentakill", TraitNameZh: "五杀乐队", TraitIconUrl: traitIcon("DA_Pentakill19.png"), GenreZh: "重金属摇滚", AccentHex: "#FB7185", TierSteps: "3 / 5 / 7"},
		{BandKey: "TrueDamage", TraitNameZh: "真实伤害", TraitIconUrl: traitIcon("DA_TrueDamage19.png"), GenreZh: "潮流说唱 · 街头节拍", AccentHex: "#2DD4BF", TierSteps: "2 / 4 / 6"},
		{BandKey: "Classical", TraitNameZh: "古典乐", TraitIconUrl: traitIcon("DA_Virtuosos19.png"), GenreZh: "弦乐四重奏", AccentHex: "#CBD5E1", TierSteps: "2 / 4 / 6"},
		{BandKey: "Jazz", TraitNameZh: "爵士乐", TraitIconUrl: traitIcon("DA_Jazz19.png"), GenreZh: "铜管即兴 · 萨克斯风", AccentHex: "#34D399", TierSteps: "2 / 4"},
		{BandKey: "EDM", TraitNameZh: "电子舞曲", TraitIconUrl: traitIcon("DA_EDM19.png"), GenreZh: "脉冲合成器", AccentHex: "#06B6D4", TierSteps: "2 / 4 / 6"},
		{BandKey: "Hyperpop", TraitNameZh: "高能流行", TraitIconUrl: traitIcon("DA_GlitterBomb19.png"), GenreZh: "未来甜酷合成音", AccentHex: "#FB7185", TierSteps: "1 / 2"},
		{BandKey: "OceanSong", TraitNameZh: "海之歌", TraitIconUrl: traitIcon("DA_OceanSong19.png"), GenreZh: "热带海洋打击组", AccentHex: "#2DD4BF", TierSteps: "3 / 5"},
		{BandKey: "Disco", TraitNameZh: "迪斯科", TraitIconUrl: traitIcon("DA_Nunu19_UniqueTrait.png"), GenreZh: "复古舞厅贝斯线", AccentHex: "#38BDF8", TierSteps: "1 / 2"},
		{BandKey: "8Bit", TraitNameZh: "8比特音乐", TraitIconUrl: traitIcon("DA_MissFortune19_UniqueTrait.png"), GenreZh: "街机芯片方波", AccentHex: "#10B981", TierSteps: "1 / 2"},
	}

	tracks := []MixerUnitTrack{
		// 默认首发核心 Preset 4 轨：完全对应截图中的「国风」四杰！
		{ID: "gf-top", ChampionID: "DA_Janna19", ChampionName: "迦娜", BandKey: "Guofeng", TraitNameZh: "国风", TraitIconUrl: traitIcon("DA_Heavenscale19.png"), ChampionIcon: champIcon("DA_Janna19.png"), LayerRole: "Top", LayerLabelZh: "旋律 Top", InstrumentZh: "竹笛清韵主奏", DefaultTier: "铜", AccentHex: "#38BDF8", DefaultActive: true, PitchMode: "pentatonic", Stems: collectStems("Guofeng", "Top")},
		{ID: "gf-chord", ChampionID: "DA_Xayah19", ChampionName: "霞", BandKey: "Guofeng", TraitNameZh: "国风", TraitIconUrl: traitIcon("DA_Heavenscale19.png"), ChampionIcon: champIcon("DA_Xayah19.png"), LayerRole: "Chord", LayerLabelZh: "和声 Chord", InstrumentZh: "古筝流水织体", DefaultTier: "铜", AccentHex: "#2DD4BF", DefaultActive: true, PitchMode: "pentatonic", Stems: collectStems("Guofeng", "Chord")},
		{ID: "gf-bottom", ChampionID: "DA_LeeSin19", ChampionName: "李青", BandKey: "Guofeng", TraitNameZh: "国风", TraitIconUrl: traitIcon("DA_Heavenscale19.png"), ChampionIcon: champIcon("DA_LeeSin19.png"), LayerRole: "Bottom", LayerLabelZh: "低音 Bottom", InstrumentZh: "大阮 / 贝斯共鸣", DefaultTier: "铜", AccentHex: "#FB7185", DefaultActive: true, PitchMode: "bass", Stems: collectStems("Guofeng", "Bottom")},
		{ID: "gf-drums", ChampionID: "DA_Wukong19", ChampionName: "孙悟空", BandKey: "Guofeng", TraitNameZh: "国风", TraitIconUrl: traitIcon("DA_Heavenscale19.png"), ChampionIcon: champIcon("DA_Wukong19.png"), LayerRole: "Drums", LayerLabelZh: "鼓点 Bottom", InstrumentZh: "堂鼓 / 磐石脉冲", DefaultTier: "铜", AccentHex: "#E2E8F0", DefaultActive: true, PitchMode: "percussion", Stems: collectStems("Base", "Bottom")},

		// K/DA
		{ID: "kda-top", ChampionID: "DA_19_Ahri", ChampionName: "阿狸", BandKey: "KDA", TraitNameZh: "K/DA", TraitIconUrl: traitIcon("DA_KDA19.png"), ChampionIcon: champIcon("DA_19_Ahri.png"), LayerRole: "Top", LayerLabelZh: "主唱 Top", InstrumentZh: "霓虹合成主音", DefaultTier: "金", AccentHex: "#F472B6", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("KDA", "Top")},
		{ID: "kda-chord", ChampionID: "DA_Kaisa19", ChampionName: "卡莎", BandKey: "KDA", TraitNameZh: "K/DA", TraitIconUrl: traitIcon("DA_KDA19.png"), ChampionIcon: champIcon("DA_Kaisa19.png"), LayerRole: "Chord", LayerLabelZh: "和声 Chord", InstrumentZh: "流行和弦铺底", DefaultTier: "银", AccentHex: "#2DD4BF", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("KDA", "Chord")},
		{ID: "kda-bottom", ChampionID: "DA_AkaliKDA19", ChampionName: "阿卡丽", BandKey: "KDA", TraitNameZh: "K/DA", TraitIconUrl: traitIcon("DA_KDA19.png"), ChampionIcon: champIcon("DA_AkaliKDA19.png"), LayerRole: "Bottom", LayerLabelZh: "鼓贝 Bottom", InstrumentZh: "808 底鼓律动", DefaultTier: "金", AccentHex: "#FB7185", DefaultActive: false, PitchMode: "percussion", Stems: collectStems("KDA", "Bottom")},

		// 心之钢 Heartsteel
		{ID: "hs-top", ChampionID: "DA_Ezreal19", ChampionName: "伊泽瑞尔", BandKey: "Heartsteel", TraitNameZh: "心之钢", TraitIconUrl: traitIcon("DA_Heartsteel19.png"), ChampionIcon: champIcon("DA_Ezreal19.png"), LayerRole: "Top", LayerLabelZh: "旋律 Top", InstrumentZh: "流行说唱 Lead", DefaultTier: "金", AccentHex: "#38BDF8", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("Heartsteel", "Top")},
		{ID: "hs-chord", ChampionID: "DA_Sett19", ChampionName: "瑟提", BandKey: "Heartsteel", TraitNameZh: "心之钢", TraitIconUrl: traitIcon("DA_Heartsteel19.png"), ChampionIcon: champIcon("DA_Sett19.png"), LayerRole: "Chord", LayerLabelZh: "和声 Chord", InstrumentZh: "钢弦和声", DefaultTier: "银", AccentHex: "#22D3EE", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("Heartsteel", "Chord")},
		{ID: "hs-bottom", ChampionID: "DA_Kayn19", ChampionName: "凯隐", BandKey: "Heartsteel", TraitNameZh: "心之钢", TraitIconUrl: traitIcon("DA_Heartsteel19.png"), ChampionIcon: champIcon("DA_Kayn19.png"), LayerRole: "Bottom", LayerLabelZh: "重低音 Bottom", InstrumentZh: "次低音贝斯脉冲", DefaultTier: "金", AccentHex: "#E2E8F0", DefaultActive: false, PitchMode: "percussion", Stems: collectStems("Heartsteel", "Bottom")},

		// 古典乐 Classical & 爵士乐 Jazz
		{ID: "cl-top", ChampionID: "DA_Bard19", ChampionName: "巴德", BandKey: "Classical", TraitNameZh: "古典乐", TraitIconUrl: traitIcon("DA_Virtuosos19.png"), ChampionIcon: champIcon("DA_Bard19.png"), LayerRole: "Top", LayerLabelZh: "小提琴 Top", InstrumentZh: "首席独奏弦乐", DefaultTier: "银", AccentHex: "#CBD5E1", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("Classical", "Top")},
		{ID: "cl-chord", ChampionID: "DA_Gwen19", ChampionName: "格温", BandKey: "Classical", TraitNameZh: "灵罗吉他", TraitIconUrl: traitIcon("DA_Gwen19_UniqueTrait.png"), ChampionIcon: champIcon("DA_Gwen19.png"), LayerRole: "Chord", LayerLabelZh: "大提琴 Chord", InstrumentZh: "赋格交响织体", DefaultTier: "银", AccentHex: "#2DD4BF", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("Classical", "Chord")},
		{ID: "jz-top", ChampionID: "DA_Lucian19", ChampionName: "卢锡安", BandKey: "Jazz", TraitNameZh: "爵士乐", TraitIconUrl: traitIcon("DA_Jazz19.png"), ChampionIcon: champIcon("DA_Lucian19.png"), LayerRole: "Top", LayerLabelZh: "萨克斯 Top", InstrumentZh: "爵士铜管即兴", DefaultTier: "金", AccentHex: "#34D399", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("Jazz", "Top")},

		// 五杀 & 真实伤害 & 音乐总监 & EDM
		{ID: "pk-top", ChampionID: "DA_Karthus19", ChampionName: "卡尔萨斯", BandKey: "Pentakill", TraitNameZh: "五杀乐队", TraitIconUrl: traitIcon("DA_Pentakill19.png"), ChampionIcon: champIcon("DA_Karthus19.png"), LayerRole: "Top", LayerLabelZh: "金属声腔 Top", InstrumentZh: "失真电吉他啸叫", DefaultTier: "金", AccentHex: "#FB7185", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("Pentakill", "Top")},
		{ID: "pk-bottom", ChampionID: "DA_Mordekaiser19", ChampionName: "莫德凯撒", BandKey: "Pentakill", TraitNameZh: "五杀乐队", TraitIconUrl: traitIcon("DA_Pentakill19.png"), ChampionIcon: champIcon("DA_Mordekaiser19.png"), LayerRole: "Bottom", LayerLabelZh: "双踩底鼓", InstrumentZh: "重型低频贝斯", DefaultTier: "金", AccentHex: "#E2E8F0", DefaultActive: false, PitchMode: "percussion", Stems: collectStems("Pentakill", "Bottom")},
		{ID: "td-top", ChampionID: "DA_Ekko19", ChampionName: "艾克", BandKey: "TrueDamage", TraitNameZh: "真实伤害", TraitIconUrl: traitIcon("DA_TrueDamage19.png"), ChampionIcon: champIcon("DA_Ekko19.png"), LayerRole: "Top", LayerLabelZh: "电声流 Top", InstrumentZh: "先锋合成韵律", DefaultTier: "银", AccentHex: "#2DD4BF", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("TrueDamage", "Top")},
		{ID: "sona-top", ChampionID: "DA_Sona19", ChampionName: "娑娜", BandKey: "DJSona", TraitNameZh: "音乐总监", TraitIconUrl: traitIcon("DA_Sona19_UniqueTrait.png"), ChampionIcon: champIcon("DA_Sona19.png"), LayerRole: "Top", LayerLabelZh: "音墙主控 Top", InstrumentZh: "DJ 霓虹电声", DefaultTier: "金", AccentHex: "#22D3EE", DefaultActive: false, PitchMode: "pentatonic", Stems: collectStems("DJSona", "Top")},
		{ID: "edm-bottom", ChampionID: "DA_Lux19", ChampionName: "拉克丝", BandKey: "EDM", TraitNameZh: "电子舞曲", TraitIconUrl: traitIcon("DA_EDM19.png"), ChampionIcon: champIcon("DA_Lux19.png"), LayerRole: "Bottom", LayerLabelZh: "舞曲低频 Bottom", InstrumentZh: "四四拍 Drop 脉冲", DefaultTier: "金", AccentHex: "#06B6D4", DefaultActive: false, PitchMode: "percussion", Stems: collectStems("EDM", "Bottom")},
	}

	presets := []MixerPreset{
		{ID: "guofeng-4", Name: "4 国风 · 迦娜/霞/李青/孙悟空", Subtitle: "还原官网效果图：竹笛 + 古筝 + 低音 + 堂鼓", TrackIDs: []string{"gf-top", "gf-chord", "gf-bottom", "gf-drums"}, Act: "Act1", Phase: "Battle", Tier: "Bronze"},
		{ID: "guofeng-jazz", Name: "国风 × 爵士跨界合奏", Subtitle: "东方五声笛筝交融萨克斯风即兴", TrackIDs: []string{"gf-top", "gf-chord", "gf-bottom", "jz-top"}, Act: "Act1", Phase: "Battle", Tier: "Gold"},
		{ID: "kda-heartsteel", Name: "K/DA × 心之钢偶像对撞", Subtitle: "男女团双合成主音与 808 节拍互飙", TrackIDs: []string{"kda-top", "kda-bottom", "hs-top", "hs-chord"}, Act: "Act2", Phase: "Battle", Tier: "Gold"},
		{ID: "classical-pentakill", Name: "古典弦乐 × 五杀摇滚", Subtitle: "小提琴协奏撞击双踩重金属浪潮", TrackIDs: []string{"cl-top", "cl-chord", "pk-top", "pk-bottom"}, Act: "Act2", Phase: "Battle", Tier: "Gold"},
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

// ServeStemAudio caches and streams a validated Set 19 .ogg stem cleanly.
func (s *Service) ServeStemAudio(w http.ResponseWriter, r *http.Request) {
	file := strings.TrimSpace(r.URL.Query().Get("file"))
	if !validStemFile.MatchString(file) {
		http.Error(w, "invalid stem file", http.StatusBadRequest)
		return
	}

	localPath := ""
	if s.cfg.CacheDir != "" {
		localPath = filepath.Join(s.cfg.CacheDir, "stems", file)
	}
	if localPath != "" {
		if info, err := os.Stat(localPath); err == nil && info.Size() > 1024 {
			w.Header().Set("Content-Type", "audio/ogg")
			w.Header().Set("Cache-Control", "public, max-age=604800")
			http.ServeFile(w, r, localPath)
			return
		}
	}

	remoteURL := s.cfg.StemBaseURL + "low/" + file
	data, err := s.fetchBytes(r.Context(), remoteURL)
	if err != nil || len(data) < 256 {
		http.Error(w, "stem unavailable", http.StatusBadGateway)
		return
	}
	if localPath != "" {
		tmp := localPath + ".tmp"
		if os.WriteFile(tmp, data, 0o600) == nil {
			_ = os.Rename(tmp, localPath)
		}
	}

	w.Header().Set("Content-Type", "audio/ogg")
	w.Header().Set("Cache-Control", "public, max-age=604800")
	w.WriteHeader(http.StatusOK)
	_, _ = w.Write(data)
}

// ServeImageProxy proxies & caches DDragon Set 19 portraits cleanly inside China.
func (s *Service) ServeImageProxy(w http.ResponseWriter, r *http.Request) {
	rawURL := strings.TrimSpace(r.URL.Query().Get("u"))
	parsed, err := url.Parse(rawURL)
	if err != nil || parsed.Scheme != "https" ||
		(!strings.EqualFold(parsed.Host, "ddragon.leagueoflegends.com") &&
			!strings.EqualFold(parsed.Host, "raw.communitydragon.org")) {
		http.Error(w, "forbidden image host", http.StatusBadRequest)
		return
	}

	safeName := regexp.MustCompile(`[^a-zA-Z0-9._-]`).ReplaceAllString(parsed.Path, "_")
	localPath := ""
	if s.cfg.CacheDir != "" {
		localPath = filepath.Join(s.cfg.CacheDir, "images", safeName)
		if info, err := os.Stat(localPath); err == nil && info.Size() > 64 {
			w.Header().Set("Cache-Control", "public, max-age=604800")
			http.ServeFile(w, r, localPath)
			return
		}
	}

	data, err := s.fetchBytes(r.Context(), rawURL)
	if err != nil || len(data) == 0 {
		http.Error(w, "image fetch failed", http.StatusBadGateway)
		return
	}
	if localPath != "" {
		_ = os.WriteFile(localPath, data, 0o600)
	}
	w.Header().Set("Cache-Control", "public, max-age=604800")
	w.Header().Set("Content-Type", "image/png")
	_, _ = w.Write(data)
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
		"A_Music_ME_Set19_Heartsteel_Top_Act2_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Heartsteel_Chord_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Heartsteel_Bottom_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Classical_Top_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Classical_Top_Act2_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Classical_Chord_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Classical_Chord_Act2_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Jazz_Top_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Jazz_Top_Act2_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Pentakill_Top_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Pentakill_Top_Act2_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Pentakill_Bottom_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_Pentakill_Bottom_Act2_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_TrueDamage_Top_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_DJSona_Top_Act1_Battle_Gold_A.ogg",
		"A_Music_ME_Set19_EDM_Bottom_Act1_Battle_Gold_A.ogg",
	}
}
