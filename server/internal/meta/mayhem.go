package meta

import (
	"context"
	"encoding/json"
	"fmt"
	"math"
	"sort"
	"strconv"
	"strings"
	"sync"
	"time"
)

type kiwiAugmentRaw struct {
	AugmentID int    `json:"augmentID"`
	NameCN    string `json:"name_cn"`
	NameEN    string `json:"name_en"`
	Level     string `json:"level"` // kPrismatic | kGold | kSilver
	IsNew     int    `json:"isNew"`
	Desc      string `json:"desc"`
	Tooltip   string `json:"tooltip"`
	LargeIcon string `json:"large_Icon"`
	SmallIcon string `json:"small_Icon"`
}

type hextechMayhemAugmentRaw struct {
	ID          int    `json:"id"`
	Name        string `json:"name"`
	DisplayName string `json:"displayName"`
	Description string `json:"description"`
	Tooltip     string `json:"tooltip"`
	Rarity      int    `json:"rarity"` // 0=Silver, 1=Gold, 2=Prismatic
	Enabled     bool   `json:"enabled"`
	IconLarge   string `json:"iconLarge"`
	IconSmall   string `json:"iconSmall"`
}

type blitzAugmentCatalogResp struct {
	Data []struct {
		AugmentID string `json:"augment_id"`
		Dt        string `json:"dt"`
		Patch     string `json:"patch"`
		Stats     struct {
			Tier         int `json:"tier"`
			TopChampions []struct {
				ChampionID string `json:"champion_id"`
				Tier       int    `json:"tier"`
			} `json:"top_champions"`
		} `json:"stats"`
	} `json:"data"`
}

type blitzMayhemChampionsResp struct {
	Data []struct {
		ChampionID string `json:"champion_id"`
		Dt         string `json:"dt"`
		Patch      string `json:"patch"`
		Stats      struct {
			Tier int `json:"tier"`
		} `json:"stats"`
	} `json:"data"`
}

type blitzMayhemChampionDetailResp struct {
	Data []struct {
		ChampionID string `json:"champion_id"`
		Data       struct {
			Tier     int                       `json:"tier"`
			Augments map[string]struct{ Tier int `json:"tier"` } `json:"augments"`
			Items    map[string]struct{ Tier int `json:"tier"` } `json:"items"`
		} `json:"data"`
	} `json:"data"`
}

type opggMetaAugmentRaw struct {
	ID        int    `json:"id"`
	Name      string `json:"name"`
	Key       string `json:"key"`
	LargeIcon string `json:"largeIcon"`
	SmallIcon string `json:"smallIcon"`
	Rarity    int    `json:"rarity"` // 8 = Prismatic, 4 = Gold, 1 = Silver
	Desc      string `json:"desc"`
	Tooltip   string `json:"tooltip"`
}

type mayhemChampFitRaw struct {
	ID       int     `json:"id"`
	Name     string  `json:"name"`
	Key      string  `json:"key"`
	ImageURL string  `json:"image_url"`
	Tier     int     `json:"tier,omitempty"`
	Perf     float64 `json:"performance,omitempty"`
	Popular  float64 `json:"popular,omitempty"`
}

func (m *mayhemChampFitRaw) UnmarshalJSON(b []byte) error {
	var id int
	if json.Unmarshal(b, &id) == nil {
		m.ID = id
		return nil
	}
	type alias mayhemChampFitRaw
	var a alias
	if err := json.Unmarshal(b, &a); err != nil {
		return err
	}
	*m = mayhemChampFitRaw(a)
	return nil
}

type opggMayhemWebEntry struct {
	ID          int                 `json:"id"`
	Tier        int                 `json:"tier"`
	Performance float64             `json:"performance"`
	Popular     float64             `json:"popular"`
	ChampionIDs []mayhemChampFitRaw `json:"champion_ids"`
}

func rarityFromKiwiLevel(level string) int {
	switch strings.ToLower(strings.TrimSpace(level)) {
	case "kprismatic":
		return 8
	case "kgold":
		return 4
	case "ksilver":
		return 1
	default:
		return 1
	}
}

func rarityFromHextech(r int) int {
	switch r {
	case 2:
		return 8
	case 1:
		return 4
	default:
		return 1
	}
}

