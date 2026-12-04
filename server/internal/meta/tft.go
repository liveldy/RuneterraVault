package meta

import (
	"context"
	"encoding/json"
	"fmt"
	"sort"
	"strings"
	"sync"
	"time"
)

type tftStaticEntry struct {
	ID          string `json:"id"`
	Name        string `json:"name"`
	Cost        int    `json:"cost"`
	Tier        int    `json:"tier"`
	Description string `json:"description"`
	Image       struct {
		Full  string `json:"full"`
		Icon  string `json:"icon"`
		Group string `json:"group"`
	} `json:"image"`
}

func formatTftAugmentTierZh(tier string) string {
	switch strings.ToLower(strings.TrimSpace(tier)) {
	case "prismatic":
		return "棱彩海克斯"
	case "gold":
		return "黄金海克斯"
	case "silver":
		return "白银海克斯"
	default:
		return strings.ToUpper(strings.TrimSpace(tier))
	}
}

// GetTFTBootstrap returns cached or live TFT meta comps, 4x7 hex boards, champion BIS builds, augments, and items in zh_CN.
func (s *Service) GetTFTBootstrap(ctx context.Context, forceRefresh bool) (*TFTBootstrapResponse, error) {
	const cacheRel = "tft/bootstrap.json"
	if !forceRefresh {
		var cached TFTBootstrapResponse
		if s.readDiskJSON(cacheRel, metaDetailTTL, &cached) && len(cached.Decks) > 0 {
			return sanitizeTFTBootstrap(&cached), nil
		}
	}

	res, err := s.doFlight("tft_bootstrap", func() (any, error) {
		return s.buildTFTBootstrap(ctx, cacheRel)
	})
	if err != nil {
		var stale TFTBootstrapResponse
		if s.readDiskJSON(cacheRel, 365*24*time.Hour, &stale) && len(stale.Decks) > 0 {
			return sanitizeTFTBootstrap(&stale), nil
		}
		return nil, err
	}
	return sanitizeTFTBootstrap(res.(*TFTBootstrapResponse)), nil
}

