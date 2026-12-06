package tools

import (
	"context"
	"encoding/json"
	"fmt"
	"net/http"
	"net/url"
	"os"
	"path/filepath"
	"regexp"
	"sort"
	"strings"
	"time"

	"runeterravault/internal/storage"
)

const (
	tencentHeroListURL = "https://game.gtimg.cn/images/lol/act/img/js/heroList/hero_list.js"
)

var validHeroID = regexp.MustCompile(`^[0-9]{1,6}$`)

type tencentHeroListPayload struct {
	Hero []struct {
		HeroID      string `json:"heroId"`
		Name        string `json:"name"`
		Alias       string `json:"alias"`
		Title       string `json:"title"`
		SelectAudio string `json:"selectAudio"`
		BanAudio    string `json:"banAudio"`
	} `json:"hero"`
}

// DefaultChampionQuotes returns curated Simplified Chinese LoL champion pick/classic quotes paired with official audio streams.
func (s *Service) DefaultChampionQuotes() []storage.ChampionQuoteRecord {
	ver := s.cfg.DDragonVer
	type row struct {
		id, cid, alias, name, cat, kind, text string
	}
	seeds := []row{
		{"q-103-pick", "103", "Ahri", "九尾妖狐 · 阿狸", "选人语音", "choose", "我们心有灵犀，不是吗？"},
		{"q-157-pick", "157", "Yasuo", "疾风剑豪 · 亚索", "选人语音", "choose", "死亡如风，常伴吾身。"},
		{"q-887-pick", "887", "Gwen", "灵罗娃娃 · 格温", "经典台词", "choose", "这一切比梦还美好，而且还是真的，我永远不会忘记。"},
		{"q-64-pick", "64", "LeeSin", "盲僧 · 李青", "选人语音", "choose", "我用双手，成就你的梦想。"},
		{"q-238-pick", "238", "Zed", "影流之主 · 劫", "选人语音", "choose", "无形之刃，最为致命。"},
		{"q-222-pick", "222", "Jinx", "暴走萝莉 · 金克丝", "选人语音", "choose", "热身完毕。"},
		{"q-412-pick", "412", "Thresh", "魂锁典狱长 · 锤石", "选人语音", "choose", "我们要怎样进行这令人愉悦的折磨呢？"},
		{"q-266-pick", "266", "Aatrox", "暗裔剑魔 · 亚托克斯", "选人语音", "choose", "聆听灭绝的死寂吧。"},
		{"q-81-pick", "81", "Ezreal", "探险家 · 伊泽瑞尔", "选人语音", "choose", "是时候表演真正的技术了。"},
		{"q-145-pick", "145", "Kaisa", "虚空之女 · 卡莎", "选人语音", "choose", "你是猎物，还是猎人？"},
		{"q-55-pick", "55", "Katarina", "不祥之刃 · 卡特琳娜", "选人语音", "choose", "我已经做出了我的选择。"},
		{"q-99-pick", "99", "Lux", "光辉女郎 · 拉克丝", "选人语音", "choose", "都亮起来吧。"},
		{"q-86-pick", "86", "Garen", "德玛西亚之力 · 盖伦", "选人语音", "choose", "人在塔在！"},
		{"q-92-pick", "92", "Riven", "放逐之刃 · 瑞雯", "选人语音", "choose", "断剑重铸之日，其势骑士归来之时！"},
		{"q-22-pick", "22", "Ashe", "寒冰射手 · 艾希", "选人语音", "choose", "世间万物皆系于一箭之上。"},
		{"q-67-pick", "67", "Vayne", "暗夜猎手 · 薇恩", "选人语音", "choose", "让我们来猎杀那些陷入黑暗中的人吧。"},
		{"q-25-pick", "25", "Morgana", "堕落天使 · 莫甘娜", "选人语音", "choose", "我会叫他们好受的。"},
		{"q-236-pick", "236", "Lucian", "圣枪游侠 · 卢锡安", "选人语音", "choose", "人终有一死，而有些人则需要一点小小的帮助。"},
		{"q-202-pick", "202", "Jhin", "戏命师 · 烬", "选人语音", "choose", "于杀戮之中盛放，亦如黎明中的花朵。"},
		{"q-7-pick", "7", "Leblanc", "诡术妖姬 · 乐芙兰", "选人语音", "choose", "黑玫瑰将再次绽放。"},
		{"q-141-pick", "141", "Kayn", "影流之镰 · 凯隐", "选人语音", "choose", "你够资格吗？也许不够。"},
		{"q-875-pick", "875", "Sett", "腕豪 · 瑟提", "选人语音", "choose", "要么打，要么滚。"},
		{"q-234-pick", "234", "Viego", "破败之王 · 佛耶戈", "选人语音", "choose", "永失吾爱，举目破败。"},
		{"q-777-pick", "777", "Yone", "封魔剑魂 · 永恩", "选人语音", "choose", "花团锦簇的节日用来铭记逝者，而我，宁愿被人遗忘！"},
		{"q-84-pick", "84", "Akali", "离群之刺 · 阿卡丽", "选人语音", "choose", "不听命于任何人的刺客，最可怕。"},
		{"q-245-pick", "245", "Ekko", "时间刺客 · 艾克", "选人语音", "choose", "时间，不在于你拥有多少，而在于你怎么使用。"},
		{"q-147-pick", "147", "Seraphine", "星籁歌姬 · 萨勒芬妮", "选人语音", "choose", "大声唱吧！"},
		{"q-122-pick", "122", "Darius", "诺克萨斯之手 · 德莱厄斯", "选人语音", "choose", "只有我才能带领我们走向胜利。"},
		{"q-119-pick", "119", "Draven", "荣耀行刑官 · 德莱文", "选人语音", "choose", "欢迎来到德莱联盟！"},
		{"q-17-pick", "17", "Teemo", "迅捷斥候 · 提莫", "选人语音", "choose", "提莫队长正在待命！"},
		{"q-61-pick", "61", "Orianna", "发条魔灵 · 奥莉安娜", "选人语音", "choose", "我们会帮你杀敌，这肯定很有趣。"},
		{"q-523-pick", "523", "Aphelios", "残月之肃 · 厄斐琉斯", "选人语音", "choose", "厄斐琉斯，千万利器莫过于你的信念。"},
		{"q-201-pick", "201", "Braum", "弗雷尔卓德之心 · 布隆", "选人语音", "choose", "心脏，是最强壮的肌肉。"},
		{"q-51-pick", "51", "Caitlyn", "皮城女警 · 凯特琳", "选人语音", "choose", "好戏开场了。"},
		{"q-254-pick", "254", "Vi", "皮城执法官 · 蔚", "选人语音", "choose", "先打一拳，打的时候再把问题问个遍。"},
		{"q-89-pick", "89", "Leona", "曙光女神 · 蕾欧娜", "选人语音", "choose", "黎明就在眼前。"},
		{"q-518-pick", "518", "Neeko", "万花通灵 · 妮蔻", "选人语音", "choose", "选哪个都行，我要变成所有人！"},
		{"q-82-pick", "82", "Mordekaiser", "铁铠冥魂 · 莫德凯撒", "选人语音", "choose", "我将带来巨大的痛苦。"},
		{"q-43-pick", "43", "Karma", "天启者 · 卡尔玛", "选人语音", "choose", "要永远相信你的灵魂。"},
		{"q-711-pick", "711", "Vex", "愁云使者 · 薇古丝", "选人语音", "choose", "随便吧，反正最后大家都得死。"},
		{"q-16-pick", "16", "Soraka", "众星之子 · 索拉卡", "选人语音", "choose", "只要我还活着，就不会有人遭受苦难。"},
		{"q-37-pick", "37", "Sona", "琴瑟仙女 · 娑娜", "选人语音", "choose", "只有你能听见我的话，召唤师。今天我们演奏哪一首？"},
	}

	out := make([]storage.ChampionQuoteRecord, 0, len(seeds))
	for _, r := range seeds {
		out = append(out, storage.ChampionQuoteRecord{
			ID:            r.id,
			ChampionID:    r.cid,
			ChampionAlias: r.alias,
			ChampionName:  r.name,
			Category:      r.cat,
			Text:          r.text,
			IconUrl:       s.championIconProxyURL(ver, r.alias),
			AudioKind:     r.kind,
			AudioPath:     fmt.Sprintf("/api/v1/tools/quotes/audio?kind=%s&id=%s", r.kind, r.cid),
			UpdatedBy:     "Riot Official",
		})
	}
	return out
}