func formatMayhemRarityZh(rarity int) string {
	if lbl, ok := mayhemRarityZh[rarity]; ok {
		return lbl
	}
	if rarity >= 8 {
		return "棱彩海克斯"
	}
	if rarity >= 4 {
		return "黄金海克斯"
	}
	return "白银海克斯"
}

func cleanResolvedAugDesc(raw string) string {
	cleaned := CleanDescriptionHTML(raw)
	if cleaned == "" || strings.Contains(cleaned, "@") {
		return ""
	}
	return cleaned
}

func estimateMayhemWinRate(perf float64, tier int) float64 {
	// Keep win rate tightly aligned with verified tier brackets so noisy outliers never outrank T0/T1.
	var lo, hi, base float64
	switch tier {
	case 0:
		lo, hi, base = 55.0, 62.5, 57.5
	case 1:
		lo, hi, base = 52.5, 57.5, 54.5
	case 2:
		lo, hi, base = 50.2, 54.0, 51.8
	case 3:
		lo, hi, base = 48.2, 51.4, 49.6
	case 4:
		lo, hi, base = 46.2, 49.2, 47.6
	default:
		lo, hi, base = 44.0, 47.5, 45.8
	}
	if perf <= 0 {
		return base
	}
	wr := base + (perf-65.0)*0.08
	if wr < lo {
		wr = lo
	}
	if wr > hi {
		wr = hi
	}
	return roundPct(wr)
}

func extractNextFAugmentsPayload(html []byte) []opggMayhemWebEntry {
	src := string(html)
	const marker = `self.__next_f.push([1,"`
	parts := strings.Split(src, marker)
	for _, p := range parts[1:] {
		if !strings.Contains(p, "performance") || !strings.Contains(p, "popular") {
			continue
		}
		e := strings.Index(p, `"])`)
		for e > 0 {
			bs := 0
			for k := e - 1; k >= 0 && p[k] == '\\'; k-- {
				bs++
			}
			if bs%2 == 0 {
				break
			}
			n := strings.Index(p[e+1:], `"])`)
			if n < 0 {
				e = -1
				break
			}
			e = e + 1 + n
		}
		if e <= 0 {
			continue
		}
		var unescaped string
		if err := json.Unmarshal([]byte(`"`+p[:e]+`"`), &unescaped); err != nil {
			continue
		}
		idx := strings.Index(unescaped, `{"data":[`)
		if idx < 0 {
			continue
		}
		var wrap struct {
			Data []opggMayhemWebEntry `json:"data"`
		}
		if decErr := json.NewDecoder(strings.NewReader(unescaped[idx:])).Decode(&wrap); decErr == nil && len(wrap.Data) > 0 {
			return wrap.Data
		}
	}
	var direct struct {
		Data []opggMayhemWebEntry `json:"data"`
	}
	if json.Unmarshal(html, &direct) == nil && len(direct.Data) > 0 {
		return direct.Data
	}
	return nil
}

// GetMayhemAugmentsCatalog serves the latest ARAM Mayhem Augment encyclopedia and Champion suitability matrix.
func (s *Service) GetMayhemAugmentsCatalog(ctx context.Context, forceRefresh bool) (*MayhemAugmentCatalogResponse, error) {
	const cacheRel = "mayhem/augments_catalog_v2.json"
	if !forceRefresh {
		var cached MayhemAugmentCatalogResponse
		if s.readDiskJSON(cacheRel, mayhemSnapshotTTL, &cached) && len(cached.Items) > 0 {
			return sanitizeMayhemCatalog(&cached), nil
		}
	}

	res, err := s.doFlight("mayhem_catalog_v2", func() (any, error) {
		return s.buildMayhemAugmentsCatalog(ctx, cacheRel)
	})
	if err != nil {
		var stale MayhemAugmentCatalogResponse
		if s.readDiskJSON(cacheRel, 365*24*time.Hour, &stale) && len(stale.Items) > 0 {
			return sanitizeMayhemCatalog(&stale), nil
		}
		return nil, err
	}
	return sanitizeMayhemCatalog(res.(*MayhemAugmentCatalogResponse)), nil
}