func (s *Service) buildTFTBootstrap(ctx context.Context, cacheRel string) (*TFTBootstrapResponse, error) {
	cat, err := s.ensureStaticCatalog(ctx)
	if err != nil {
		return nil, err
	}
	ddBase := strings.TrimRight(s.cfg.DataDragonBaseURL, "/")
	ver := cat.Patch + ".1"
	cdnBase := fmt.Sprintf("%s/cdn/%s", ddBase, ver)

	var champStatic, traitStatic, itemStatic, augStatic map[string]tftStaticEntry
	var decksRaw, augsRaw, itemsRaw, metatftRaw any

	fetchDDMap := func(file string) map[string]tftStaticEntry {
		raw, e := s.simpleGET(ctx, fmt.Sprintf("%s/data/zh_CN/%s", cdnBase, file))
		if e != nil {
			return nil
		}
		var wrap struct {
			Data map[string]tftStaticEntry `json:"data"`
		}
		if json.Unmarshal(raw, &wrap) == nil {
			return wrap.Data
		}
		return nil
	}

	var wg sync.WaitGroup
	wg.Add(8)
	go func() { defer wg.Done(); champStatic = fetchDDMap("tft-champion.json") }()
	go func() { defer wg.Done(); traitStatic = fetchDDMap("tft-trait.json") }()
	go func() { defer wg.Done(); itemStatic = fetchDDMap("tft-item.json") }()
	go func() { defer wg.Done(); augStatic = fetchDDMap("tft-augments.json") }()
	go func() {
		defer wg.Done()
		tCtx, c := context.WithTimeout(ctx, 12*time.Second)
		defer c()
		decksRaw, _ = s.mcp.CallTool(tCtx, "tft_list_meta_decks", map[string]any{"lang": "zh_CN"})
	}()
	go func() {
		defer wg.Done()
		tCtx, c := context.WithTimeout(ctx, 12*time.Second)
		defer c()
		augsRaw, _ = s.mcp.CallTool(tCtx, "tft_list_augments", map[string]any{"lang": "zh_CN"})
	}()
	go func() {
		defer wg.Done()
		tCtx, c := context.WithTimeout(ctx, 12*time.Second)
		defer c()
		itemsRaw, _ = s.mcp.CallTool(tCtx, "tft_list_item_combinations", map[string]any{"lang": "zh_CN"})
	}()
	go func() {
		defer wg.Done()
		if raw, e := s.opggGET(ctx, s.cfg.MetaTFTCompsURL); e == nil {
			_ = json.Unmarshal(raw, &metatftRaw)
		}
	}()
	wg.Wait()

	staticIconURL := func(e tftStaticEntry) string {
		img := e.Image.Icon
		if img == "" {
			img = e.Image.Full
		}
		if img == "" || e.Image.Group == "" {
			return ""
		}
		return BuildMetaImgProxyURL(fmt.Sprintf("%s/img/%s/%s", cdnBase, e.Image.Group, img))
	}

	// Build normalized item lookup map
	itemByAPI := map[string]TFTItemRef{}
	itemByShort := map[string]TFTItemRef{}
	for k, e := range itemStatic {
		ref := TFTItemRef{
			ApiName:     e.ID,
			Name:        e.Name,
			Description: CleanDescriptionHTML(e.Description),
			IconURL:     staticIconURL(e),
		}
		if ref.ApiName == "" {
			ref.ApiName = k
		}
		itemByAPI[strings.ToLower(ref.ApiName)] = ref
		itemByShort[strings.ToLower(k)] = ref
	}

	setNum := 19
	var itemList []TFTItemRef
	if im := asMap(itemsRaw); im != nil {
		if sn := asInt(im["set"]); sn > 0 {
			setNum = sn
		}
		for _, it := range asSlice(im["data"]) {
			m := asMap(it)
			api := asString(m["apiName"])
			ref := itemByAPI[strings.ToLower(api)]
			if ref.Name == "" {
				ref.Name = asString(m["name"])
			}
			ref.ApiName = api
			ref.Category = asString(m["category"])
			if d := CleanDescriptionHTML(asString(m["desc"])); d != "" {
				ref.Description = d
			}
			var comp []string
			for _, c := range asSlice(m["composition"]) {
				if cs := asString(c); cs != "" {
					comp = append(comp, cs)
				}
			}
			ref.Composition = nonNilSlice(comp)
			if ref.IconURL == "" && api != "" {
				ref.IconURL = BuildMetaImgProxyURL(fmt.Sprintf("%s/img/tft-item/%s.png", cdnBase, api))
			}
			itemByAPI[strings.ToLower(api)] = ref
			itemList = append(itemList, ref)
		}
	}
	if len(itemList) == 0 {
		for _, v := range itemByAPI {
			itemList = append(itemList, v)
		}
	}
	sort.Slice(itemList, func(i, j int) bool {
		if itemList[i].Category != itemList[j].Category {
			return itemList[i].Category < itemList[j].Category
		}
		return itemList[i].Name < itemList[j].Name
	})

	lookupItem := func(api string) TFTItemRef {
		low := strings.ToLower(strings.TrimSpace(api))
		if ref, ok := itemByAPI[low]; ok {
			return ref
		}
		if ref, ok := itemByShort[low]; ok {
			return ref
		}
		return TFTItemRef{
			ApiName: api,
			Name:    strings.TrimPrefix(api, "DA_"),
			IconURL: BuildMetaImgProxyURL(fmt.Sprintf("%s/img/tft-item/%s.png", cdnBase, api)),
		}
	}

	champByAPI := map[string]tftStaticEntry{}
	for k, c := range champStatic {
		if c.ID == "" {
			c.ID = k
		}
		champByAPI[strings.ToLower(c.ID)] = c
	}
	traitByAPI := map[string]tftStaticEntry{}
	for k, tr := range traitStatic {
		if tr.ID == "" {
			tr.ID = k
		}
		traitByAPI[strings.ToLower(tr.ID)] = tr
	}

	champAgg := map[string]*TFTChampionStat{}
	ensureChampStat := func(api string) *TFTChampionStat {
		low := strings.ToLower(strings.TrimSpace(api))
		if st, ok := champAgg[low]; ok {
			return st
		}
		ce := champByAPI[low]
		name := ce.Name
		if name == "" {
			name = strings.TrimPrefix(strings.TrimSuffix(api, "19"), "DA_")
		}
		cost := ce.Cost
		if cost == 0 {
			cost = ce.Tier
		}
		icon := staticIconURL(ce)
		if icon == "" && api != "" {
			icon = BuildMetaImgProxyURL(fmt.Sprintf("%s/img/tft-champion/%s.png", cdnBase, api))
		}
		st := &TFTChampionStat{
			ApiName:  api,
			Name:     name,
			Cost:     cost,
			IconURL:  icon,
			BisItems: make([]TFTItemRef, 0),
		}
		champAgg[low] = st
		return st
	}

	// Seed champ stats from static roster first so search/catalog always has complete coverage
	for _, ce := range champStatic {
		ensureChampStat(ce.ID)
	}

	var decks []TFTDeckEntry
	// 1. Primary OP.GG MCP Meta Decks (includes localized names, 4x7 hex coordinates, item builds & TeamCodes)
	if dm := asMap(decksRaw); dm != nil {
		for _, item := range asSlice(dm["data"]) {
			m := asMap(item)
			nameMap := asMap(m["name"])
			deckName := firstNonEmptyStr(asString(nameMap["zh_CN"]), asString(nameMap["zh_TW"]), asString(nameMap["en_US"]))
			st := asMap(m["stat"])
			deckStat := asMap(st["deck"])
			if deckStat == nil {
				deckStat = asMap(st["label"])
			}
			tier := strings.ToUpper(asString(st["opTier"]))
			if tier == "" {
				tier = "A"
			}
			avgPl := round2(asFloat(deckStat["avgPlacement"]))
			top4 := roundPct(asFloat(deckStat["top4Rate"]) * 100)
			winR := roundPct(asFloat(deckStat["winRate"]) * 100)
			pickR := roundPct(asFloat(deckStat["pickRate"]) * 100)
			plays := asInt(deckStat["compsCount"])

			var traits []TFTTraitRef
			for _, trVal := range asSlice(m["traits"]) {
				tm := asMap(trVal)
				tAPI := asString(tm["key"])
				if tAPI == "" {
					tAPI = asString(tm["apiName"])
				}
				te := traitByAPI[strings.ToLower(tAPI)]
				tName := te.Name
				if tName == "" {
					tName = asString(tm["name"])
				}
				if tName == "" {
					tName = strings.TrimSuffix(strings.TrimPrefix(tAPI, "DA_"), "19")
				}
				traits = append(traits, TFTTraitRef{
					ApiName: tAPI,
					Name:    tName,
					Count:   asInt(tm["numUnits"]),
					Style:   asString(tm["style"]),
					IconURL: staticIconURL(te),
				})
			}

			var units []TFTDeckUnit
			for _, uVal := range asSlice(m["units"]) {
				um := asMap(uVal)
				uAPI := asString(um["key"])
				if uAPI == "" {
					uAPI = asString(um["character_id"])
				}
				cs := ensureChampStat(uAPI)
				cell := asMap(um["cell"])
				var uItems []TFTItemRef
				for _, iVal := range asSlice(um["items"]) {
					iAPI := asString(iVal)
					if iAPI != "" {
						iref := lookupItem(iAPI)
						uItems = append(uItems, iref)
					}
				}
				isCore, _ := um["isCore"].(bool)
				if avgPl > 0 {
					if cs.PlayCount == 0 || avgPl < cs.AvgPlace {
						cs.AvgPlace = avgPl
						cs.Top4Rate = top4
						cs.WinRate = winR
						cs.Tier = tier
					}
					cs.PlayCount += plays
				}
				if len(uItems) > len(cs.BisItems) {
					cs.BisItems = append([]TFTItemRef(nil), uItems...)
				}
				units = append(units, TFTDeckUnit{
					ApiName:  uAPI,
					Name:     cs.Name,
					Cost:     cs.Cost,
					Tier:     asInt(um["tier"]),
					X:        asInt(cell["x"]),
					Y:        asInt(cell["y"]),
					IsCore:   isCore,
					Priority: asInt(um["priority"]),
					IconURL:  cs.IconURL,
					Items:    nonNilSlice(uItems),
				})
			}
			sort.Slice(units, func(i, j int) bool {
				if units[i].IsCore != units[j].IsCore {
					return units[i].IsCore
				}
				return units[i].Cost > units[j].Cost
			})

			decks = append(decks, TFTDeckEntry{
				ID:        asString(m["id"]),
				Name:      deckName,
				Tier:      tier,
				OpScore:   round2(asFloat(st["opScore"])),
				Cost:      asInt(m["cost"]),
				TeamCode:  asString(m["teamCode"]),
				AvgPlace:  avgPl,
				Top4Rate:  top4,
				WinRate:   winR,
				PickRate:  pickR,
				PlayCount: plays,
				Source:    "OP.GG TFT",
				Traits:    nonNilSlice(traits),
				Units:     nonNilSlice(units),
			})
		}
	}

	// 2. Supplement additional clusters & BIS builds from MetaTFT live cluster API
	if mtRoot := asMap(metatftRaw); mtRoot != nil {
		cd := asMap(asMap(asMap(mtRoot["results"])["data"])["cluster_details"])
		seenNames := map[string]bool{}
		for _, d := range decks {
			seenNames[strings.ToLower(d.Name)] = true
		}
		var mtExtras []TFTDeckEntry
		for cid, rawCluster := range cd {
			cm := asMap(rawCluster)
			ov := asMap(cm["overall"])
			count := asInt(ov["count"])
			avg := round2(asFloat(ov["avg"]))
			if count < 400 || avg <= 0 {
				continue
			}
			unitStrs := strings.Split(asString(cm["units_string"]), ",")
			// Gather BIS items per unit from cluster builds
			unitBuilds := map[string][]TFTItemRef{}
			for _, bVal := range asSlice(cm["builds"]) {
				bm := asMap(bVal)
				uName := strings.TrimSpace(asString(bm["unit"]))
				if uName == "" || len(unitBuilds[uName]) > 0 {
					continue
				}
				var bis []TFTItemRef
				for _, it := range asSlice(bm["buildName"]) {
					bis = append(bis, lookupItem(asString(it)))
				}
				unitBuilds[uName] = bis
			}

			var units []TFTDeckUnit
			totalCost := 0
			for idx, rawU := range unitStrs {
				uAPI := strings.TrimSpace(rawU)
				if uAPI == "" {
					continue
				}
				cs := ensureChampStat(uAPI)
				totalCost += cs.Cost
				bis := unitBuilds[uAPI]
				if len(bis) > len(cs.BisItems) {
					cs.BisItems = append([]TFTItemRef(nil), bis...)
				}
				if cs.PlayCount == 0 {
					cs.AvgPlace = avg
					cs.Top4Rate = roundPct(maxFloat(20.0, minFloat(85.0, (5.8-avg)*28.0)))
					cs.WinRate = roundPct(maxFloat(5.0, minFloat(38.0, (4.8-avg)*14.0)))
					cs.PlayCount = count
				}
				isCore := len(bis) > 0
				// Auto-assign readable hex coordinates: frontline (cost/tank or first 4) at y=3..4, carries backline y=1
				row, col := 1, (idx%7)+1
				if !isCore && idx < 4 {
					row = 4
					col = idx*2 + 1
					if col > 7 {
						col = 7
					}
				}
				units = append(units, TFTDeckUnit{
					ApiName: uAPI,
					Name:    cs.Name,
					Cost:    cs.Cost,
					Tier:    2,
					X:       col,
					Y:       row,
					IsCore:  isCore,
					IconURL: cs.IconURL,
					Items:   nonNilSlice(bis),
				})
			}

			var compParts []string
			for _, nmVal := range asSlice(cm["name"]) {
				nm := asMap(nmVal)
				rawTok := asString(nm["name"])
				if asString(nm["type"]) == "trait" {
					if te, ok := traitByAPI[strings.ToLower(rawTok)]; ok && te.Name != "" {
						compParts = append(compParts, te.Name)
						continue
					}
				} else if ce, ok := champByAPI[strings.ToLower(rawTok)]; ok && ce.Name != "" {
					compParts = append(compParts, ce.Name)
					continue
				}
				compParts = append(compParts, strings.TrimSuffix(strings.TrimPrefix(rawTok, "DA_"), "19"))
			}
			compName := strings.Join(compParts, " ")
			if compName == "" || seenNames[strings.ToLower(compName)] {
				continue
			}
			seenNames[strings.ToLower(compName)] = true

			tier := "B"
			switch {
			case avg <= 3.70:
				tier = "S"
			case avg <= 4.10:
				tier = "A"
			}
			mtExtras = append(mtExtras, TFTDeckEntry{
				ID:        "mt-" + cid,
				Name:      compName,
				Tier:      tier,
				OpScore:   round2(maxFloat(0, 6.5-avg)),
				Cost:      totalCost,
				AvgPlace:  avg,
				Top4Rate:  roundPct(maxFloat(25.0, minFloat(82.0, (5.7-avg)*28.0))),
				WinRate:   roundPct(maxFloat(6.0, minFloat(32.0, (4.7-avg)*12.5))),
				PickRate:  roundPct(minFloat(18.0, float64(count)/12000.0)),
				PlayCount: count,
				Source:    "MetaTFT Clusters",
				Traits:    make([]TFTTraitRef, 0),
				Units:     nonNilSlice(units),
			})
		}
		sort.Slice(mtExtras, func(i, j int) bool { return mtExtras[i].AvgPlace < mtExtras[j].AvgPlace })
		if len(mtExtras) > 14 {
			mtExtras = mtExtras[:14]
		}
		decks = append(decks, mtExtras...)
	}

	// 3. Build TFT Augments from OP.GG MCP table (`headers` + `rows`) + Data Dragon fallback
	var augList []TFTAugmentEntry
	seenAug := map[string]bool{}
	if am := asMap(augsRaw); am != nil {
		for _, rowVal := range asSlice(am["rows"]) {
			cols := asSlice(rowVal)
			if len(cols) < 4 {
				continue
			}
			api := asString(cols[0])
			desc := CleanDescriptionHTML(asString(cols[1]))
			name := asString(cols[2])
			tier := strings.ToLower(asString(cols[3]))
			img := ""
			if len(cols) >= 5 {
				img = BuildMetaImgProxyURL(asString(cols[4]))
			}
			if img == "" {
				if ae, ok := augStatic[api]; ok {
					img = staticIconURL(ae)
				}
			}
			seenAug[strings.ToLower(api)] = true
			augList = append(augList, TFTAugmentEntry{
				ApiName:     api,
				Name:        name,
				Tier:        tier,
				TierLabel:   formatTftAugmentTierZh(tier),
				Description: desc,
				IconURL:     img,
			})
		}
	}
	for _, ae := range augStatic {
		if seenAug[strings.ToLower(ae.ID)] {
			continue
		}
		augList = append(augList, TFTAugmentEntry{
			ApiName:     ae.ID,
			Name:        ae.Name,
			Tier:        "gold",
			TierLabel:   "海克斯强化",
			Description: CleanDescriptionHTML(ae.Description),
			IconURL:     staticIconURL(ae),
		})
	}
	sort.Slice(augList, func(i, j int) bool {
		if augList[i].Tier != augList[j].Tier {
			return augList[i].Tier > augList[j].Tier
		}
		return augList[i].Name < augList[j].Name
	})

	champList := make([]TFTChampionStat, 0, len(champAgg))
	for _, st := range champAgg {
		if st.Tier == "" {
			if st.Cost >= 5 {
				st.Tier = "S"
			} else if st.Cost == 4 {
				st.Tier = "A"
			} else {
				st.Tier = "B"
			}
		}
		champList = append(champList, *st)
	}
	sort.Slice(champList, func(i, j int) bool {
		if (champList[i].AvgPlace > 0) != (champList[j].AvgPlace > 0) {
			return champList[i].AvgPlace > 0
		}
		if champList[i].AvgPlace > 0 && champList[i].AvgPlace != champList[j].AvgPlace {
			return champList[i].AvgPlace < champList[j].AvgPlace
		}
		if champList[i].Cost != champList[j].Cost {
			return champList[i].Cost > champList[j].Cost
		}
		return champList[i].Name < champList[j].Name
	})

	out := sanitizeTFTBootstrap(&TFTBootstrapResponse{
		Patch:      cat.Patch,
		SetNumber:  setNum,
		UpdatedAt:  time.Now().Format(time.RFC3339),
		DataSource: "OP.GG TFT MCP + MetaTFT + Riot Data Dragon zh_CN",
		Decks:      decks,
		Champions:  champList,
		Augments:   augList,
		Items:      itemList,
	})
	_ = s.writeDiskJSON(cacheRel, out)
	return out, nil
}

