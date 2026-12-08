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
	mux.HandleFunc("/meta/augments", func(w http.ResponseWriter, r *http.Request) {
		_ = json.NewEncoder(w).Encode(map[string]any{
			"data": []map[string]any{
				{"id": 3176, "name": "科学狂人", "key": "MadScientist", "rarity": 8, "largeIcon": "https://opgg-static.akamaized.net/mad.png", "desc": "变形强化"},
			},
		})
	})
	mux.HandleFunc("/kiwi/kiwi_augments.json", func(w http.ResponseWriter, r *http.Request) {
		_ = json.NewEncoder(w).Encode([]map[string]any{
			{"augmentID": 3176, "name_cn": "疯狂科学家", "level": "kPrismatic", "isNew": 1, "desc": "获得体型和速度加成。", "large_Icon": "https://game.gtimg.cn/mad.png"},
		})
	})
	mux.HandleFunc("/lol/modes/aram-mayhem", func(w http.ResponseWriter, r *http.Request) {
		payload := `5a:["$","$L5e",null,{"data":[{"id":3176,"tier":0,"performance":85.17,"popular":7.74,"champion_ids":[{"id":103,"name":"九尾妖狐","key":"ahri","image_url":"https://opgg-static.akamaized.net/ahri.png"}]},{"id":1418,"tier":5,"performance":127.5,"popular":0.01,"champion_ids":[]}]}]`
		enc, _ := json.Marshal(payload)
		_, _ = w.Write([]byte(`<script>self.__next_f.push([1,` + string(enc) + `])</script>`))
	})
	mux.HandleFunc("/hextech/aram-mayhem-augments.zh_cn.json", func(w http.ResponseWriter, r *http.Request) {
		_ = json.NewEncoder(w).Encode(map[string]any{
			"3176": map[string]any{"id": 3176, "name": "MadScientist", "displayName": "疯狂科学家", "description": "获得35%体型和25%移动速度。", "rarity": 2, "enabled": true, "iconLarge": "mad_large.png"},
			"1418": map[string]any{"id": 1418, "name": "CrackOpenThatEgg", "displayName": "砸开那颗蛋", "description": "", "rarity": 0, "enabled": false},
		})
	})
	mux.HandleFunc("/blitz/aram_mayhem_augments", func(w http.ResponseWriter, r *http.Request) {
		_ = json.NewEncoder(w).Encode(map[string]any{
			"data": []map[string]any{
				{"augment_id": "3176", "dt": "2026-12-08", "patch": "16.23", "stats": map[string]any{"tier": 1, "top_champions": []map[string]any{{"champion_id": "103", "tier": 1}}}},
			},
		})
	})
	mux.HandleFunc("/blitz/aram_mayhem_champions", func(w http.ResponseWriter, r *http.Request) {
		_ = json.NewEncoder(w).Encode(map[string]any{
			"data": []map[string]any{
				{"champion_id": "103", "dt": "2026-12-08", "patch": "16.23", "stats": map[string]any{"tier": 1}},
			},
		})
	})
	mux.HandleFunc("/blitz/aram_mayhem_champion", func(w http.ResponseWriter, r *http.Request) {
		_ = json.NewEncoder(w).Encode(map[string]any{
			"data": []map[string]any{
				{"champion_id": "103", "data": map[string]any{"tier": 1, "augments": map[string]any{"3176": map[string]any{"tier": 1}}}},
			},
		})
	})
	mux.HandleFunc("/qq/guideschampion_position.js", func(w http.ResponseWriter, r *http.Request) {
		_, _ = w.Write([]byte(`var GUIDES_POS={"list":{"103":{"mid":"661"}},"gameVer":"16.23"};/* trailing */`))
	})
	mux.HandleFunc("/qq/champDetail/champDetail_103.js", func(w http.ResponseWriter, r *http.Request) {
		_, _ = w.Write([]byte(`var CHAMPION_DETAIL_103={"status":"0","list":{"championLane":{"mid":{"lane":"mid","igamecnt":78065,"wincnt":40455,"lanewinrate":5182,"lanshowrate":661,"lanrate":9030,"kda":271,"core3itemjson":"{\"1\":{\"itemid\":\"3118\",\"igamecnt\":500,\"wincnt\":270,\"winrate\":5400,\"showrate\":2500}}","spellidjson":"{\"1\":{\"spellid\":\"4\",\"igamecnt\":500,\"wincnt\":270,\"winrate\":5400,\"showrate\":9000}}","perkdetail":"{\"3\":{\"1\":{\"perk\":\"8112&8112&8112&8112&8112&8112&5008\",\"igamecnt\":500,\"wincnt\":270,\"winrate\":5400,\"showrate\":6000}}}","skilljson":"{\"1\":{\"qwe\":\"1&2&3\",\"qwe_s\":\"4000\",\"sks\":{\"1\":{\"sk\":\"1&2&3&1\",\"sk_s\":\"800\",\"sk_w\":\"5300\"}}}}"}},"championTrend":{"mid":{"playtime_json":"{\"1\":\"100|200|5000\",\"2\":\"160|300|5333\"}"}},"championFight":{"mid":[{"championid2":"517","igamecnt":"1000","iwincnt":"550","winrate":"5500"}]}}};/* end */`))
	})
	mux.HandleFunc("/cdn/16.23.1/data/zh_CN/tft-champion.json", func(w http.ResponseWriter, r *http.Request) {
		_ = json.NewEncoder(w).Encode(map[string]any{"data": map[string]any{"DA_19_Jhin": map[string]any{"id": "DA_19_Jhin", "name": "烬", "cost": 4, "image": map[string]string{"icon": "Jhin.png", "group": "tft-champion"}}}})
	})
	mux.HandleFunc("/cdn/16.23.1/data/zh_CN/tft-trait.json", func(w http.ResponseWriter, r *http.Request) {
		_ = json.NewEncoder(w).Encode(map[string]any{"data": map[string]any{"DA_Virtuosos19": map[string]any{"id": "DA_Virtuosos19", "name": "名流乐手", "image": map[string]string{"icon": "Virtuosos.png", "group": "tft-trait"}}}})
	})
	mux.HandleFunc("/cdn/16.23.1/data/zh_CN/tft-item.json", func(w http.ResponseWriter, r *http.Request) {
		_ = json.NewEncoder(w).Encode(map[string]any{"data": map[string]any{"DA_InfinityEdge": map[string]any{"id": "DA_InfinityEdge", "name": "无尽之刃", "description": "暴击伤害提升。", "image": map[string]string{"icon": "IE.png", "group": "tft-item"}}}})
	})
	mux.HandleFunc("/cdn/16.23.1/data/zh_CN/tft-augments.json", func(w http.ResponseWriter, r *http.Request) {
		_ = json.NewEncoder(w).Encode(map[string]any{"data": map[string]any{}})
	})
	mux.HandleFunc("/metatft/comps", func(w http.ResponseWriter, r *http.Request) {
		_ = json.NewEncoder(w).Encode(map[string]any{
			"results": map[string]any{"data": map[string]any{"cluster_details": map[string]any{
				"430": map[string]any{"units_string": "DA_19_Jhin", "overall": map[string]any{"count": 1200, "avg": 3.55}, "name": []map[string]any{{"name": "DA_Virtuosos19", "type": "trait"}}, "builds": []map[string]any{{"unit": "DA_19_Jhin", "buildName": []string{"DA_InfinityEdge"}}}},
			}}},
		})
	})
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
	mux.HandleFunc("/kr/champions/aram/ahri/none", func(w http.ResponseWriter, req *http.Request) {
		_ = json.NewEncoder(w).Encode(map[string]any{
			"data": map[string]any{
				"summary": map[string]any{"id": 103, "average_stats": map[string]any{"play": 28000, "win_rate": 0.504, "pick_rate": 0.105, "kda": 3.46, "tier_data": map[string]int{"tier": 2, "rank": 15}}},
				"core_items": []map[string]any{{"ids": []int{3118}, "play": 4000, "win": 2100, "pick_rate": 0.22}},
				"summoner_spells": []map[string]any{{"ids": []int{4}, "play": 4000, "win": 2100, "pick_rate": 0.85}},
				"runes": []map[string]any{},
				"skills": []map[string]any{},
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
		params, _ := rpc["params"].(map[string]any)
		toolName, _ := params["name"].(string)
		args, _ := params["arguments"].(map[string]any)
		if toolName == "lol_list_aram_augments" {
			_ = json.NewEncoder(w).Encode(map[string]any{
				"jsonrpc": "2.0", "id": rpc["id"],
				"result": map[string]any{"content": []map[string]string{{"type": "text", "text": `{"data":{"augments":[{"id":3176,"name":"疯狂科学家","desc":"强化描述","tier":0,"performance":85.17,"popular":7.74}]}}`}}},
			})
			return
		}
		if toolName == "tft_list_meta_decks" {
			_ = json.NewEncoder(w).Encode(map[string]any{
				"jsonrpc": "2.0", "id": rpc["id"],
				"result": map[string]any{"content": []map[string]string{{"type": "text", "text": `{"data":[{"id":"d1","name":{"zh_CN":"古典乐 烬"},"cost":36,"teamCode":"02415TFTSet19","stat":{"opTier":"OP","opScore":4.6,"deck":{"avgPlacement":2.55,"winRate":0.33,"top4Rate":0.87,"pickRate":0.024,"compsCount":34050}},"traits":[{"key":"DA_Virtuosos19","numUnits":4,"style":"gold"}],"units":[{"key":"DA_19_Jhin","tier":2,"isCore":true,"cell":{"x":7,"y":1},"items":["DA_InfinityEdge"]}]}]}`}}},
			})
			return
		}
		if toolName == "tft_list_augments" {
			_ = json.NewEncoder(w).Encode(map[string]any{
				"jsonrpc": "2.0", "id": rpc["id"],
				"result": map[string]any{"content": []map[string]string{{"type": "text", "text": `{"headers":["apiName","desc","name","tier","imageUrl"],"rows":[["DA_18_FOURcing","获得一名4费弈子。","四之力","gold","https://c-tft-api.op.gg/img/f.png"]]}`}}},
			})
			return
		}
		if toolName == "tft_list_item_combinations" {
			_ = json.NewEncoder(w).Encode(map[string]any{
				"jsonrpc": "2.0", "id": rpc["id"],
				"result": map[string]any{"content": []map[string]string{{"type": "text", "text": `{"set":19,"data":[{"apiName":"DA_InfinityEdge","name":"无尽之刃","category":"core","desc":"暴击伤害提升","composition":["暴风大剑","拳套"]}]}`}}},
			})
			return
		}
		if toolName == "lol_get_pro_player_riot_id" {
			pname, _ := args["player_name"].(string)
			reg, _ := args["region"].(string)
			nick := "Zeka"
			rid := "ZekaTest#KR1"
			if strings.EqualFold(pname, "FakeAlias") {
				nick = "OtherPlayer"
			}
			_ = json.NewEncoder(w).Encode(map[string]any{
				"jsonrpc": "2.0", "id": rpc["id"],
				"result": map[string]any{"content": []map[string]string{{"type": "text", "text": `{"data":{"player":{"nickname":"` + nick + `","region":"` + reg + `","team":{"short_name":"HLE"},"riot_id":{"full":"` + rid + `"}}}}`}}},
			})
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
		DataDragonBaseURL:    ts.URL,
		OpggAPIBaseURL:       ts.URL,
		OpggWebBaseURL:       ts.URL,
		OpggMCPURL:           ts.URL + "/mcp",
		TencentGuidesBaseURL: ts.URL + "/qq",
		TencentKiwiURL:       ts.URL + "/kiwi/kiwi_augments.json",
		HextechMayhemURL:     ts.URL + "/hextech/aram-mayhem-augments.zh_cn.json",
		BlitzAPIBaseURL:      ts.URL + "/blitz",
		MetaTFTCompsURL:      ts.URL + "/metatft/comps",
		CacheDir:             t.TempDir(),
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
	if len(cd.RegionComparisons) != 7 || len(cd.GameLengths) != 2 {
		t.Fatalf("expected 7 region comparisons and 2 game length buckets, got reg=%d gl=%d", len(cd.RegionComparisons), len(cd.GameLengths))
	}
	cdBytes, _ := json.Marshal(cd)
	if strings.Contains(string(cdBytes), `":null`) {
		t.Fatalf("expected zero null arrays in ChampionAnalyticsResponse JSON: %s", string(cdBytes))
	}

	// Verify Tencent CN Tier List & Hero Dossier
	cnTier, err := svc.GetTierList(ctx, "cn", "ranked", "emerald_plus", "all", true)
	if err != nil || len(cnTier.Items) != 1 || cnTier.Items[0].WinRate != 51.8 {
		t.Fatalf("unexpected CN tier list: %+v err=%v", cnTier, err)
	}
	cnDet, err := svc.GetChampionDetail(ctx, "Ahri", "cn", "ranked", "emerald_plus", "mid")
	if err != nil || len(cnDet.CoreItems) != 1 || len(cnDet.CountersEasy) != 1 {
		t.Fatalf("unexpected CN champion detail: %+v err=%v", cnDet, err)
	}

	// Verify ARAM Mayhem Augment Encyclopedia, Tier List & Hero Dossier
	augCat, err := svc.GetMayhemAugmentsCatalog(ctx, true)
	if err != nil || len(augCat.Items) != 1 || augCat.Items[0].Name != "疯狂科学家" || !strings.Contains(augCat.Items[0].Description, "35%") || len(augCat.Items[0].Champions) != 1 {
		t.Fatalf("unexpected mayhem augments catalog: %+v err=%v", augCat, err)
	}
	mayhemTier, err := svc.GetTierList(ctx, "kr", "aram_mayhem", "emerald_plus", "all", true)
	if err != nil || len(mayhemTier.Items) != 1 || mayhemTier.Items[0].Tier != 0 {
		t.Fatalf("unexpected mayhem tierlist: %+v err=%v", mayhemTier, err)
	}
	mayhemDet, err := svc.GetChampionDetail(ctx, "Ahri", "kr", "aram_mayhem", "emerald_plus", "none")
	if err != nil || len(mayhemDet.Augments) != 1 || mayhemDet.Augments[0].Rarity != 8 || !strings.Contains(mayhemDet.Augments[0].Description, "35%") {
		t.Fatalf("unexpected mayhem hero detail: %+v err=%v", mayhemDet, err)
	}

	// Verify Pro Accounts list + exact-nickname MCP resolution
	pros, err := svc.GetProAccounts(ctx, "Zeka")
	if err != nil || len(pros.Items) < 20 || pros.Items[0].RiotID != "ZekaTest#KR1" {
		t.Fatalf("unexpected pro accounts resolution: %+v err=%v", pros, err)
	}
	prosAlias, _ := svc.GetProAccounts(ctx, "FakeAlias")
	if prosAlias.Items[0].Player != "Faker" {
		t.Fatalf("expected non-matching alias to fall back cleanly without pollution, got %s", prosAlias.Items[0].Player)
	}

	// Verify TFT Data Bootstrap (OP.GG MCP + MetaTFT + Data Dragon zh_CN)
	tftBoot, err := svc.GetTFTBootstrap(ctx, true)
	if err != nil || len(tftBoot.Decks) < 2 || tftBoot.Decks[0].Name != "古典乐 烬" || len(tftBoot.Augments) != 1 || len(tftBoot.Items) != 1 {
		t.Fatalf("unexpected TFT bootstrap: %+v err=%v", tftBoot, err)
	}

	if lvl18 := ComputeLevelStat(590, 104, 18); lvl18 < 2300 || lvl18 > 2400 {
		t.Fatalf("unexpected lvl 18 HP scaling: %v", lvl18)
	}
}

func TestExtractNextFAugmentsPayloadEscapedHTML(t *testing.T) {
	rscHTML := `<script>self.__next_f.push([1,"other chunk"])</script>` +
		`<script>self.__next_f.push([1,"66:T123,{\"data\":[{\"id\":3176,\"tier\":0,\"performance\":85.17,\"popular\":7.74,\"champion_ids\":[{\"id\":103,\"name\":\"Ahri\",\"key\":\"ahri\",\"image_url\":\"https://opgg-static.akamaized.net/meta/images/lol/16.23.1/champion/Ahri.png\"},81]}]}"])</script>`
	entries := extractNextFAugmentsPayload([]byte(rscHTML))
	if len(entries) != 1 || entries[0].ID != 3176 || entries[0].Performance != 85.17 || len(entries[0].ChampionIDs) != 2 || entries[0].ChampionIDs[1].ID != 81 {
		t.Fatalf("expected parsed RSC augment entry, got %+v", entries)
	}
}