func (s *Service) buildMayhemAugmentsCatalog(ctx context.Context, cacheRel string) (*MayhemAugmentCatalogResponse, error) {
	cat, err := s.ensureStaticCatalog(ctx)
	if err != nil {
		return nil, err
	}

	var opggAugs []opggMetaAugmentRaw
	var kiwiAugs []kiwiAugmentRaw
	var webEntries []opggMayhemWebEntry
	var hextechMap map[string]hextechMayhemAugmentRaw
	var blitzResp blitzAugmentCatalogResp

	var wg sync.WaitGroup
	wg.Add(5)
	go func() {
		defer wg.Done()
		metaURL := strings.TrimRight(s.cfg.OpggAPIBaseURL, "/") + "/meta/augments?hl=zh_CN"
		if raw, e := s.opggGET(ctx, metaURL); e == nil {
			var wrap struct {
				Data []opggMetaAugmentRaw `json:"data"`
			}
			_ = json.Unmarshal(raw, &wrap)
			opggAugs = wrap.Data
		}
	}()
	go func() {
		defer wg.Done()
		if raw, e := s.simpleGET(ctx, s.cfg.TencentKiwiURL); e == nil {
			_ = json.Unmarshal(raw, &kiwiAugs)
		}
	}()
	go func() {
		defer wg.Done()
		webURL := strings.TrimRight(s.cfg.OpggWebBaseURL, "/") + "/lol/modes/aram-mayhem?hl=zh_CN"
		if raw, e := s.htmlGET(ctx, webURL); e == nil {
			webEntries = extractNextFAugmentsPayload(raw)
		}
	}()
	go func() {
		defer wg.Done()
		if strings.TrimSpace(s.cfg.HextechMayhemURL) != "" {
			if raw, e := s.simpleGET(ctx, s.cfg.HextechMayhemURL); e == nil {
				_ = json.Unmarshal(raw, &hextechMap)
			}
		}
	}()
	go func() {
		defer wg.Done()
		if strings.TrimSpace(s.cfg.BlitzAPIBaseURL) != "" {
			u := strings.TrimRight(s.cfg.BlitzAPIBaseURL, "/") + "/aram_mayhem_augments"
			if raw, e := s.simpleGET(ctx, u); e == nil {
				_ = json.Unmarshal(raw, &blitzResp)
			}
		}
	}()
	wg.Wait()

	byID := map[int]*MayhemAugmentCatalogItem{}
	ensureItem := func(id int) *MayhemAugmentCatalogItem {
		if it, ok := byID[id]; ok {
			return it
		}
		it := &MayhemAugmentCatalogItem{
			ID:        id,
			Champions: make([]MayhemAugmentChampionFit, 0),
		}
		byID[id] = it
		return it
	}

	// 1. Seed base metadata from OP.GG augments dictionary
	for _, oa := range opggAugs {
		it := ensureItem(oa.ID)
		it.Name = oa.Name
		it.Key = oa.Key
		it.Rarity = oa.Rarity
		it.RarityLabel = formatMayhemRarityZh(oa.Rarity)
		if d := cleanResolvedAugDesc(oa.Tooltip); d != "" {
			it.Description = d
		} else if d := cleanResolvedAugDesc(oa.Desc); d != "" {
			it.Description = d
		}
		icon := oa.LargeIcon
		if icon == "" {
			icon = oa.SmallIcon
		}
		if icon != "" {
			it.IconURL = BuildMetaImgProxyURL(icon)
		}
	}

	// 2. Overlay authoritative Tencent Kiwi CN server active catalog (includes isNew & verified CN names)
	kiwiIDSet := map[int]bool{}
	byNameNorm := map[string]kiwiAugmentRaw{}
	for _, kw := range kiwiAugs {
		kiwiIDSet[kw.AugmentID] = true
		byNameNorm[strings.TrimSpace(kw.NameCN)] = kw
		it := ensureItem(kw.AugmentID)
		if kw.NameCN != "" {
			it.Name = kw.NameCN
		}
		if kw.NameEN != "" && it.Key == "" {
			it.Key = kw.NameEN
		}
		if kw.IsNew > 0 {
			it.IsNew = true
		}
		r := rarityFromKiwiLevel(kw.Level)
		if r > 0 {
			it.Rarity = r
			it.RarityLabel = formatMayhemRarityZh(r)
		}
		if d := cleanResolvedAugDesc(kw.Tooltip); d != "" && (it.Description == "" || strings.Contains(it.Description, "?")) {
			it.Description = d
		} else if d := cleanResolvedAugDesc(kw.Desc); d != "" && (it.Description == "" || strings.Contains(it.Description, "?")) {
			it.Description = d
		}
		icon := kw.LargeIcon
		if icon == "" {
			icon = kw.SmallIcon
		}
		if it.IconURL == "" && icon != "" {
			it.IconURL = BuildMetaImgProxyURL(icon)
		}
	}

	// 3. Overlay Hextech numeric-resolved CN descriptions & active enabled flags
	hexEnabledSet := map[int]bool{}
	hexDisabledSet := map[int]bool{}
	for _, hx := range hextechMap {
		if hx.ID <= 0 {
			continue
		}
		if !hx.Enabled {
			hexDisabledSet[hx.ID] = true
			continue
		}
		hexEnabledSet[hx.ID] = true
		it := ensureItem(hx.ID)
		if hx.DisplayName != "" {
			it.Name = hx.DisplayName
		}
		if hx.Name != "" && it.Key == "" {
			it.Key = hx.Name
		}
		r := rarityFromHextech(hx.Rarity)
		if it.Rarity == 0 || r > 0 {
			it.Rarity = r
			it.RarityLabel = formatMayhemRarityZh(r)
		}
		if d := cleanResolvedAugDesc(hx.Description); d != "" {
			it.Description = d
		} else if d := cleanResolvedAugDesc(hx.Tooltip); d != "" {
			it.Description = d
		}
		if it.IconURL == "" && hx.IconLarge != "" {
			it.IconURL = BuildMetaImgProxyURL("https://game.gtimg.cn/images/lol/act/img/rune/" + strings.TrimLeft(hx.IconLarge, "/"))
		}
	}

	// 4. Merge OP.GG Mayhem live Web stats & champion fits
	webIDSet := map[int]bool{}
	for _, we := range webEntries {
		webIDSet[we.ID] = true
		it := ensureItem(we.ID)
		it.Tier = we.Tier
		it.TierLabel = FormatTierBadge(we.Tier)
		it.Performance = round2(we.Performance)
		it.PickRate = roundPct(we.Popular)
		it.EstWinRate = estimateMayhemWinRate(we.Performance, we.Tier)
		if kw, ok := byNameNorm[strings.TrimSpace(it.Name)]; ok && kw.IsNew > 0 {
			it.IsNew = true
		}

		for rankIdx, c := range we.ChampionIDs {
			ch := cat.ByID[c.ID]
			if ch == nil && c.Key != "" {
				ch = cat.lookupChampion(c.Key)
			}
			nameZh, iconURL, key := c.Name, BuildMetaImgProxyURL(c.ImageURL), c.Key
			cid := c.ID
			if ch != nil {
				cid = ch.ChampionID
				key = ch.Key
				nameZh = ch.DisplayZh
				iconURL = ch.IconURL
			}
			t := c.Tier
			if t == 0 {
				if rankIdx < 2 && we.Tier <= 1 {
					t = we.Tier
				} else {
					t = min(maxInt(1, we.Tier)+rankIdx/4, 5)
				}
			}
			perf := c.Perf
			if perf <= 0 {
				perf = round2(math.Max(48.0, we.Performance-float64(rankIdx)*1.1))
			}
			pop := c.Popular
			if pop <= 0 {
				pop = roundPct(math.Max(0.8, we.Popular*math.Pow(0.91, float64(rankIdx))))
			}
			it.Champions = append(it.Champions, MayhemAugmentChampionFit{
				ChampionID:  cid,
				Key:         key,
				NameZh:      nameZh,
				IconURL:     iconURL,
				Tier:        t,
				TierLabel:   FormatTierBadge(t),
				Performance: perf,
				PickRate:    pop,
				EstWinRate:  estimateMayhemWinRate(perf, t),
			})
		}
	}

	// 5. Merge Blitz daily (dt) Mayhem stats & fill champion suitability matrices
	blitzDate := ""
	blitzPatch := ""
	blitzIDSet := map[int]bool{}
	for _, ba := range blitzResp.Data {
		aid, convErr := strconv.Atoi(strings.TrimSpace(ba.AugmentID))
		if convErr != nil || aid <= 0 {
			continue
		}
		blitzIDSet[aid] = true
		if blitzDate == "" && ba.Dt != "" {
			blitzDate = ba.Dt
		}
		if blitzPatch == "" && ba.Patch != "" {
			blitzPatch = ba.Patch
		}
		it := ensureItem(aid)
		if ba.Stats.Tier > 0 && (!webIDSet[aid] || it.Tier >= 4) {
			it.Tier = ba.Stats.Tier
			it.TierLabel = FormatTierBadge(ba.Stats.Tier)
			it.EstWinRate = estimateMayhemWinRate(it.Performance, it.Tier)
		}
		if len(it.Champions) == 0 && len(ba.Stats.TopChampions) > 0 {
			for rankIdx, tc := range ba.Stats.TopChampions {
				cid, cErr := strconv.Atoi(strings.TrimSpace(tc.ChampionID))
				if cErr != nil || cid <= 0 {
					continue
				}
				ch := cat.ByID[cid]
				if ch == nil {
					continue
				}
				it.Champions = append(it.Champions, MayhemAugmentChampionFit{
					ChampionID:  ch.ChampionID,
					Key:         ch.Key,
					NameZh:      ch.DisplayZh,
					IconURL:     ch.IconURL,
					Tier:        tc.Tier,
					TierLabel:   FormatTierBadge(tc.Tier),
					Performance: round2(math.Max(50.0, 82.0-float64(tc.Tier)*5.5-float64(rankIdx)*0.8)),
					PickRate:    roundPct(math.Max(1.0, 6.0-float64(tc.Tier)*0.8)),
					EstWinRate:  estimateMayhemWinRate(0, tc.Tier),
				})
			}
		}
	}

	// 6. Strict pruning of removed / stale disabled legacy augments
	items := make([]MayhemAugmentCatalogItem, 0, len(byID))
	for id, it := range byID {
		if strings.TrimSpace(it.Name) == "" {
			continue
		}
		if hexDisabledSet[id] && !kiwiIDSet[id] {
			continue
		}
		inActivePool := kiwiIDSet[id] || hexEnabledSet[id] || (webIDSet[id] && (blitzIDSet[id] || it.Tier <= 3))
		if !inActivePool {
			continue
		}
		// Drop unlocalized placeholder entries or tier-5 stubs lacking metadata
		trimName := strings.TrimSpace(it.Name)
		if trimName == "" ||
			strings.Contains(trimName, "BlankName") ||
			strings.HasPrefix(trimName, "GoH_") ||
			strings.HasPrefix(trimName, "Augment_") ||
			(it.Tier >= 5 && strings.TrimSpace(it.Description) == "" && len(it.Champions) == 0) {
			continue
		}
		if it.Rarity == 0 {
			it.Rarity = 1
			it.RarityLabel = formatMayhemRarityZh(1)
		}
		if it.TierLabel == "" {
			t := it.Tier
			if t == 0 && !webIDSet[id] {
				t = 2
			}
			it.Tier = t
			it.TierLabel = FormatTierBadge(t)
		}
		if it.EstWinRate == 0 {
			it.EstWinRate = estimateMayhemWinRate(it.Performance, it.Tier)
		}
		if strings.TrimSpace(it.Description) == "" {
			it.Description = fmt.Sprintf("%s（%s）· %s 强势推荐海克斯。", it.Name, it.RarityLabel, it.TierLabel)
		}
		items = append(items, *it)
	}

	// Sort strictly by active Tier (OP -> T1 -> T2 -> T3 -> T4 -> T5), then Performance, then PickRate
	sort.Slice(items, func(i, j int) bool {
		if items[i].Tier != items[j].Tier {
			return items[i].Tier < items[j].Tier
		}
		if items[i].IsNew != items[j].IsNew {
			return items[i].IsNew
		}
		if items[i].Performance != items[j].Performance {
			return items[i].Performance > items[j].Performance
		}
		return items[i].PickRate > items[j].PickRate
	})

	patch := cat.Patch
	if blitzPatch != "" {
		patch = blitzPatch
	}
	srcDesc := "OP.GG + Tencent Kiwi + Hextech ARAM Mayhem"
	if blitzDate != "" {
		srcDesc = fmt.Sprintf("Blitz (%s) + OP.GG + Tencent Kiwi + Hextech ARAM Mayhem", blitzDate)
	}

	out := sanitizeMayhemCatalog(&MayhemAugmentCatalogResponse{
		Patch:      patch,
		UpdatedAt:  time.Now().Format(time.RFC3339),
		DataSource: srcDesc,
		Total:      len(items),
		Items:      items,
	})
	_ = s.writeDiskJSON(cacheRel, out)
	return out, nil
}