func sanitizeTFTBootstrap(out *TFTBootstrapResponse) *TFTBootstrapResponse {
	if out == nil {
		return nil
	}
	out.Decks = nonNilSlice(out.Decks)
	for i := range out.Decks {
		out.Decks[i].Traits = nonNilSlice(out.Decks[i].Traits)
		out.Decks[i].Units = nonNilSlice(out.Decks[i].Units)
		for j := range out.Decks[i].Units {
			out.Decks[i].Units[j].Items = nonNilSlice(out.Decks[i].Units[j].Items)
		}
	}
	out.Champions = nonNilSlice(out.Champions)
	for i := range out.Champions {
		out.Champions[i].BisItems = nonNilSlice(out.Champions[i].BisItems)
	}
	out.Augments = nonNilSlice(out.Augments)
	out.Items = nonNilSlice(out.Items)
	for i := range out.Items {
		out.Items[i].Composition = nonNilSlice(out.Items[i].Composition)
	}
	return out
}

func firstNonEmptyStr(vals ...string) string {
	for _, v := range vals {
		if s := strings.TrimSpace(v); s != "" {
			return s
		}
	}
	return ""
}

func maxFloat(a, b float64) float64 {
	if a > b {
		return a
	}
	return b
}

func minFloat(a, b float64) float64 {
	if a < b {
		return a
	}
	return b
}