func (s *Service) championIconProxyURL(ver, alias string) string {
	// Normalize Tencent/CDragon alias casing mismatches onto DDragon square icon names.
	norm := strings.TrimSpace(alias)
	switch strings.ToLower(norm) {
	case "wukong", "monkeyking":
		norm = "MonkeyKing"
	case "fiddlesticks":
		norm = "Fiddlesticks"
	case "leblanc":
		norm = "Leblanc"
	case "khazix":
		norm = "Khazix"
	case "kaisa":
		norm = "Kaisa"
	case "chogath":
		norm = "Chogath"
	case "velkoz":
		norm = "Velkoz"
	case "reksai":
		norm = "RekSai"
	case "belveth":
		norm = "Belveth"
	case "ksante":
		norm = "KSante"
	case "kogmaw":
		norm = "KogMaw"
	case "tahmkench":
		norm = "TahmKench"
	case "aurelionsol":
		norm = "AurelionSol"
	case "drmundo":
		norm = "DrMundo"
	case "jarvaniv":
		norm = "JarvanIV"
	case "leesin":
		norm = "LeeSin"
	case "masteryi":
		norm = "MasterYi"
	case "missfortune":
		norm = "MissFortune"
	case "twistedfate":
		norm = "TwistedFate"
	case "xinzhao":
		norm = "XinZhao"
	case "renata":
		norm = "Renata"
	}
	return "/api/v1/tools/img?u=" + url.QueryEscape(fmt.Sprintf("https://ddragon.leagueoflegends.com/cdn/%s/img/champion/%s.png", ver, norm))
}