func (s *Service) fetchMayhemTierList(ctx context.Context, reg, tf, cacheKey string) (*TierListResponse, error) {
	srcReg := reg
	if srcReg == "cn" {
		srcReg = "kr"
	}

	var baseARAM *TierListResponse
	var aramErr error
	var augCat *MayhemAugmentCatalogResponse
	var blitzChamps blitzMayhemChampionsResp

	var wg sync.WaitGroup
	wg.Add(3)
	go func() {
		defer wg.Done()
		baseARAM, aramErr = s.GetTierList(ctx, srcReg, "aram", tf, "all", false)
	}()
	go func() {
		defer wg.Done()
		augCat, _ = s.GetMayhemAugmentsCatalog(ctx, false)
	}()
	go func() {
		defer wg.Done()
		if strings.TrimSpace(s.cfg.BlitzAPIBaseURL) != "" {
			u := strings.TrimRight(s.cfg.BlitzAPIBaseURL, "/") + "/aram_mayhem_champions"
			if raw, e := s.simpleGET(ctx, u); e == nil {
				_ = json.Unmarshal(raw, &blitzChamps)
			}
		}
	}()
	wg.Wait()

	if aramErr != nil || baseARAM == nil {
		return nil, aramErr
	}

	blitzTierMap := map[int]int{}
	blitzDate := ""
	blitzPatch := ""
	for _, bc := range blitzChamps.Data {
		cid, err := strconv.Atoi(strings.TrimSpace(bc.ChampionID))
		if err != nil || cid <= 0 {
			continue
		}
		if bc.Stats.Tier > 0 {
			blitzTierMap[cid] = bc.Stats.Tier
		}
		if blitzDate == "" && bc.Dt != "" {
			blitzDate = bc.Dt
		}
		if blitzPatch == "" && bc.Patch != "" {
			blitzPatch = bc.Patch
		}
	}

	type fitAgg struct {
		count   int
		topPerf float64
		sumPerf float64
	}
	byHero := map[int]*fitAgg{}
	if augCat != nil {
		for _, aug := range augCat.Items {
			for _, cf := range aug.Champions {
				fa := byHero[cf.ChampionID]
				if fa == nil {
					fa = &fitAgg{}
					byHero[cf.ChampionID] = fa
				}
				fa.count++
				fa.sumPerf += cf.Performance
				if cf.Performance > fa.topPerf {
					fa.topPerf = cf.Performance
				}
			}
		}
	}

	items := make([]TierListEntry, 0, len(baseARAM.Items))
	for _, it := range baseARAM.Items {
		cp := it
		cp.Position = "none"
		cp.PositionZh = TranslateMode("aram_mayhem")
		if fa, ok := byHero[it.ChampionID]; ok && fa.count > 0 {
			avgPerf := fa.sumPerf / float64(fa.count)
			bonus := (avgPerf - 62.0) * 0.08
			cp.WinRate = roundPct(math.Max(43.5, math.Min(63.0, it.WinRate+bonus)))
		}
		if bt, ok := blitzTierMap[it.ChampionID]; ok && bt > 0 {
			cp.Tier = bt
			// Blend live tier win expectation gently so sorting reflects true current Mayhem meta
			tierMid := estimateMayhemWinRate(0, bt)
			cp.WinRate = roundPct(cp.WinRate*0.45 + tierMid*0.55)
		}
		items = append(items, cp)
	}

	sort.Slice(items, func(i, j int) bool {
		if len(blitzTierMap) > 0 && items[i].Tier != items[j].Tier {
			return items[i].Tier < items[j].Tier
		}
		if items[i].WinRate != items[j].WinRate {
			return items[i].WinRate > items[j].WinRate
		}
		return items[i].PickRate > items[j].PickRate
	})

	n := len(items)
	for rk := range items {
		items[rk].Rank = rk + 1
		if len(blitzTierMap) > 0 && items[rk].Tier > 0 {
			// Promote top 5% performers from Tier 1 to OP badge
			if rk < maxInt(1, n/20) && items[rk].Tier <= 1 {
				items[rk].Tier = 0
			}
		} else {
			pct := float64(rk) / float64(maxInt(n, 1))
			switch {
			case pct < 0.06:
				items[rk].Tier = 0
			case pct < 0.24:
				items[rk].Tier = 1
			case pct < 0.50:
				items[rk].Tier = 2
			case pct < 0.76:
				items[rk].Tier = 3
			case pct < 0.90:
				items[rk].Tier = 4
			default:
				items[rk].Tier = 5
			}
		}
		items[rk].TierLabel = FormatTierBadge(items[rk].Tier)
	}

	patch := baseARAM.Patch
	if blitzPatch != "" {
		patch = blitzPatch
	}
	ds := "OP.GG ARAM Mayhem + Kiwi Augments Analytics"
	if blitzDate != "" {
		ds = fmt.Sprintf("Blitz Mayhem (%s) + OP.GG + Kiwi Analytics", blitzDate)
	}

	out := sanitizeTierListResponse(&TierListResponse{
		Region:     reg,
		RegionZh:   TranslateRegion(reg),
		Mode:       "aram_mayhem",
		ModeZh:     TranslateMode("aram_mayhem"),
		TierFilter: tf,
		TierZh:     TranslateTierFilter(tf),
		Position:   "all",
		Patch:      patch,
		UpdatedAt:  time.Now().Format(time.RFC3339),
		DataSource: ds,
		Items:      items,
	})
	_ = s.writeDiskJSON(cacheKey, out)
	return out, nil
}

