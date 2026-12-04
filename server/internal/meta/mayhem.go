package meta

import (
	"context"
	"encoding/json"
	"fmt"
	"math"
	"sort"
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

func estimateMayhemWinRate(perf float64, tier int) float64 {
	if perf <= 0 {
		switch tier {
		case 0:
			return 58.5
		case 1:
			return 55.0
		case 2:
			return 52.0
		case 3:
			return 49.5
		default:
			return 47.0
		}
	}
	wr := 45.5 + perf*0.145
	if wr < 44.0 {
		wr = 44.0
	}
	if wr > 64.5 {
		wr = 64.5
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
	// Direct JSON fallback (useful for mock tests or API responses)
	var direct struct {
		Data []opggMayhemWebEntry `json:"data"`
	}
	if json.Unmarshal(html, &direct) == nil && len(direct.Data) > 0 {
		return direct.Data
	}
	return nil
}

// GetMayhemAugmentsCatalog serves the comprehensive Hextech Mayhem Augment encyclopedia and Champion suitability matrix.
func (s *Service) GetMayhemAugmentsCatalog(ctx context.Context, forceRefresh bool) (*MayhemAugmentCatalogResponse, error) {
	const cacheRel = "mayhem/augments_catalog.json"
	if !forceRefresh {
		var cached MayhemAugmentCatalogResponse
		if s.readDiskJSON(cacheRel, metaSnapshotTTL, &cached) && len(cached.Items) > 0 {
			return sanitizeMayhemCatalog(&cached), nil
		}
	}

	res, err := s.doFlight("mayhem_catalog", func() (any, error) {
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
	var wg sync.WaitGroup
	wg.Add(3)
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

	for _, oa := range opggAugs {
		it := ensureItem(oa.ID)
		it.Name = oa.Name
		it.Key = oa.Key
		it.Rarity = oa.Rarity
		it.RarityLabel = formatMayhemRarityZh(oa.Rarity)
		desc := oa.Tooltip
		if strings.TrimSpace(desc) == "" {
			desc = oa.Desc
		}
		it.Description = CleanDescriptionHTML(desc)
		icon := oa.LargeIcon
		if icon == "" {
			icon = oa.SmallIcon
		}
		it.IconURL = BuildMetaImgProxyURL(icon)
	}

	// Overlay official CN Kiwi definitions & prioritize CN names/descriptions where available
	byNameNorm := map[string]kiwiAugmentRaw{}
	for _, kw := range kiwiAugs {
		byNameNorm[strings.TrimSpace(kw.NameCN)] = kw
		it := ensureItem(kw.AugmentID)
		if kw.NameCN != "" {
			it.Name = kw.NameCN
		}
		if kw.IsNew > 0 {
			it.IsNew = true
		}
		r := rarityFromKiwiLevel(kw.Level)
		if it.Rarity == 0 {
			it.Rarity = r
			it.RarityLabel = formatMayhemRarityZh(r)
		}
		if strings.TrimSpace(it.Description) == "" || strings.Contains(it.Description, "?") {
			d := kw.Tooltip
			if strings.TrimSpace(d) == "" {
				d = kw.Desc
			}
			it.Description = CleanDescriptionHTML(d)
		}
		if it.IconURL == "" && kw.LargeIcon != "" {
			it.IconURL = BuildMetaImgProxyURL(kw.LargeIcon)
		}
	}

	// Merge global Mayhem tier, performance, popularity & champion suitability list
	for _, we := range webEntries {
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
			// Derive individual champion score decay down the ranked list if OP.GG web omits scalar
			perf := c.Perf
			if perf <= 0 {
				perf = round2(math.Max(48.0, we.Performance-float64(rankIdx)*0.9))
			}
			pop := c.Popular
			if pop <= 0 {
				pop = roundPct(math.Max(1.0, we.Popular*math.Pow(0.92, float64(rankIdx))))
			}
			t := c.Tier
			if t == 0 && rankIdx >= 3 {
				t = min(we.Tier+rankIdx/5, 5)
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

	// Only keep augments belonging to Mayhem (either appearing in Mayhem web data or Kiwi catalog)
	kiwiIDSet := map[int]bool{}
	for _, kw := range kiwiAugs {
		kiwiIDSet[kw.AugmentID] = true
	}
	webIDSet := map[int]bool{}
	for _, we := range webEntries {
		webIDSet[we.ID] = true
	}

	items := make([]MayhemAugmentCatalogItem, 0, len(byID))
	for id, it := range byID {
		if len(webIDSet) > 0 && !webIDSet[id] && !kiwiIDSet[id] {
			continue
		}
		if it.Name == "" {
			continue
		}
		if it.Rarity == 0 {
			it.Rarity = 1
			it.RarityLabel = formatMayhemRarityZh(1)
		}
		if it.TierLabel == "" {
			it.Tier = 2
			it.TierLabel = FormatTierBadge(2)
		}
		if it.EstWinRate == 0 {
			it.EstWinRate = estimateMayhemWinRate(it.Performance, it.Tier)
		}
		items = append(items, *it)
	}

	sort.Slice(items, func(i, j int) bool {
		if items[i].Performance != items[j].Performance {
			return items[i].Performance > items[j].Performance
		}
		if items[i].Rarity != items[j].Rarity {
			return items[i].Rarity > items[j].Rarity
		}
		return items[i].PickRate > items[j].PickRate
	})

	out := sanitizeMayhemCatalog(&MayhemAugmentCatalogResponse{
		Patch:      cat.Patch,
		UpdatedAt:  time.Now().Format(time.RFC3339),
		DataSource: "OP.GG ARAM Mayhem + Tencent Kiwi Official Catalog",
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
	baseARAM, err := s.GetTierList(ctx, srcReg, "aram", tf, "all", false)
	if err != nil {
		return nil, err
	}
	augCat, _ := s.GetMayhemAugmentsCatalog(ctx, false)

	// Count S/OP augment synergies per champion from Mayhem catalog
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
			// Blend baseline ARAM win rate with Mayhem augment ceiling
			bonus := (avgPerf - 60.0) * 0.08
			cp.WinRate = roundPct(math.Max(43.5, math.Min(64.5, it.WinRate+bonus)))
		}
		items = append(items, cp)
	}

	sort.Slice(items, func(i, j int) bool {
		if items[i].WinRate != items[j].WinRate {
			return items[i].WinRate > items[j].WinRate
		}
		return items[i].PickRate > items[j].PickRate
	})
	n := len(items)
	for rk := range items {
		items[rk].Rank = rk + 1
		pct := float64(rk) / float64(maxInt(n, 1))
		tr := 3
		switch {
		case pct < 0.05:
			tr = 0
		case pct < 0.22:
			tr = 1
		case pct < 0.48:
			tr = 2
		case pct < 0.74:
			tr = 3
		case pct < 0.90:
			tr = 4
		default:
			tr = 5
		}
		items[rk].Tier = tr
		items[rk].TierLabel = FormatTierBadge(tr)
	}

	out := sanitizeTierListResponse(&TierListResponse{
		Region:     reg,
		RegionZh:   TranslateRegion(reg),
		Mode:       "aram_mayhem",
		ModeZh:     TranslateMode("aram_mayhem"),
		TierFilter: tf,
		TierZh:     TranslateTierFilter(tf),
		Position:   "all",
		Patch:      baseARAM.Patch,
		UpdatedAt:  time.Now().Format(time.RFC3339),
		DataSource: "OP.GG ARAM Mayhem + Kiwi Augments Analytics",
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
	base, err := s.buildChampionDetail(ctx, cat, ch, srcReg, "aram", tf, "none", fmt.Sprintf("champions/%s_%s_aram_%s_none.json", ch.Slug, srcReg, tf))
	if err != nil {
		return nil, err
	}
	cp := *base
	cp.Region = reg
	cp.RegionZh = TranslateRegion(reg)
	cp.Mode = "aram_mayhem"
	cp.ModeZh = TranslateMode("aram_mayhem")
	cp.PositionZh = TranslateMode("aram_mayhem")

	// Enrich Mayhem Augment Pool with rarity, localized descriptions, and icons from Kiwi/OPGG catalog
	augCat, _ := s.GetMayhemAugmentsCatalog(ctx, false)
	metaByID := map[int]MayhemAugmentCatalogItem{}
	if augCat != nil {
		for _, item := range augCat.Items {
			metaByID[item.ID] = item
		}
	}
	augments := s.fetchAramAugmentsMCP(ctx, ch.ChampionID)
	for i := range augments {
		if m, ok := metaByID[augments[i].ID]; ok {
			if m.Rarity > 0 {
				augments[i].Rarity = m.Rarity
				augments[i].RarityLabel = m.RarityLabel
			}
			if augments[i].IconURL == "" {
				augments[i].IconURL = m.IconURL
			}
			if m.Description != "" && strings.Contains(augments[i].Description, "?") {
				augments[i].Description = m.Description
			}
		}
		if augments[i].RarityLabel == "" {
			augments[i].RarityLabel = FormatTierBadge(augments[i].Tier)
		}
		augments[i].TierLabel = FormatTierBadge(augments[i].Tier)
		if augments[i].WinRate == 0 {
			augments[i].WinRate = estimateMayhemWinRate(augments[i].Performance, augments[i].Tier)
		}
	}
	// Supplement with global Mayhem catalog champion fits if MCP returned fewer items
	if augCat != nil {
		seen := map[int]bool{}
		for _, a := range augments {
			seen[a.ID] = true
		}
		for _, item := range augCat.Items {
			if seen[item.ID] {
				continue
			}
			for _, cf := range item.Champions {
				if cf.ChampionID == ch.ChampionID {
					augments = append(augments, AugmentEntry{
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
					})
					break
				}
			}
		}
	}
	sort.Slice(augments, func(i, j int) bool {
		if augments[i].Performance != augments[j].Performance {
			return augments[i].Performance > augments[j].Performance
		}
		return augments[i].Rarity > augments[j].Rarity
	})
	cp.Augments = augments

	// Adjust TierLabel from aram_mayhem tierlist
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
