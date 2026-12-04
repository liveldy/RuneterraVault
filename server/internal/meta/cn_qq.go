package meta

import (
	"bytes"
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

type qqChampPosRoot struct {
	List    map[string]map[string]any `json:"list"`
	GameVer string                    `json:"gameVer"`
	Date    string                    `json:"date"`
}

type qqChampDetailList struct {
	ChampionLane  map[string]map[string]any `json:"championLane"`
	ChampionTrend map[string]map[string]any `json:"championTrend"`
	ChampionFight map[string]any            `json:"championFight"`
}

func extractQQJSONObject(raw []byte, dst any) error {
	idx := bytes.IndexByte(raw, '{')
	if idx < 0 {
		return fmt.Errorf("missing JSON object prefix in QQ payload")
	}
	dec := json.NewDecoder(bytes.NewReader(raw[idx:]))
	return dec.Decode(dst)
}

func parseQQAnyJSON(v any) any {
	switch t := v.(type) {
	case string:
		s := strings.TrimSpace(t)
		if s == "" || (!strings.HasPrefix(s, "{") && !strings.HasPrefix(s, "[")) {
			return nil
		}
		var out any
		if json.Unmarshal([]byte(s), &out) == nil {
			return out
		}
		return nil
	default:
		return t
	}
}

func mapQQSortedRecords(v any) []map[string]any {
	parsed := parseQQAnyJSON(v)
	if parsed == nil {
		return nil
	}
	if arr, ok := parsed.([]any); ok {
		out := make([]map[string]any, 0, len(arr))
		for _, item := range arr {
			if m := asMap(item); m != nil {
				out = append(out, m)
			}
		}
		return out
	}
	if obj := asMap(parsed); obj != nil {
		keys := make([]string, 0, len(obj))
		for k := range obj {
			keys = append(keys, k)
		}
		sort.Slice(keys, func(i, j int) bool {
			ai, errI := strconv.Atoi(keys[i])
			aj, errJ := strconv.Atoi(keys[j])
			if errI == nil && errJ == nil {
				return ai < aj
			}
			return keys[i] < keys[j]
		})
		out := make([]map[string]any, 0, len(keys))
		for _, k := range keys {
			if m := asMap(obj[k]); m != nil {
				out = append(out, m)
			}
		}
		return out
	}
	return nil
}

func splitAmpInts(raw string) []int {
	parts := strings.Split(strings.TrimSpace(raw), "&")
	out := make([]int, 0, len(parts))
	for _, p := range parts {
		if id, err := strconv.Atoi(strings.TrimSpace(p)); err == nil && id > 0 {
			out = append(out, id)
		}
	}
	return out
}

func normalizeQQLane(raw string) string {
	switch strings.ToLower(strings.TrimSpace(raw)) {
	case "top":
		return "top"
	case "jungle":
		return "jungle"
	case "mid":
		return "mid"
	case "bottom", "bot", "adc":
		return "adc"
	case "support", "sup":
		return "support"
	default:
		return normalizePosition(raw)
	}
}

func toQQLaneKey(pos string) string {
	if normalizePosition(pos) == "adc" {
		return "bottom"
	}
	return normalizePosition(pos)
}

func (s *Service) fetchQQChampionDetail(ctx context.Context, champID int) (*qqChampDetailList, error) {
	cacheRel := fmt.Sprintf("qq/champ_%d.json", champID)
	var cached qqChampDetailList
	if s.readDiskJSON(cacheRel, metaDetailTTL, &cached) && len(cached.ChampionLane) > 0 {
		return &cached, nil
	}

	base := strings.TrimRight(s.cfg.TencentGuidesBaseURL, "/")
	reqURL := fmt.Sprintf("%s/champDetail/champDetail_%d.js", base, champID)
	raw, err := s.simpleGET(ctx, reqURL)
	if err != nil {
		if s.readDiskJSON(cacheRel, 7*24*time.Hour, &cached) && len(cached.ChampionLane) > 0 {
			return &cached, nil
		}
		return nil, err
	}

	var envelope struct {
		Status string            `json:"status"`
		List   qqChampDetailList `json:"list"`
	}
	if err := extractQQJSONObject(raw, &envelope); err != nil {
		return nil, fmt.Errorf("decode QQ champDetail %d: %w", champID, err)
	}
	_ = s.writeDiskJSON(cacheRel, &envelope.List)
	return &envelope.List, nil
}

func (s *Service) fetchQQPositionsIndex(ctx context.Context) (*qqChampPosRoot, error) {
	cacheRel := "qq/positions.json"
	var cached qqChampPosRoot
	if s.readDiskJSON(cacheRel, metaSnapshotTTL, &cached) && len(cached.List) > 0 {
		return &cached, nil
	}
	base := strings.TrimRight(s.cfg.TencentGuidesBaseURL, "/")
	raw, err := s.simpleGET(ctx, base+"/guideschampion_position.js")
	if err != nil {
		if s.readDiskJSON(cacheRel, 30*24*time.Hour, &cached) && len(cached.List) > 0 {
			return &cached, nil
		}
		return nil, err
	}
	var posRoot qqChampPosRoot
	if err := extractQQJSONObject(raw, &posRoot); err != nil {
		return nil, err
	}
	_ = s.writeDiskJSON(cacheRel, &posRoot)
	return &posRoot, nil
}

func assignQuartileTiers(items []TierListEntry) {
	byPos := map[string][]int{}
	for idx, it := range items {
		byPos[it.Position] = append(byPos[it.Position], idx)
	}
	for _, idxs := range byPos {
		sort.Slice(idxs, func(i, j int) bool {
			a, b := items[idxs[i]], items[idxs[j]]
			sa := a.WinRate*1.6 + math.Min(a.PickRate*0.65, 12.0)
			sb := b.WinRate*1.6 + math.Min(b.PickRate*0.65, 12.0)
			if math.Abs(sa-sb) > 0.01 {
				return sa > sb
			}
			return a.Play > b.Play
		})
		n := len(idxs)
		for rk, idx := range idxs {
			items[idx].Rank = rk + 1
			pct := float64(rk) / float64(maxInt(n, 1))
			tier := 3
			switch {
			case pct < 0.05 || (rk == 0 && n > 1):
				tier = 0
			case pct < 0.22:
				tier = 1
			case pct < 0.48:
				tier = 2
			case pct < 0.74:
				tier = 3
			case pct < 0.90:
				tier = 4
			default:
				tier = 5
			}
			items[idx].Tier = tier
			items[idx].TierLabel = FormatTierBadge(tier)
		}
	}
}

func maxInt(a, b int) int {
	if a > b {
		return a
	}
	return b
}

// fetchCNTierList aggregates Tencent LoL 101 official CN server tier list across champions & positions.
func (s *Service) fetchCNTierList(ctx context.Context, md, tf, cacheKey string) (*TierListResponse, error) {
	if md != "ranked" {
		// Non-summoner's rift CN modes share patch balance with global/KR analytics while labeling CN server
		fallbackReg := "kr"
		fallback, err := s.fetchTierList(ctx, fallbackReg, md, tf, fmt.Sprintf("tierlists/kr_%s_%s.json", md, tf))
		if err != nil {
			return nil, err
		}
		cp := *fallback
		cp.Region = "cn"
		cp.RegionZh = TranslateRegion("cn")
		cp.DataSource = "Tencent 101 + OP.GG " + TranslateMode(md)
		_ = s.writeDiskJSON(cacheKey, &cp)
		return sanitizeTierListResponse(&cp), nil
	}

	cat, err := s.ensureStaticCatalog(ctx)
	if err != nil {
		return nil, err
	}
	posIdx, _ := s.fetchQQPositionsIndex(ctx)

	type jobResult struct {
		ch     *ChampionEncyclopedia
		detail *qqChampDetailList
	}
	var ids []int
	for id := range cat.ByID {
		if posIdx != nil && len(posIdx.List) > 0 {
			if _, ok := posIdx.List[strconv.Itoa(id)]; !ok {
				continue
			}
		}
		ids = append(ids, id)
	}
	if len(ids) == 0 {
		for id := range cat.ByID {
			ids = append(ids, id)
		}
	}
	sort.Ints(ids)

	results := make([]*jobResult, len(ids))
	chIdx := make(chan int, len(ids))
	for i := range ids {
		chIdx <- i
	}
	close(chIdx)

	workers := 10
	if len(ids) < workers {
		workers = len(ids)
	}
	if workers < 1 {
		workers = 1
	}
	var wg sync.WaitGroup
	wg.Add(workers)
	for w := 0; w < workers; w++ {
		go func() {
			defer wg.Done()
			for i := range chIdx {
				if ctx.Err() != nil {
					return
				}
				cid := ids[i]
				tCtx, cancel := context.WithTimeout(ctx, 8*time.Second)
				det, dErr := s.fetchQQChampionDetail(tCtx, cid)
				cancel()
				if dErr == nil && det != nil && len(det.ChampionLane) > 0 {
					results[i] = &jobResult{ch: cat.ByID[cid], detail: det}
				}
			}
		}()
	}
	wg.Wait()

	items := make([]TierListEntry, 0, len(ids)*2)
	for _, r := range results {
		if r == nil || r.ch == nil || r.detail == nil {
			continue
		}
		ch := r.ch
		var posMinis []ChampionPositionMini
		for laneKey, lm := range r.detail.ChampionLane {
			posKey := normalizeQQLane(laneKey)
			if posKey == "all" {
				continue
			}
			wr := roundPct(asFloat(lm["lanewinrate"]) / 100.0)
			pr := roundPct(asFloat(lm["lanshowrate"]) / 100.0)
			rr := roundPct(asFloat(lm["lanrate"]) / 100.0)
			kda := round2(asFloat(lm["kda"]) / 100.0)
			play := asInt(lm["igamecnt"])
			if play <= 0 {
				continue
			}
			posMinis = append(posMinis, ChampionPositionMini{
				Position:   posKey,
				PositionZh: TranslatePosition(posKey),
				WinRate:    wr,
				PickRate:   pr,
				RoleRate:   rr,
				KDA:        kda,
				Play:       play,
			})
		}
		sort.Slice(posMinis, func(i, j int) bool { return posMinis[i].Play > posMinis[j].Play })

		for _, pm := range posMinis {
			if pm.RoleRate < 5.0 && len(posMinis) > 1 {
				continue
			}
			var counters []CounterMiniRef
			fightRaw := asMap(r.detail.ChampionFight)
			laneKey := toQQLaneKey(pm.Position)
			for _, fItem := range asSlice(fightRaw[laneKey]) {
				fm := asMap(fItem)
				oppID := asInt(fm["championid2"])
				opp := cat.ByID[oppID]
				if opp == nil {
					continue
				}
				fPlay := asInt(fm["igamecnt"])
				if fPlay <= 0 {
					continue
				}
				counters = append(counters, CounterMiniRef{
					ChampionID: opp.ChampionID,
					Key:        opp.Key,
					NameZh:     opp.TitleZh,
					IconURL:    opp.IconURL,
					WinRate:    roundPct(asFloat(fm["winrate"]) / 100.0),
					Play:       fPlay,
				})
				if len(counters) >= 3 {
					break
				}
			}

			items = append(items, TierListEntry{
				ChampionID:   ch.ChampionID,
				Key:          ch.Key,
				Slug:         ch.Slug,
				NameZh:       ch.NameZh,
				TitleZh:      ch.TitleZh,
				DisplayZh:    ch.DisplayZh,
				IconURL:      ch.IconURL,
				Position:     pm.Position,
				PositionZh:   pm.PositionZh,
				AllPositions: posMinis,
				WinRate:      pm.WinRate,
				PickRate:     pm.PickRate,
				KDA:          pm.KDA,
				Play:         pm.Play,
				Counters:     counters,
			})
		}
	}

	assignQuartileTiers(items)
	// Backfill position tiers onto AllPositions
	posTierLookup := map[string]ChampionPositionMini{}
	for _, it := range items {
		posTierLookup[fmt.Sprintf("%d_%s", it.ChampionID, it.Position)] = ChampionPositionMini{
			Tier: it.Tier, TierLabel: it.TierLabel, Rank: it.Rank,
		}
	}
	for i := range items {
		for j := range items[i].AllPositions {
			if lk, ok := posTierLookup[fmt.Sprintf("%d_%s", items[i].ChampionID, items[i].AllPositions[j].Position)]; ok {
				items[i].AllPositions[j].Tier = lk.Tier
				items[i].AllPositions[j].TierLabel = lk.TierLabel
				items[i].AllPositions[j].Rank = lk.Rank
			}
		}
	}

	sort.Slice(items, func(i, j int) bool {
		if items[i].Tier != items[j].Tier {
			return items[i].Tier < items[j].Tier
		}
		if items[i].Rank != items[j].Rank && items[i].Rank > 0 && items[j].Rank > 0 {
			return items[i].Rank < items[j].Rank
		}
		return items[i].WinRate > items[j].WinRate
	})

	patch := cat.Patch
	if posIdx != nil && strings.TrimSpace(posIdx.GameVer) != "" {
		patch = posIdx.GameVer
	}
	out := sanitizeTierListResponse(&TierListResponse{
		Region:     "cn",
		RegionZh:   TranslateRegion("cn"),
		Mode:       "ranked",
		ModeZh:     TranslateMode("ranked"),
		TierFilter: tf,
		TierZh:     TranslateTierFilter(tf),
		Position:   "all",
		Patch:      patch,
		UpdatedAt:  time.Now().Format(time.RFC3339),
		DataSource: "Tencent 101 Official CN Analytics (国服官方攻略统计)",
		Items:      items,
	})
	_ = s.writeDiskJSON(cacheKey, out)
	return out, nil
}

func (s *Service) lookupCNCompareEntry(ctx context.Context, champID int, tf, pos string) *RegionCompareEntry {
	cacheRel := fmt.Sprintf("tierlists/cn_ranked_%s.json", tf)
	var tl TierListResponse
	if s.readDiskJSON(cacheRel, metaSnapshotTTL, &tl) {
		for _, it := range tl.Items {
			if it.ChampionID == champID {
				return &RegionCompareEntry{
					Region:    "cn",
					RegionZh:  TranslateRegion("cn"),
					Position:  it.PositionZh,
					TierLabel: it.TierLabel,
					Rank:      it.Rank,
					WinRate:   it.WinRate,
					PickRate:  it.PickRate,
					BanRate:   it.BanRate,
					KDA:       it.KDA,
					Play:      it.Play,
				}
			}
		}
	}
	qqDet, err := s.fetchQQChampionDetail(ctx, champID)
	if err != nil || qqDet == nil {
		return nil
	}
	var picked map[string]any
	var pickedPos string
	bestPlay := -1
	for laneKey, lm := range qqDet.ChampionLane {
		play := asInt(lm["igamecnt"])
		if play <= 0 {
			continue
		}
		pKey := normalizeQQLane(laneKey)
		if pos != "" && pos != "all" && pKey == pos {
			picked = lm
			pickedPos = pKey
			break
		}
		if play > bestPlay {
			bestPlay = play
			picked = lm
			pickedPos = pKey
		}
	}
	if picked == nil {
		return nil
	}
	wr := roundPct(asFloat(picked["lanewinrate"]) / 100.0)
	tierLabel := "T2"
	if wr >= 52.5 {
		tierLabel = "OP"
	} else if wr >= 51.0 {
		tierLabel = "T1"
	} else if wr < 49.5 {
		tierLabel = "T3"
	}
	return &RegionCompareEntry{
		Region:    "cn",
		RegionZh:  TranslateRegion("cn"),
		Position:  TranslatePosition(pickedPos),
		TierLabel: tierLabel,
		Rank:      1,
		WinRate:   wr,
		PickRate:  roundPct(asFloat(picked["lanshowrate"]) / 100.0),
		KDA:       round2(asFloat(picked["kda"]) / 100.0),
		Play:      asInt(picked["igamecnt"]),
	}
}

func (s *Service) buildCNChampionDetail(ctx context.Context, cat *staticCatalog, ch *ChampionEncyclopedia, md, tf, pos, cacheKey string) (*ChampionAnalyticsResponse, error) {
	if md != "ranked" {
		// For CN ARAM/Arena/URF use global/KR combat pool labeled clearly
		out, err := s.buildChampionDetail(ctx, cat, ch, "kr", md, tf, pos, fmt.Sprintf("champions/%s_kr_%s_%s_%s.json", ch.Slug, md, tf, pos))
		if err != nil {
			return nil, err
		}
		cp := *out
		cp.Region = "cn"
		cp.RegionZh = TranslateRegion("cn")
		return sanitizeChampionAnalytics(&cp), nil
	}

	qqDet, err := s.fetchQQChampionDetail(ctx, ch.ChampionID)
	if err != nil {
		return nil, err
	}
	ddVer := cat.Patch + ".1"

	var positions []ChampionPositionMini
	var pickedLane string
	var pickedMap map[string]any
	bestPlay := -1
	for laneKey, lm := range qqDet.ChampionLane {
		pKey := normalizeQQLane(laneKey)
		play := asInt(lm["igamecnt"])
		if play <= 0 {
			continue
		}
		pm := ChampionPositionMini{
			Position:   pKey,
			PositionZh: TranslatePosition(pKey),
			WinRate:    roundPct(asFloat(lm["lanewinrate"]) / 100.0),
			PickRate:   roundPct(asFloat(lm["lanshowrate"]) / 100.0),
			RoleRate:   roundPct(asFloat(lm["lanrate"]) / 100.0),
			KDA:        round2(asFloat(lm["kda"]) / 100.0),
			Play:       play,
		}
		positions = append(positions, pm)
		if pKey == pos {
			pickedLane = laneKey
			pickedMap = lm
		}
		if play > bestPlay {
			bestPlay = play
			if pickedMap == nil {
				pickedLane = laneKey
				pickedMap = lm
			}
		}
	}
	sort.Slice(positions, func(i, j int) bool { return positions[i].Play > positions[j].Play })
	if pickedMap == nil && len(positions) > 0 {
		pos = positions[0].Position
		pickedLane = toQQLaneKey(pos)
		pickedMap = qqDet.ChampionLane[pickedLane]
	} else if pickedLane != "" {
		pos = normalizeQQLane(pickedLane)
	}

	out := &ChampionAnalyticsResponse{
		Encyclopedia: *ch,
		Region:       "cn",
		RegionZh:     TranslateRegion("cn"),
		Mode:         "ranked",
		ModeZh:       TranslateMode("ranked"),
		TierFilter:   tf,
		TierZh:       TranslateTierFilter(tf),
		Position:     pos,
		PositionZh:   TranslatePosition(pos),
		Patch:        cat.Patch,
		Positions:    positions,
		UpdatedAt:    time.Now().Format(time.RFC3339),
	}

	if pickedMap != nil {
		out.WinRate = roundPct(asFloat(pickedMap["lanewinrate"]) / 100.0)
		out.PickRate = roundPct(asFloat(pickedMap["lanshowrate"]) / 100.0)
		out.KDA = round2(asFloat(pickedMap["kda"]) / 100.0)
		out.Play = asInt(pickedMap["igamecnt"])
		// Determine tier badge cleanly from cached or freshly built CN tier list if available
		if tl, tlErr := s.GetTierList(ctx, "cn", "ranked", tf, pos, false); tlErr == nil && tl != nil {
			for _, it := range tl.Items {
				if it.ChampionID == ch.ChampionID {
					out.TierLabel = it.TierLabel
					out.Rank = it.Rank
					break
				}
			}
		}
		if out.TierLabel == "" {
			if out.WinRate >= 52.5 {
				out.TierLabel = "OP"
			} else if out.WinRate >= 51.0 {
				out.TierLabel = "T1"
			} else if out.WinRate >= 49.5 {
				out.TierLabel = "T2"
			} else {
				out.TierLabel = "T3"
			}
		}

		mapBuild := func(rawField, idField string, limit int, isSpells bool) []BuildOption {
			recs := mapQQSortedRecords(pickedMap[rawField])
			opts := make([]BuildOption, 0, min(len(recs), limit))
			for _, rec := range recs {
				ids := splitAmpInts(asString(rec[idField]))
				if len(ids) == 0 {
					continue
				}
				refs := make([]EntityIconRef, 0, len(ids))
				for _, id := range ids {
					if isSpells {
						refs = append(refs, cat.lookupSpell(ddVer, id))
					} else {
						refs = append(refs, cat.lookupItem(ddVer, id))
					}
				}
				opts = append(opts, BuildOption{
					Items:    refs,
					Play:     asInt(rec["igamecnt"]),
					Win:      asInt(rec["wincnt"]),
					WinRate:  roundPct(asFloat(rec["winrate"]) / 100.0),
					PickRate: roundPct(asFloat(rec["showrate"]) / 100.0),
				})
				if limit > 0 && len(opts) >= limit {
					break
				}
			}
			return opts
		}
		out.StarterItems = mapBuild("itemoutjson", "itemid", 4, false)
		out.Boots = mapBuild("shoesjson", "itemid", 4, false)
		out.CoreItems = mapBuild("core3itemjson", "itemid", 6, false)
		out.SummonerSpells = mapBuild("spellidjson", "spellid", 4, true)

		seenLast := map[int]bool{}
		for _, rec := range mapQQSortedRecords(pickedMap["hold3"]) {
			for _, id := range splitAmpInts(asString(rec["itemid"])) {
				if seenLast[id] {
					continue
				}
				seenLast[id] = true
				out.LastItems = append(out.LastItems, cat.lookupItem(ddVer, id))
				if len(out.LastItems) >= 12 {
					break
				}
			}
			if len(out.LastItems) >= 12 {
				break
			}
		}

		// Runes from perkdetail
		if perkObj := asMap(parseQQAnyJSON(pickedMap["perkdetail"])); perkObj != nil {
			type rawPerk struct {
				ids  []int
				play int
				win  int
				wr   float64
				pr   float64
			}
			var allPerks []rawPerk
			for _, subVal := range perkObj {
				for _, rec := range mapQQSortedRecords(subVal) {
					pids := splitAmpInts(asString(rec["perk"]))
					if len(pids) >= 6 {
						allPerks = append(allPerks, rawPerk{
							ids:  pids,
							play: asInt(rec["igamecnt"]),
							win:  asInt(rec["wincnt"]),
							wr:   roundPct(asFloat(rec["winrate"]) / 100.0),
							pr:   roundPct(asFloat(rec["showrate"]) / 100.0),
						})
					}
				}
			}
			sort.Slice(allPerks, func(i, j int) bool { return allPerks[i].play > allPerks[j].play })
			for _, rp := range allPerks {
				prim := make([]RuneNodeRef, 0, 4)
				for _, id := range rp.ids[:4] {
					prim = append(prim, cat.lookupRune(ddVer, id))
				}
				secEnd := 6
				if secEnd > len(rp.ids) {
					secEnd = len(rp.ids)
				}
				sec := make([]RuneNodeRef, 0, 2)
				for _, id := range rp.ids[4:secEnd] {
					sec = append(sec, cat.lookupRune(ddVer, id))
				}
				var shards []RuneNodeRef
				if len(rp.ids) > 6 {
					for _, id := range rp.ids[6:] {
						shards = append(shards, cat.lookupRune(ddVer, id))
					}
				}
				pStyleID := cat.RuneTreeByRuneID[rp.ids[0]]
				if pStyleID == 0 {
					pStyleID = (rp.ids[0] / 100) * 100
				}
				sStyleID := 0
				if len(rp.ids) > 4 {
					sStyleID = cat.RuneTreeByRuneID[rp.ids[4]]
					if sStyleID == 0 {
						sStyleID = (rp.ids[4] / 100) * 100
					}
				}
				out.Runes = append(out.Runes, RunePageOption{
					PrimaryStyle:   cat.lookupRune(ddVer, pStyleID),
					PrimaryRunes:   prim,
					SecondaryStyle: cat.lookupRune(ddVer, sStyleID),
					SecondaryRunes: sec,
					StatShards:     shards,
					Play:           rp.play,
					Win:            rp.win,
					WinRate:        rp.wr,
					PickRate:       rp.pr,
				})
				if len(out.Runes) >= 4 {
					break
				}
			}
		}

		// Skills from skilljson
		numToKey := map[string]string{"1": "Q", "2": "W", "3": "E", "4": "R"}
		for _, rec := range mapQQSortedRecords(pickedMap["skilljson"]) {
			var mastery []string
			for _, num := range strings.Split(asString(rec["qwe"]), "&") {
				if k, ok := numToKey[strings.TrimSpace(num)]; ok {
					mastery = append(mastery, k)
				}
			}
			priorityText := strings.Join(mastery, " > ")
			for _, sub := range mapQQSortedRecords(rec["sks"]) {
				var order []string
				for _, num := range strings.Split(asString(sub["sk"]), "&") {
					if k, ok := numToKey[strings.TrimSpace(num)]; ok {
						order = append(order, k)
					}
				}
				if len(order) == 0 {
					continue
				}
				play := asInt(sub["sk_s"])
				wr := roundPct(asFloat(sub["sk_w"]) / 100.0)
				out.Skills = append(out.Skills, SkillBuildOption{
					PriorityText: priorityText,
					MasteryOrder: mastery,
					Order:        order,
					Play:         play,
					Win:          int(float64(play) * wr / 100.0),
					WinRate:      wr,
					PickRate:     roundPct(asFloat(rec["qwe_s"]) / 100.0),
				})
				if len(out.Skills) >= 3 {
					break
				}
			}
			if len(out.Skills) >= 3 {
				break
			}
		}
	}

	// Matchups (championFight)
	laneKey := toQQLaneKey(out.Position)
	if fightMap := asMap(qqDet.ChampionFight); fightMap != nil {
		var mus []MatchupEntry
		for _, fItem := range asSlice(fightMap[laneKey]) {
			fm := asMap(fItem)
			opp := cat.ByID[asInt(fm["championid2"])]
			if opp == nil {
				continue
			}
			play := asInt(fm["igamecnt"])
			win := asInt(fm["iwincnt"])
			wr := roundPct(asFloat(fm["winrate"]) / 100.0)
			mus = append(mus, MatchupEntry{
				OpponentID:      opp.ChampionID,
				OpponentKey:     opp.Key,
				OpponentNameZh:  opp.DisplayZh,
				OpponentIconURL: opp.IconURL,
				Play:            play,
				Win:             win,
				WinRate:         wr,
				OpponentWinRate: roundPct(100.0 - wr),
				Delta:           round2(wr - 50.0),
			})
		}
		easy := append([]MatchupEntry(nil), mus...)
		sort.Slice(easy, func(i, j int) bool { return easy[i].WinRate > easy[j].WinRate })
		if len(easy) > 10 {
			easy = easy[:10]
		}
		hard := append([]MatchupEntry(nil), mus...)
		sort.Slice(hard, func(i, j int) bool { return hard[i].WinRate < hard[j].WinRate })
		if len(hard) > 10 {
			hard = hard[:10]
		}
		out.CountersEasy = easy
		out.CountersHard = hard
	}

	// Game length curves (championTrend)
	if tm, ok := qqDet.ChampionTrend[laneKey]; ok && tm != nil {
		if ptMap := asMap(parseQQAnyJSON(tm["playtime_json"])); ptMap != nil {
			marks := map[string]int{"1": 0, "2": 25, "3": 30, "4": 35}
			for _, k := range []string{"1", "2", "3", "4"} {
				raw := asString(ptMap[k])
				parts := strings.Split(raw, "|")
				if len(parts) >= 3 {
					wr, _ := strconv.ParseFloat(parts[2], 64)
					mark := marks[k]
					out.GameLengths = append(out.GameLengths, GameLengthPoint{
						BucketLabel: FormatGameLengthBucket(mark),
						MinuteMark:  mark,
						WinRate:     roundPct(wr / 100.0),
						AverageRate: 50.0,
					})
				}
			}
		}
	}

	var wg sync.WaitGroup
	wg.Add(2)
	go func() {
		defer wg.Done()
		out.RegionComparisons = s.buildRegionComparison(ctx, ch.ChampionID, "ranked", tf, out.Position)
	}()
	go func() {
		defer wg.Done()
		out.Synergies = s.fetchSynergiesMCP(ctx, cat, ch, out.Position)
		out.Skins = s.fetchSkinsMCP(ctx, ch)
		out.Leaderboard, _ = s.GetChampionLeaderboard(ctx, "kr", ch.Key)
	}()
	wg.Wait()

	out = sanitizeChampionAnalytics(out)
	_ = s.writeDiskJSON(cacheKey, out)
	return out, nil
}