// GetQuoteChampions returns all League of Legends champions with official voice line paths.
func (s *Service) GetQuoteChampions(ctx context.Context) []QuoteChampionItem {
	s.mu.RLock()
	if len(s.quoteChampsCache) > 0 && time.Since(s.quoteChampsAt) < 12*time.Hour {
		cached := append([]QuoteChampionItem(nil), s.quoteChampsCache...)
		s.mu.RUnlock()
		return cached
	}
	s.mu.RUnlock()

	var raw []byte
	cacheFile := ""
	if s.cfg.CacheDir != "" {
		cacheFile = filepath.Join(s.cfg.CacheDir, "meta", "tencent_hero_list.json")
		if info, err := os.Stat(cacheFile); err == nil && info.Size() > 1024 && time.Since(info.ModTime()) < 24*time.Hour {
			if b, rerr := os.ReadFile(cacheFile); rerr == nil {
				raw = b
			}
		}
	}
	if len(raw) == 0 {
		if fetched, ferr := s.fetchBytes(ctx, tencentHeroListURL); ferr == nil && len(fetched) > 1024 {
			raw = fetched
			if cacheFile != "" {
				_ = os.WriteFile(cacheFile, raw, 0o600)
			}
		}
	}

	out := []QuoteChampionItem{}
	ver := s.cfg.DDragonVer
	if len(raw) > 0 {
		var payload tencentHeroListPayload
		if json.Unmarshal(raw, &payload) == nil {
			for _, h := range payload.Hero {
				cid := strings.TrimSpace(h.HeroID)
				if !validHeroID.MatchString(cid) {
					continue
				}
				nameZh := strings.TrimSpace(h.Name)
				title := strings.TrimSpace(h.Title)
				label := nameZh
				if title != "" && title != nameZh {
					label = nameZh + " · " + title
				}
				out = append(out, QuoteChampionItem{
					ChampionID:  cid,
					Alias:       strings.TrimSpace(h.Alias),
					NameZh:      label,
					IconUrl:     s.championIconProxyURL(ver, h.Alias),
					ChooseAudio: fmt.Sprintf("/api/v1/tools/quotes/audio?kind=choose&id=%s", cid),
					BanAudio:    fmt.Sprintf("/api/v1/tools/quotes/audio?kind=ban&id=%s", cid),
				})
			}
		}
	}

	if len(out) == 0 {
		// Fallback to curated seed champions when upstream hero list is offline.
		seen := map[string]bool{}
		for _, q := range s.DefaultChampionQuotes() {
			if seen[q.ChampionID] {
				continue
			}
			seen[q.ChampionID] = true
			out = append(out, QuoteChampionItem{
				ChampionID:  q.ChampionID,
				Alias:       q.ChampionAlias,
				NameZh:      q.ChampionName,
				IconUrl:     q.IconUrl,
				ChooseAudio: fmt.Sprintf("/api/v1/tools/quotes/audio?kind=choose&id=%s", q.ChampionID),
				BanAudio:    fmt.Sprintf("/api/v1/tools/quotes/audio?kind=ban&id=%s", q.ChampionID),
			})
		}
	}

	sort.Slice(out, func(i, j int) bool { return out[i].NameZh < out[j].NameZh })
	s.mu.Lock()
	s.quoteChampsCache = out
	s.quoteChampsAt = time.Now()
	s.mu.Unlock()
	return out
}

// ServeQuoteAudio proxies and caches champion pick/ban .ogg voice lines cleanly from Tencent/CDragon.
func (s *Service) ServeQuoteAudio(w http.ResponseWriter, r *http.Request) {
	kind := strings.ToLower(strings.TrimSpace(r.URL.Query().Get("kind")))
	if kind != "choose" && kind != "ban" {
		http.Error(w, "invalid quote audio kind", http.StatusBadRequest)
		return
	}
	id := strings.TrimSpace(r.URL.Query().Get("id"))
	if !validHeroID.MatchString(id) {
		http.Error(w, "invalid hero id", http.StatusBadRequest)
		return
	}

	cacheName := fmt.Sprintf("vo_%s_%s.ogg", kind, id)
	primaryURL := fmt.Sprintf("https://game.gtimg.cn/images/lol/act/img/vo/%s/%s.ogg", kind, id)
	fallbackURL := fmt.Sprintf("https://raw.communitydragon.org/latest/plugins/rcp-be-lol-game-data/global/zh_cn/v1/champion-%s-vo/%s.ogg", kind, id)

	s.serveCachedRemoteWithFallback(w, r, []string{primaryURL, fallbackURL}, "quote_audio", cacheName, "audio/ogg", 256)
}