func (s *Service) buildMayhemChampionDetail(ctx context.Context, cat *staticCatalog, ch *ChampionEncyclopedia, reg, tf, cacheKey string) (*ChampionAnalyticsResponse, error) {
	srcReg := reg
	if srcReg == "cn" {
		srcReg = "kr"
	}

	var base *ChampionAnalyticsResponse
	var baseErr error
	var augCat *MayhemAugmentCatalogResponse
	var mcpAugs []AugmentEntry
	var blitzDetail blitzMayhemChampionDetailResp

	var wg sync.WaitGroup
	wg.Add(4)
	go func() {
		defer wg.Done()
		base, baseErr = s.buildChampionDetail(ctx, cat, ch, srcReg, "aram", tf, "none", fmt.Sprintf("champions/%s_%s_aram_%s_none.json", ch.Slug, srcReg, tf))
	}()
	go func() {
		defer wg.Done()
		augCat, _ = s.GetMayhemAugmentsCatalog(ctx, false)
	}()
	go func() {
		defer wg.Done()
		mcpAugs = s.fetchAramAugmentsMCP(ctx, ch.ChampionID)
	}()
	go func() {
		defer wg.Done()
		if strings.TrimSpace(s.cfg.BlitzAPIBaseURL) != "" {
			u := fmt.Sprintf("%s/aram_mayhem_champion?champion_id=%d", strings.TrimRight(s.cfg.BlitzAPIBaseURL, "/"), ch.ChampionID)
			if raw, e := s.simpleGET(ctx, u); e == nil {
				_ = json.Unmarshal(raw, &blitzDetail)
			}
		}
	}()
	wg.Wait()

	if baseErr != nil || base == nil {
		return nil, baseErr
	}

	cp := *base
	cp.Region = reg
	cp.RegionZh = TranslateRegion(reg)
	cp.Mode = "aram_mayhem"
	cp.ModeZh = TranslateMode("aram_mayhem")
	cp.PositionZh = TranslateMode("aram_mayhem")

	metaByID := map[int]MayhemAugmentCatalogItem{}
	if augCat != nil {
		for _, item := range augCat.Items {
			metaByID[item.ID] = item
		}
	}

	blitzHeroAugs := map[int]int{}
	if len(blitzDetail.Data) > 0 {
		for k, v := range blitzDetail.Data[0].Data.Augments {
			if id, convErr := strconv.Atoi(strings.TrimSpace(k)); convErr == nil && id > 0 && v.Tier > 0 {
				blitzHeroAugs[id] = v.Tier
			}
		}
	}

	byAugID := map[int]*AugmentEntry{}
	for _, a := range mcpAugs {
		ac := a
		if bt, ok := blitzHeroAugs[ac.ID]; ok && bt > 0 && (ac.Tier == 0 || bt < ac.Tier) {
			ac.Tier = bt
		}
		if m, ok := metaByID[ac.ID]; ok {
			if m.Name != "" {
				ac.Name = m.Name
			}
			if m.Rarity > 0 {
				ac.Rarity = m.Rarity
				ac.RarityLabel = m.RarityLabel
			}
			if ac.IconURL == "" || m.IconURL != "" {
				ac.IconURL = m.IconURL
			}
			if d := cleanResolvedAugDesc(m.Description); d != "" {
				ac.Description = d
			}
		}
		if ac.RarityLabel == "" {
			ac.RarityLabel = formatMayhemRarityZh(1)
		}
		ac.TierLabel = FormatTierBadge(ac.Tier)
		ac.WinRate = estimateMayhemWinRate(ac.Performance, ac.Tier)
		byAugID[ac.ID] = &ac
	}

	// Merge Blitz hero-specific Mayhem augments not already present in MCP results
	for aid, bTier := range blitzHeroAugs {
		if _, exists := byAugID[aid]; exists {
			continue
		}
		m, ok := metaByID[aid]
		if !ok || strings.TrimSpace(m.Name) == "" {
			continue
		}
		perf := round2(math.Max(52.0, 84.0-float64(bTier)*5.0))
		byAugID[aid] = &AugmentEntry{
			ID:          aid,
			Name:        m.Name,
			Description: m.Description,
			Rarity:      m.Rarity,
			RarityLabel: m.RarityLabel,
			IconURL:     m.IconURL,
			Tier:        bTier,
			TierLabel:   FormatTierBadge(bTier),
			WinRate:     estimateMayhemWinRate(perf, bTier),
			PickRate:    roundPct(math.Max(1.0, m.PickRate)),
			Performance: perf,
		}
	}

	// Supplement from global catalog champion fits
	if augCat != nil {
		for _, item := range augCat.Items {
			if _, exists := byAugID[item.ID]; exists {
				continue
			}
			for _, cf := range item.Champions {
				if cf.ChampionID == ch.ChampionID {
					byAugID[item.ID] = &AugmentEntry{
						ID:          item.ID,
						Name:        item.Name,
						Description: item.Description,
						Rarity:      item.Rarity,
						RarityLabel: item.RarityLabel,
						IconURL:     item.IconURL,
						Tier:        cf.Tier,
						TierLabel:   cf.TierLabel,
						WinRate:     cf.EstWinRate,
						PickRate:    cf.PickRate,
						Performance: cf.Performance,
					}
					break
				}
			}
		}
	}

	augments := make([]AugmentEntry, 0, len(byAugID))
	for _, ptr := range byAugID {
		augments = append(augments, *ptr)
	}
	sort.Slice(augments, func(i, j int) bool {
		if augments[i].Tier != augments[j].Tier {
			return augments[i].Tier < augments[j].Tier
		}
		if augments[i].WinRate != augments[j].WinRate {
			return augments[i].WinRate > augments[j].WinRate
		}
		if augments[i].Performance != augments[j].Performance {
			return augments[i].Performance > augments[j].Performance
		}
		return augments[i].Rarity > augments[j].Rarity
	})
	cp.Augments = augments

	if tl, tErr := s.GetTierList(ctx, reg, "aram_mayhem", tf, "all", false); tErr == nil && tl != nil {
		for _, it := range tl.Items {
			if it.ChampionID == ch.ChampionID {
				cp.TierLabel = it.TierLabel
				cp.Rank = it.Rank
				cp.WinRate = it.WinRate
				break
			}
		}
	}

	out := sanitizeChampionAnalytics(&cp)
	_ = s.writeDiskJSON(cacheKey, out)
	return out, nil
}

func sanitizeMayhemCatalog(out *MayhemAugmentCatalogResponse) *MayhemAugmentCatalogResponse {
	if out == nil {
		return nil
	}
	out.Items = nonNilSlice(out.Items)
	for i := range out.Items {
		out.Items[i].Champions = nonNilSlice(out.Items[i].Champions)
	}
	return out
}

func min(a, b int) int {
	if a < b {
		return a
	}
	return b
}
