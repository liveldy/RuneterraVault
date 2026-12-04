package meta

import (
	"context"
	"encoding/json"
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"
)

func TestMetaServiceEndToEndAndTonlParser(t *testing.T) {
	// 1. Verify TONL parser handles OP.GG MCP class declarations, lists, strings, null & nested structs
	tonl := `class Root: lang,champion_id,data
class Data: augments
class Aug: id,name,desc,tier,performance,popular

Root("zh_CN",103,Data([Aug(1136,"扇巴掌","每当你<status>定身</status>敌人时，获得10适应之力。",3,88.57,0.19)]))`
	parsed, err := ParseMCPPayload(tonl)
	if err != nil {
		t.Fatalf("ParseMCPPayload: %v", err)
	}
	augs := asSlice(asMap(asMap(parsed)["data"])["augments"])
	if len(augs) != 1 || asString(asMap(augs[0])["name"]) != "扇巴掌" || asInt(asMap(augs[0])["id"]) != 1136 {
		t.Fatalf("unexpected TONL decoded augs: %+v", parsed)
	}

	// 2. Mock Data Dragon + OP.GG REST + OP.GG MCP endpoints
	mux := http.NewServeMux()
	mux.HandleFunc("/api/versions.json", func(w http.ResponseWriter, r *http.Request) {
		_ = json.NewEncoder(w).Encode([]string{"16.23.1"})
	})
	mux.HandleFunc("/cdn/16.23.1/data/zh_CN/championFull.json", func(w http.ResponseWriter, r *http.Request) {
		_ = json.NewEncoder(w).Encode(map[string]any{
			"data": map[string]any{
				"Ahri": map[string]any{
					"id": "Ahri", "key": "103", "name": "九尾妖狐", "title": "阿狸",
					"lore": "天生与精神领域灵脉相连...", "allytips": []string{"用魅惑接欺诈宝珠"}, "enemytips": []string{"躲避魅惑"},
					"tags": []string{"Mage", "Assassin"}, "partype": "法力",
					"info": map[string]int{"attack": 3, "defense": 4, "magic": 8, "difficulty": 5},
					"stats": map[string]float64{
						"hp": 590, "hpperlevel": 104, "mp": 418, "mpperlevel": 25,
						"movespeed": 330, "armor": 21, "armorperlevel": 4.7, "spellblock": 30, "spellblockperlevel": 1.3,
						"attackrange": 550, "attackdamage": 53, "attackdamageperlevel": 3, "attackspeed": 0.668, "attackspeedperlevel": 2.2,
					},
					"passive": map[string]any{"name": "摄魂夺魄", "description": "击杀后回复生命值。", "image": map[string]string{"full": "Ahri_P.png"}},
					"spells": []map[string]any{
						{"id": "AhriQ", "name": "欺诈宝珠", "description": "放出并收回宝珠造成魔法与<trueDamage>真实伤害</trueDamage>。", "cooldownBurn": "7", "costBurn": "55/65/75/85/95", "rangeBurn": "970", "image": map[string]string{"full": "AhriQ.png"}},
						{"id": "AhriW", "name": "妖异狐火", "description": "释放三团狐火。", "cooldownBurn": "9/8/7/6/5", "costBurn": "30", "rangeBurn": "725", "image": map[string]string{"full": "AhriW.png"}},
						{"id": "AhriE", "name": "魅惑妖术", "description": "魅惑命中的第一个敌人。", "cooldownBurn": "12", "costBurn": "60", "rangeBurn": "975", "image": map[string]string{"full": "AhriE.png"}},
						{"id": "AhriR", "name": "灵魄突袭", "description": "冲刺并发射灵魄矢。", "cooldownBurn": "130/115/100", "costBurn": "100", "rangeBurn": "450", "image": map[string]string{"full": "AhriR.png"}},
					},
				},
				"Sylas": map[string]any{
					"id": "Sylas", "key": "517", "name": "解脱者", "title": "塞拉斯", "tags": []string{"Mage", "Assassin"},
					"passive": map[string]any{"name": "破敌禁法", "description": "强化普攻。", "image": map[string]string{"full": "SylasP.png"}},
					"spells":  []map[string]any{},
				},
			},
		})
	})
	mux.HandleFunc("/cdn/16.23.1/data/zh_CN/item.json", func(w http.ResponseWriter, r *http.Request) {
		_ = json.NewEncoder(w).Encode(map[string]any{
			"data": map[string]any{
				"3118": map[string]any{"name": "残疫", "plaintext": "强力终极技能法强装备", "gold": map[string]int{"total": 2700}, "image": map[string]string{"full": "3118.png"}},
			},
		})
	})
	mux.HandleFunc("/cdn/16.23.1/data/zh_CN/summoner.json", func(w http.ResponseWriter, r *http.Request) {
		_ = json.NewEncoder(w).Encode(map[string]any{
			"data": map[string]any{
				"SummonerFlash": map[string]any{"id": "SummonerFlash", "key": "4", "name": "闪现", "description": "瞬移一段距离", "image": map[string]string{"full": "SummonerFlash.png"}},
			},
		})
	})
	mux.HandleFunc("/cdn/16.23.1/data/zh_CN/runesReforged.json", func(w http.ResponseWriter, r *http.Request) {
		_ = json.NewEncoder(w).Encode([]map[string]any{
			{"id": 8100, "key": "Domination", "name": "主宰", "icon": "perk-images/Styles/Domination.png", "slots": []map[string]any{
				{"runes": []map[string]any{{"id": 8112, "name": "电刑", "icon": "perk-images/Domination/Electrocute.png", "shortDesc": "三次攻击触发额外伤害"}}},
			}},
		})
	})

	rankedResp := map[string]any{
		"data": []map[string]any{
			{
				"id": 103,
				"positions": []map[string]any{
					{
						"name": "MID",
						"stats": map[string]any{
							"play": 62000, "win_rate": 0.514, "pick_rate": 0.11, "ban_rate": 0.04, "role_rate": 0.96, "kda": 2.58,
							"tier_data": map[string]int{"tier": 1, "rank": 2, "rank_prev": 5, "rank_prev_patch": 6},
						},
						"counters": []map[string]any{{"champion_id": 517, "play": 1000, "win": 550}},
					},
				},
			},
		},
	}
	for _, r := range []string{"global", "kr", "tw", "na", "euw", "jp"} {
		reg := r
		mux.HandleFunc("/"+reg+"/champions/ranked", func(w http.ResponseWriter, req *http.Request) {
			_ = json.NewEncoder(w).Encode(rankedResp)
		})
	}
	mux.HandleFunc("/kr/champions/aram", func(w http.ResponseWriter, req *http.Request) {
		_ = json.NewEncoder(w).Encode(map[string]any{
			"data": []map[string]any{
				{"id": 103, "average_stats": map[string]any{"play": 28000, "win_rate": 0.504, "pick_rate": 0.105, "kda": 3.46, "tier_data": map[string]int{"tier": 2, "rank": 15}}},
			},
		})
	})
	mux.HandleFunc("/kr/champions/arena", func(w http.ResponseWriter, req *http.Request) {
		_ = json.NewEncoder(w).Encode(map[string]any{
			"data": []map[string]any{
				{"id": 103, "average_stats": map[string]any{"play": 6440, "win": 3475, "total_place": 21672, "first_place": 1230, "pick_rate": 0.113, "kills": 49891, "assists": 69836, "deaths": 44203, "tier_data": map[string]int{"tier": 2, "rank": 42}}},
			},
		})
	})
	mux.HandleFunc("/kr/champions/ranked/ahri/mid", func(w http.ResponseWriter, req *http.Request) {
		_ = json.NewEncoder(w).Encode(map[string]any{
			"data": map[string]any{
				"summary":         rankedResp["data"].([]map[string]any)[0],
				"core_items":      []map[string]any{{"ids": []int{3118}, "play": 5000, "win": 2700, "pick_rate": 0.25}},
				"summoner_spells": []map[string]any{{"ids": []int{4}, "play": 5000, "win": 2650, "pick_rate": 0.9}},
				"runes":           []map[string]any{{"id": 8112, "primary_page_id": 8100, "primary_rune_ids": []int{8112}, "secondary_page_id": 8100, "secondary_rune_ids": []int{}, "stat_mod_ids": []int{5008}, "play": 5000, "win": 2700, "pick_rate": 0.6}},
				"skill_masteries": []map[string]any{{"ids": []string{"Q", "W", "E"}, "play": 4000, "win": 2200, "pick_rate": 0.8}},
				"skills":          []map[string]any{{"order": []string{"Q", "W", "E", "Q"}, "play": 4000, "win": 2200, "pick_rate": 0.8}},
				"counters":        []map[string]any{{"champion_id": 517, "play": 1000, "win": 550}},
				"game_lengths":    []map[string]any{{"game_length": 0, "rate": 0.50, "average": 0.50, "rank": 10}, {"game_length": 25, "rate": 0.53, "average": 0.50, "rank": 4}},
				"trends":          map[string]any{"win": []map[string]any{{"version": "16.23", "rate": 0.514, "rank": 2}}, "pick": []map[string]any{}, "ban": []map[string]any{}},
			},
		})
	})
	mux.HandleFunc("/mcp", func(w http.ResponseWriter, r *http.Request) {
		var rpc map[string]any
		_ = json.NewDecoder(r.Body).Decode(&rpc)
		method, _ := rpc["method"].(string)
		if method == "initialize" {
			w.Header().Set("Mcp-Session-Id", "sess-1")
			_ = json.NewEncoder(w).Encode(map[string]any{"jsonrpc": "2.0", "id": rpc["id"], "result": map[string]any{}})
			return
		}
		_ = json.NewEncoder(w).Encode(map[string]any{
			"jsonrpc": "2.0", "id": rpc["id"],
			"result": map[string]any{"content": []map[string]string{{"type": "text", "text": `{"data":{}}`}}},
		})
	})

	ts := httptest.NewServer(mux)
	defer ts.Close()

	svc, err := New(Config{
		DataDragonBaseURL: ts.URL,
		OpggAPIBaseURL:    ts.URL,
		OpggMCPURL:        ts.URL + "/mcp",
		CacheDir:          t.TempDir(),
	})
	if err != nil {
		t.Fatalf("meta.New: %v", err)
	}

	ctx := context.Background()
	boot, err := svc.GetBootstrap(ctx, true)
	if err != nil {
		t.Fatalf("GetBootstrap: %v", err)
	}
	if boot.Patch != "16.23" || len(boot.Champions) != 2 || boot.KoreaTier == nil || len(boot.KoreaTier.Items) != 1 || boot.ArenaTier == nil || boot.ArenaTier.Items[0].FirstPlaceRate <= 18 {
		t.Fatalf("unexpected bootstrap output: %+v", boot)
	}

	cd, err := svc.GetChampionDetail(ctx, "Ahri", "kr", "ranked", "emerald_plus", "mid")
	if err != nil {
		t.Fatalf("GetChampionDetail: %v", err)
	}
	if cd.Encyclopedia.TitleZh != "阿狸" || len(cd.Encyclopedia.Spells) != 4 || strings.Contains(cd.Encyclopedia.Spells[0].Description, "<trueDamage>") {
		t.Fatalf("expected localized encyclopedia without HTML tags: %+v", cd.Encyclopedia)
	}
	if len(cd.CoreItems) != 1 || cd.CoreItems[0].Items[0].NameZh != "残疫" || len(cd.Runes) != 1 || cd.Runes[0].StatShards[0].NameZh != "适应之力" {
		t.Fatalf("unexpected build/rune localization: items=%+v runes=%+v", cd.CoreItems, cd.Runes)
	}
	if len(cd.CountersEasy) != 1 || cd.CountersEasy[0].OpponentKey != "Sylas" || cd.CountersEasy[0].WinRate != 55.0 {
		t.Fatalf("unexpected counters: %+v", cd.CountersEasy)
	}
	if len(cd.RegionComparisons) != 6 || len(cd.GameLengths) != 2 {
		t.Fatalf("expected 6 region comparisons and 2 game length buckets, got reg=%d gl=%d", len(cd.RegionComparisons), len(cd.GameLengths))
	}

	if lvl18 := ComputeLevelStat(590, 104, 18); lvl18 < 2300 || lvl18 > 2400 {
		t.Fatalf("unexpected lvl 18 HP scaling: %v", lvl18)
	}
}
