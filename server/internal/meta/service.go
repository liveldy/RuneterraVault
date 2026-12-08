package meta

import (
	"context"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"math"
	"net/http"
	"net/url"
	"os"
	"path/filepath"
	"sort"
	"strconv"
	"strings"
	"sync"
	"sync/atomic"
	"time"
)

const (
	metaSnapshotTTL    = 12 * time.Hour
	mayhemSnapshotTTL  = 4 * time.Hour
	metaDetailTTL      = 6 * time.Hour
	metaSummonerTTL    = 15 * time.Minute
	metaLeaderboardTTL = 12 * time.Hour
	metaImgCacheTTL    = 30 * 24 * time.Hour
)

type flightCall struct {
	wg  sync.WaitGroup
	val any
	err error
}

// Service aggregates OP.GG live tier lists, builds, matchups, summoner match histories,
// and Riot Data Dragon zh_CN hero encyclopedias behind a fast snapshot-cached Go API.
type Service struct {
	cfg        Config
	httpClient *http.Client
	mcp        *mcpClient

	memMu      sync.RWMutex
	static     *staticCatalog
	flightMu   sync.Mutex
	flights    map[string]*flightCall
	warmBusy   atomic.Bool
}

// New constructs a new meta analytics service.
func New(cfg Config) (*Service, error) {
	if strings.TrimSpace(cfg.DataDragonBaseURL) == "" {
		cfg.DataDragonBaseURL = defaultDDragonBase
	}
	if strings.TrimSpace(cfg.OpggAPIBaseURL) == "" {
		cfg.OpggAPIBaseURL = defaultOpggAPIBase
	}
	if strings.TrimSpace(cfg.OpggMCPURL) == "" {
		cfg.OpggMCPURL = defaultOpggMCPURL
	}
	if strings.TrimSpace(cfg.OpggWebBaseURL) == "" {
		cfg.OpggWebBaseURL = defaultOpggWebBase
	}
	isLocalMock := strings.Contains(cfg.OpggAPIBaseURL, "127.0.0.1") || strings.Contains(cfg.OpggAPIBaseURL, "localhost")
	if strings.TrimSpace(cfg.TencentGuidesBaseURL) == "" {
		cfg.TencentGuidesBaseURL = defaultTencentGuidesBase
	}
	if strings.TrimSpace(cfg.TencentKiwiURL) == "" {
		cfg.TencentKiwiURL = defaultTencentKiwiURL
	}
	if strings.TrimSpace(cfg.HextechMayhemURL) == "" && !isLocalMock {
		cfg.HextechMayhemURL = defaultHextechMayhemURL
	}
	if strings.TrimSpace(cfg.BlitzAPIBaseURL) == "" && !isLocalMock {
		cfg.BlitzAPIBaseURL = defaultBlitzAPIBase
	}
	if strings.TrimSpace(cfg.MetaTFTCompsURL) == "" {
		cfg.MetaTFTCompsURL = defaultMetaTFTCompsURL
	}
	if cfg.CacheDir != "" {
		for _, sub := range []string{"", "tierlists", "champions", "images", "qq", "mayhem", "tft"} {
			if err := os.MkdirAll(filepath.Join(cfg.CacheDir, sub), 0o700); err != nil {
				return nil, fmt.Errorf("create meta cache dir: %w", err)
			}
		}
	}
	hc := &http.Client{Timeout: 25 * time.Second}
	return &Service{
		cfg:        cfg,
		httpClient: hc,
		mcp:        newMCPClient(cfg.OpggMCPURL, hc),
		flights:    make(map[string]*flightCall),
	}, nil
}

// StartSnapshotDaemon pre-warms bootstrap & flagship server tier lists at boot and every 12h.
func (s *Service) StartSnapshotDaemon(ctx context.Context) {
	if strings.Contains(s.cfg.OpggAPIBaseURL, "127.0.0.1") || strings.Contains(s.cfg.OpggAPIBaseURL, "localhost") {
		return
	}
	go func() {
		select {
		case <-ctx.Done():
			return
		case <-time.After(4 * time.Second):
		}
		s.WarmSnapshots(ctx)

		tick := time.NewTicker(12 * time.Hour)
		defer tick.Stop()
		for {
			select {
			case <-ctx.Done():
				return
			case <-tick.C:
				s.WarmSnapshots(ctx)
			}
		}
	}()
}

// WarmSnapshots warms static catalog + flagship region/mode tier lists cleanly in background.
func (s *Service) WarmSnapshots(ctx context.Context) {
	if !s.warmBusy.CompareAndSwap(false, true) {
		return
	}
	defer s.warmBusy.Store(false)

	bCtx, cancel := context.WithTimeout(ctx, 2*time.Minute)
	_, _ = s.GetBootstrap(bCtx, false)
	cancel()

	pairs := [][3]string{
		{"kr", "ranked", "emerald_plus"},
		{"global", "ranked", "emerald_plus"},
		{"cn", "ranked", "emerald_plus"},
		{"tw", "ranked", "emerald_plus"},
		{"na", "ranked", "emerald_plus"},
		{"euw", "ranked", "emerald_plus"},
		{"kr", "aram", "emerald_plus"},
		{"kr", "aram_mayhem", "emerald_plus"},
		{"kr", "arena", "emerald_plus"},
		{"kr", "urf", "emerald_plus"},
	}
	tAugCtx, tAugCancel := context.WithTimeout(ctx, 25*time.Second)
	_, _ = s.GetMayhemAugmentsCatalog(tAugCtx, false)
	tAugCancel()

	tTftCtx, tTftCancel := context.WithTimeout(ctx, 25*time.Second)
	_, _ = s.GetTFTBootstrap(tTftCtx, false)
	tTftCancel()
	for _, p := range pairs {
		if ctx.Err() != nil {
			return
		}
		tCtx, tCancel := context.WithTimeout(ctx, 30*time.Second)
		_, _ = s.GetTierList(tCtx, p[0], p[1], p[2], "all", false)
		tCancel()
		select {
		case <-ctx.Done():
			return
		case <-time.After(200 * time.Millisecond):
		}
	}
}

func (s *Service) doFlight(key string, fn func() (any, error)) (any, error) {
	s.flightMu.Lock()
	if c, ok := s.flights[key]; ok {
		s.flightMu.Unlock()
		c.wg.Wait()
		return c.val, c.err
	}
	c := &flightCall{}
	c.wg.Add(1)
	s.flights[key] = c
	s.flightMu.Unlock()

	c.val, c.err = fn()
	c.wg.Done()

	s.flightMu.Lock()
	delete(s.flights, key)
	s.flightMu.Unlock()
	return c.val, c.err
}

// GetBootstrap returns static catalog metadata, filter facets, and initial snapshots for app startup preload.
func (s *Service) GetBootstrap(ctx context.Context, forceRefresh bool) (*BootstrapResponse, error) {
	if !forceRefresh {
		var cached BootstrapResponse
		if s.readDiskJSON("bootstrap.json", metaSnapshotTTL, &cached) && len(cached.Champions) > 50 {
			return &cached, nil
		}
		var stale BootstrapResponse
		if s.readDiskJSON("bootstrap.json", 365*24*time.Hour, &stale) && len(stale.Champions) > 50 {
			go s.WarmSnapshots(context.Background())
			return &stale, nil
		}
	}

	cat, err := s.ensureStaticCatalog(ctx)
	if err != nil {
		return nil, err
	}

	// Query KR + Global + ARAM + Arena concurrently for fast initial load
	var wg sync.WaitGroup
	var krTier, globalTier, aramTier, arenaTier *TierListResponse
	wg.Add(4)
	go func() { defer wg.Done(); krTier, _ = s.GetTierList(ctx, "kr", "ranked", "emerald_plus", "all", forceRefresh) }()
	go func() { defer wg.Done(); globalTier, _ = s.GetTierList(ctx, "global", "ranked", "emerald_plus", "all", forceRefresh) }()
	go func() { defer wg.Done(); aramTier, _ = s.GetTierList(ctx, "kr", "aram", "emerald_plus", "all", forceRefresh) }()
	go func() { defer wg.Done(); arenaTier, _ = s.GetTierList(ctx, "kr", "arena", "emerald_plus", "all", forceRefresh) }()
	wg.Wait()

	// Record dominant position onto static catalog entries
	defaultPos := map[int]string{}
	src := krTier
	if src == nil || len(src.Items) == 0 {
		src = globalTier
	}
	if src != nil {
		for _, item := range src.Items {
			if _, exists := defaultPos[item.ChampionID]; !exists && item.Position != "" && item.Position != "all" {
				defaultPos[item.ChampionID] = item.Position
			}
		}
	}
	champsCopy := make([]ChampionCatalogEntry, len(cat.Ordered))
	copy(champsCopy, cat.Ordered)
	for i := range champsCopy {
		if pos, ok := defaultPos[champsCopy[i].ChampionID]; ok {
			champsCopy[i].DefaultLane = pos
		}
	}

	defTier := globalTier
	if defTier == nil {
		defTier = krTier
	}
	out := &BootstrapResponse{
		Patch:         cat.Patch,
		DataDragonVer: cat.Patch + ".1",
		UpdatedAt:     time.Now().Format(time.RFC3339),
		DataSource:    "OP.GG Live Analytics + Riot Data Dragon zh_CN",
		Regions:       SupportedRegions,
		Modes:         SupportedModes,
		Tiers:         SupportedTiers,
		Positions:     SupportedPositions,
		Champions:     champsCopy,
		DefaultTier:   defTier,
		KoreaTier:     krTier,
		AramTier:      aramTier,
		ArenaTier:     arenaTier,
	}
	_ = s.writeDiskJSON("bootstrap.json", out)
	return out, nil
}

// GetTierList retrieves cached or live OP.GG champion statistics for a given region, mode, tier, and position.
func (s *Service) GetTierList(ctx context.Context, region, mode, tierFilter, position string, forceRefresh bool) (*TierListResponse, error) {
	reg := normalizeRegion(region)
	md := normalizeMode(mode)
	tf := normalizeTierFilter(tierFilter)
	posFilter := normalizePosition(position)

	cacheKey := fmt.Sprintf("tierlists/%s_%s_%s.json", reg, md, tf)
	ttl := metaSnapshotTTL
	if md == "aram_mayhem" {
		cacheKey = fmt.Sprintf("tierlists/%s_%s_%s_v2.json", reg, md, tf)
		ttl = mayhemSnapshotTTL
	}
	var baseResp *TierListResponse
	if !forceRefresh {
		var disk TierListResponse
		if s.readDiskJSON(cacheKey, ttl, &disk) && len(disk.Items) > 0 {
			baseResp = sanitizeTierListResponse(&disk)
		}
	}
	if baseResp == nil {
		res, err := s.doFlight("tl:"+cacheKey, func() (any, error) {
			return s.fetchTierList(ctx, reg, md, tf, cacheKey)
		})
		if err != nil {
			var stale TierListResponse
			if s.readDiskJSON(cacheKey, 365*24*time.Hour, &stale) && len(stale.Items) > 0 {
				baseResp = sanitizeTierListResponse(&stale)
			} else {
				return nil, err
			}
		} else {
			baseResp = sanitizeTierListResponse(res.(*TierListResponse))
		}
	}

	if posFilter == "all" || md != "ranked" {
		return baseResp, nil
	}
	filtered := make([]TierListEntry, 0, 64)
	for _, it := range baseResp.Items {
		if strings.EqualFold(it.Position, posFilter) {
			filtered = append(filtered, it)
		}
	}
	cp := *baseResp
	cp.Position = posFilter
	cp.Items = filtered
	return &cp, nil
}

type opggRawTierList struct {
	Data []opggChampionRaw `json:"data"`
}

type opggChampionRaw struct {
	ID           int                `json:"id"`
	IsRotation   bool               `json:"is_rotation"`
	IsRip        bool               `json:"is_rip"`
	AverageStats *opggStatsRaw      `json:"average_stats"`
	Positions    []opggPositionRaw  `json:"positions"`
	Roles        []opggRoleRaw      `json:"roles"`
}

type opggStatsRaw struct {
	Play        int           `json:"play"`
	Win         int           `json:"win"`
	TotalPlace  int           `json:"total_place"`
	FirstPlace  int           `json:"first_place"`
	Kills       float64       `json:"kills"`
	Assists     float64       `json:"assists"`
	Deaths      float64       `json:"deaths"`
	WinRate     float64       `json:"win_rate"`
	PickRate    float64       `json:"pick_rate"`
	BanRate     *float64      `json:"ban_rate"`
	RoleRate    float64       `json:"role_rate"`
	KDA         float64       `json:"kda"`
	Tier        int           `json:"tier"`
	Rank        int           `json:"rank"`
	TierData    *opggTierMeta `json:"tier_data"`
}

type opggTierMeta struct {
	Tier          int `json:"tier"`
	Rank          int `json:"rank"`
	RankPrev      int `json:"rank_prev"`
	RankPrevPatch int `json:"rank_prev_patch"`
}

type opggPositionRaw struct {
	Name     string           `json:"name"`
	Stats    opggStatsRaw     `json:"stats"`
	Counters []opggCounterRaw `json:"counters"`
}

type opggRoleRaw struct {
	Name  string       `json:"name"`
	Stats opggStatsRaw `json:"stats"`
}

type opggCounterRaw struct {
	ChampionID int `json:"champion_id"`
	Play       int `json:"play"`
	Win        int `json:"win"`
}

func (s *Service) fetchTierList(ctx context.Context, reg, md, tf, cacheKey string) (*TierListResponse, error) {
	if md == "aram_mayhem" {
		return s.fetchMayhemTierList(ctx, reg, tf, cacheKey)
	}
	if reg == "cn" {
		return s.fetchCNTierList(ctx, md, tf, cacheKey)
	}
	cat, err := s.ensureStaticCatalog(ctx)
	if err != nil {
		return nil, err
	}

	apiBase := strings.TrimRight(s.cfg.OpggAPIBaseURL, "/")
	reqURL := fmt.Sprintf("%s/%s/champions/%s", apiBase, reg, md)
	if md == "ranked" && tf != "" {
		reqURL += "?tier=" + url.QueryEscape(tf)
	}
	rawBytes, err := s.opggGET(ctx, reqURL)
	if err != nil {
		// Global endpoint occasionally times out on exotic tier params; retry default ranked
		if reg == "global" && md == "ranked" && tf != "" {
			rawBytes, err = s.opggGET(ctx, fmt.Sprintf("%s/global/champions/ranked", apiBase))
		}
		if err != nil {
			return nil, err
		}
	}

	var parsed opggRawTierList
	if err := json.Unmarshal(rawBytes, &parsed); err != nil {
		return nil, fmt.Errorf("decode tierlist json: %w", err)
	}

	items := make([]TierListEntry, 0, len(parsed.Data)*2)
	for _, raw := range parsed.Data {
		ch := cat.ByID[raw.ID]
		if ch == nil {
			continue
		}

		// Build all positions summary for cross-navigation
		var posMinis []ChampionPositionMini
		for _, p := range raw.Positions {
			posKey := normalizePosition(p.Name)
			if posKey == "all" {
				continue
			}
			td := p.Stats.TierData
			tr := p.Stats.Tier
			rk := p.Stats.Rank
			if td != nil {
				if td.Tier > 0 || p.Stats.Tier == 0 {
					tr = td.Tier
				}
				if td.Rank > 0 {
					rk = td.Rank
				}
			}
			br := 0.0
			if p.Stats.BanRate != nil {
				br = roundPct(*p.Stats.BanRate * 100)
			}
			posMinis = append(posMinis, ChampionPositionMini{
				Position:   posKey,
				PositionZh: TranslatePosition(posKey),
				WinRate:    roundPct(p.Stats.WinRate * 100),
				PickRate:   roundPct(p.Stats.PickRate * 100),
				BanRate:    br,
				RoleRate:   roundPct(p.Stats.RoleRate * 100),
				KDA:        round2(p.Stats.KDA),
				Tier:       tr,
				TierLabel:  FormatTierBadge(tr),
				Rank:       rk,
				Play:       p.Stats.Play,
			})
		}

		if md == "ranked" && len(raw.Positions) > 0 {
			for _, p := range raw.Positions {
				posKey := normalizePosition(p.Name)
				if posKey == "all" {
					continue
				}
				if p.Stats.RoleRate < 0.05 && len(raw.Positions) > 1 {
					continue
				}
				td := p.Stats.TierData
				tr, rk, prev, prevPatch := p.Stats.Tier, p.Stats.Rank, 0, 0
				if td != nil {
					tr = td.Tier
					rk = td.Rank
					prev = td.RankPrev
					prevPatch = td.RankPrevPatch
				}
				delta := 0
				if prev > 0 && rk > 0 {
					delta = prev - rk
				}
				br := 0.0
				if p.Stats.BanRate != nil {
					br = roundPct(*p.Stats.BanRate * 100)
				}
				var cRefs []CounterMiniRef
				for _, cr := range p.Counters {
					if opp := cat.ByID[cr.ChampionID]; opp != nil && cr.Play > 0 {
						cRefs = append(cRefs, CounterMiniRef{
							ChampionID: opp.ChampionID,
							Key:        opp.Key,
							NameZh:     opp.TitleZh,
							IconURL:    opp.IconURL,
							WinRate:    roundPct(float64(cr.Win) * 100 / float64(cr.Play)),
							Play:       cr.Play,
						})
					}
					if len(cRefs) >= 3 {
						break
					}
				}
				items = append(items, TierListEntry{
					ChampionID:    ch.ChampionID,
					Key:           ch.Key,
					Slug:          ch.Slug,
					NameZh:        ch.NameZh,
					TitleZh:       ch.TitleZh,
					DisplayZh:     ch.DisplayZh,
					IconURL:       ch.IconURL,
					Position:      posKey,
					PositionZh:    TranslatePosition(posKey),
					AllPositions:  posMinis,
					Tier:          tr,
					TierLabel:     FormatTierBadge(tr),
					Rank:          rk,
					RankPrev:      prev,
					RankPrevPatch: prevPatch,
					RankDelta:     delta,
					WinRate:       roundPct(p.Stats.WinRate * 100),
					PickRate:      roundPct(p.Stats.PickRate * 100),
					BanRate:       br,
					KDA:           round2(p.Stats.KDA),
					Play:          p.Stats.Play,
					Counters:      cRefs,
				})
			}
			continue
		}

		// ARAM / Arena / URF / Nexus Blitz (mode without fixed Summoner's Rift lanes)
		if raw.AverageStats == nil {
			continue
		}
		st := raw.AverageStats
		tr, rk, prev, prevPatch := st.Tier, st.Rank, 0, 0
		if st.TierData != nil {
			tr = st.TierData.Tier
			rk = st.TierData.Rank
			prev = st.TierData.RankPrev
			prevPatch = st.TierData.RankPrevPatch
		}
		delta := 0
		if prev > 0 && rk > 0 {
			delta = prev - rk
		}
		wr := st.WinRate * 100
		if md == "arena" && st.Play > 0 && st.WinRate == 0 {
			wr = float64(st.Win) * 100 / float64(st.Play)
		}
		kda := st.KDA
		if md == "arena" && kda == 0 && (st.Kills > 0 || st.Assists > 0) {
			den := st.Deaths
			if den < 1 {
				den = 1
			}
			kda = (st.Kills + st.Assists) / den
		}
		firstPlaceRate, avgPlace := 0.0, 0.0
		if md == "arena" && st.Play > 0 {
			firstPlaceRate = roundPct(float64(st.FirstPlace) * 100 / float64(st.Play))
			avgPlace = round2(float64(st.TotalPlace) / float64(st.Play))
		}
		br := 0.0
		if st.BanRate != nil {
			br = roundPct(*st.BanRate * 100)
		}
		items = append(items, TierListEntry{
			ChampionID:     ch.ChampionID,
			Key:            ch.Key,
			Slug:           ch.Slug,
			NameZh:         ch.NameZh,
			TitleZh:        ch.TitleZh,
			DisplayZh:      ch.DisplayZh,
			IconURL:        ch.IconURL,
			Position:       "none",
			PositionZh:     TranslateMode(md),
			Tier:           tr,
			TierLabel:      FormatTierBadge(tr),
			Rank:           rk,
			RankPrev:       prev,
			RankPrevPatch:  prevPatch,
			RankDelta:      delta,
			WinRate:        roundPct(wr),
			PickRate:       roundPct(st.PickRate * 100),
			BanRate:        br,
			KDA:            round2(kda),
			Play:           st.Play,
			FirstPlaceRate: firstPlaceRate,
			AvgPlace:       avgPlace,
		})
	}

	sort.Slice(items, func(i, j int) bool {
		if items[i].Tier != items[j].Tier {
			if items[i].Tier <= 0 {
				return false
			}
			if items[j].Tier <= 0 {
				return true
			}
			return items[i].Tier < items[j].Tier
		}
		if items[i].Rank != items[j].Rank && items[i].Rank > 0 && items[j].Rank > 0 {
			return items[i].Rank < items[j].Rank
		}
		return items[i].WinRate > items[j].WinRate
	})

	out := &TierListResponse{
		Region:     reg,
		RegionZh:   TranslateRegion(reg),
		Mode:       md,
		ModeZh:     TranslateMode(md),
		TierFilter: tf,
		TierZh:     TranslateTierFilter(tf),
		Position:   "all",
		Patch:      cat.Patch,
		UpdatedAt:  time.Now().Format(time.RFC3339),
		DataSource: "OP.GG Live Analytics",
		Items:      items,
	}
	out = sanitizeTierListResponse(out)
	_ = s.writeDiskJSON(cacheKey, out)
	return out, nil
}

// GetChampionDetail returns deep builds, runes, skills, matchups, synergies, curves, leaderboard, skin popularity, and full zh_CN bio/spells.
func (s *Service) GetChampionDetail(ctx context.Context, champQuery, region, mode, tierFilter, position string) (*ChampionAnalyticsResponse, error) {
	cat, err := s.ensureStaticCatalog(ctx)
	if err != nil {
		return nil, err
	}
	ch := cat.lookupChampion(champQuery)
	if ch == nil {
		return nil, fmt.Errorf("未找到英雄: %s", champQuery)
	}

	reg := normalizeRegion(region)
	md := normalizeMode(mode)
	tf := normalizeTierFilter(tierFilter)
	pos := normalizePosition(position)
	if md != "ranked" {
		pos = "none"
	}

	cacheKey := fmt.Sprintf("champions/%s_%s_%s_%s_%s.json", ch.Slug, reg, md, tf, pos)
	ttl := metaDetailTTL
	if md == "aram_mayhem" {
		cacheKey = fmt.Sprintf("champions/%s_%s_%s_%s_%s_v2.json", ch.Slug, reg, md, tf, pos)
		ttl = mayhemSnapshotTTL
	}
	var cached ChampionAnalyticsResponse
	if s.readDiskJSON(cacheKey, ttl, &cached) && cached.Encyclopedia.Key != "" {
		return sanitizeChampionAnalytics(&cached), nil
	}

	res, err := s.doFlight("champ:"+cacheKey, func() (any, error) {
		return s.buildChampionDetail(ctx, cat, ch, reg, md, tf, pos, cacheKey)
	})
	if err != nil {
		var stale ChampionAnalyticsResponse
		if s.readDiskJSON(cacheKey, 365*24*time.Hour, &stale) && stale.Encyclopedia.Key != "" {
			return sanitizeChampionAnalytics(&stale), nil
		}
		return nil, err
	}
	return sanitizeChampionAnalytics(res.(*ChampionAnalyticsResponse)), nil
}

type opggDetailPayload struct {
	Data struct {
		Summary        opggChampionRaw `json:"summary"`
		SummonerSpells []opggGroupRaw  `json:"summoner_spells"`
		CoreItems      []opggGroupRaw  `json:"core_items"`
		Boots          []opggGroupRaw  `json:"boots"`
		StarterItems   []opggGroupRaw  `json:"starter_items"`
		PrismItems     []opggGroupRaw  `json:"prism_items"`
		LastItems      []struct {
			IDs      []int   `json:"ids"`
			Play     int     `json:"play"`
			Win      int     `json:"win"`
			PickRate float64 `json:"pick_rate"`
		} `json:"last_items"`
		Runes []struct {
			ID                int     `json:"id"`
			PrimaryPageID     int     `json:"primary_page_id"`
			PrimaryRuneIDs    []int   `json:"primary_rune_ids"`
			SecondaryPageID   int     `json:"secondary_page_id"`
			SecondaryRuneIDs  []int   `json:"secondary_rune_ids"`
			StatModIDs        []int   `json:"stat_mod_ids"`
			Play              int     `json:"play"`
			Win               int     `json:"win"`
			PickRate          float64 `json:"pick_rate"`
		} `json:"runes"`
		SkillMasteries []struct {
			IDs      []string `json:"ids"`
			Play     int      `json:"play"`
			Win      int      `json:"win"`
			PickRate float64  `json:"pick_rate"`
		} `json:"skill_masteries"`
		Skills []struct {
			Order    []string `json:"order"`
			Play     int      `json:"play"`
			Win      int      `json:"win"`
			PickRate float64  `json:"pick_rate"`
		} `json:"skills"`
		Counters []opggCounterRaw `json:"counters"`
		Trends   struct {
			Win []struct {
				Version string  `json:"version"`
				Rate    float64 `json:"rate"`
				Rank    int     `json:"rank"`
			} `json:"win"`
			Pick []struct {
				Version string  `json:"version"`
				Rate    float64 `json:"rate"`
			} `json:"pick"`
			Ban []struct {
				Version string  `json:"version"`
				Rate    float64 `json:"rate"`
			} `json:"ban"`
		} `json:"trends"`
		GameLengths []struct {
			GameLength int     `json:"game_length"`
			Rate       float64 `json:"rate"`
			Average    float64 `json:"average"`
			Rank       int     `json:"rank"`
		} `json:"game_lengths"`
		AugmentGroup []struct {
			Rarity   int `json:"rarity"`
			Augments []struct {
				ID         int     `json:"id"`
				Win        int     `json:"win"`
				Play       int     `json:"play"`
				PickRate   float64 `json:"pick_rate"`
				WinRate    float64 `json:"win_rate"`
			} `json:"augments"`
		} `json:"augment_group"`
	} `json:"data"`
}

type opggGroupRaw struct {
	IDs        []int   `json:"ids"`
	Play       int     `json:"play"`
	Win        int     `json:"win"`
	PickRate   float64 `json:"pick_rate"`
	TotalPlace int     `json:"total_place"`
	FirstPlace int     `json:"first_place"`
}

func (s *Service) buildChampionDetail(ctx context.Context, cat *staticCatalog, ch *ChampionEncyclopedia, reg, md, tf, pos, cacheKey string) (*ChampionAnalyticsResponse, error) {
	if md == "aram_mayhem" {
		return s.buildMayhemChampionDetail(ctx, cat, ch, reg, tf, cacheKey)
	}
	if reg == "cn" {
		return s.buildCNChampionDetail(ctx, cat, ch, md, tf, pos, cacheKey)
	}
	apiBase := strings.TrimRight(s.cfg.OpggAPIBaseURL, "/")
	ddVer := cat.Patch + ".1"

	// Auto-detect strongest position if caller asks for "all" in ranked mode
	if md == "ranked" && pos == "all" {
		tl, tlErr := s.GetTierList(ctx, reg, "ranked", tf, "all", false)
		if tlErr == nil && tl != nil {
			bestPlay := -1
			for _, it := range tl.Items {
				if it.ChampionID == ch.ChampionID && it.Play > bestPlay {
					bestPlay = it.Play
					pos = it.Position
				}
			}
		}
		if pos == "all" || pos == "" {
			pos = "mid"
		}
	}

	var detailURL string
	switch md {
	case "arena":
		detailURL = fmt.Sprintf("%s/%s/champions/arena/%s", apiBase, reg, ch.Slug)
	case "aram", "urf", "nexus_blitz":
		detailURL = fmt.Sprintf("%s/%s/champions/%s/%s/none", apiBase, reg, md, ch.Slug)
	default:
		detailURL = fmt.Sprintf("%s/%s/champions/ranked/%s/%s", apiBase, reg, ch.Slug, pos)
		if tf != "" {
			detailURL += "?tier=" + url.QueryEscape(tf)
		}
	}

	rawBytes, err := s.opggGET(ctx, detailURL)
	if err != nil && md == "ranked" {
		// Retry without tier or fallback to first available role if champion isn't played in requested role
		tl, tlErr := s.GetTierList(ctx, reg, "ranked", tf, "all", false)
		if tlErr == nil && tl != nil {
			for _, it := range tl.Items {
				if it.ChampionID == ch.ChampionID && it.Position != "" && it.Position != pos {
					pos = it.Position
					detailURL = fmt.Sprintf("%s/%s/champions/ranked/%s/%s", apiBase, reg, ch.Slug, pos)
					if tf != "" {
						detailURL += "?tier=" + url.QueryEscape(tf)
					}
					rawBytes, err = s.opggGET(ctx, detailURL)
					break
				}
			}
		}
	}
	if err != nil {
		return nil, err
	}

	var raw opggDetailPayload
	if err := json.Unmarshal(rawBytes, &raw); err != nil {
		return nil, fmt.Errorf("decode champion detail: %w", err)
	}

	d := raw.Data
	out := &ChampionAnalyticsResponse{
		Encyclopedia: *ch,
		Region:       reg,
		RegionZh:     TranslateRegion(reg),
		Mode:         md,
		ModeZh:       TranslateMode(md),
		TierFilter:   tf,
		TierZh:       TranslateTierFilter(tf),
		Position:     pos,
		PositionZh:   TranslatePosition(pos),
		Patch:        cat.Patch,
		UpdatedAt:    time.Now().Format(time.RFC3339),
	}

	// Available positions + main summary stats
	for _, p := range d.Summary.Positions {
		pKey := normalizePosition(p.Name)
		td := p.Stats.TierData
		tr, rk := p.Stats.Tier, p.Stats.Rank
		if td != nil {
			tr = td.Tier
			rk = td.Rank
		}
		br := 0.0
		if p.Stats.BanRate != nil {
			br = roundPct(*p.Stats.BanRate * 100)
		}
		pm := ChampionPositionMini{
			Position:   pKey,
			PositionZh: TranslatePosition(pKey),
			WinRate:    roundPct(p.Stats.WinRate * 100),
			PickRate:   roundPct(p.Stats.PickRate * 100),
			BanRate:    br,
			RoleRate:   roundPct(p.Stats.RoleRate * 100),
			KDA:        round2(p.Stats.KDA),
			Tier:       tr,
			TierLabel:  FormatTierBadge(tr),
			Rank:       rk,
			Play:       p.Stats.Play,
		}
		out.Positions = append(out.Positions, pm)
		if pKey == pos {
			out.TierLabel = pm.TierLabel
			out.Rank = pm.Rank
			out.WinRate = pm.WinRate
			out.PickRate = pm.PickRate
			out.BanRate = pm.BanRate
			out.KDA = pm.KDA
			out.Play = pm.Play
		}
	}
	if out.Play == 0 && d.Summary.AverageStats != nil {
		av := d.Summary.AverageStats
		tr, rk := av.Tier, av.Rank
		if av.TierData != nil {
			tr = av.TierData.Tier
			rk = av.TierData.Rank
		}
		out.TierLabel = FormatTierBadge(tr)
		out.Rank = rk
		wr := av.WinRate * 100
		if md == "arena" && av.Play > 0 && av.WinRate == 0 {
			wr = float64(av.Win) * 100 / float64(av.Play)
		}
		out.WinRate = roundPct(wr)
		out.PickRate = roundPct(av.PickRate * 100)
		if av.BanRate != nil {
			out.BanRate = roundPct(*av.BanRate * 100)
		}
		kda := av.KDA
		if md == "arena" && kda == 0 && (av.Kills > 0 || av.Assists > 0) {
			den := av.Deaths
			if den < 1 {
				den = 1
			}
			kda = (av.Kills + av.Assists) / den
		}
		out.KDA = round2(kda)
		out.Play = av.Play
		if md == "arena" && av.Play > 0 {
			out.FirstPlaceRate = roundPct(float64(av.FirstPlace) * 100 / float64(av.Play))
			out.AvgPlace = round2(float64(av.TotalPlace) / float64(av.Play))
		}
	}

	mapGroups := func(src []opggGroupRaw, limit int, isSpells bool) []BuildOption {
		res := make([]BuildOption, 0, len(src))
		for _, g := range src {
			refs := make([]EntityIconRef, 0, len(g.IDs))
			for _, id := range g.IDs {
				if isSpells {
					refs = append(refs, cat.lookupSpell(ddVer, id))
				} else {
					refs = append(refs, cat.lookupItem(ddVer, id))
				}
			}
			wr := 0.0
			firstR, avgPl := 0.0, 0.0
			if g.Play > 0 {
				wr = roundPct(float64(g.Win) * 100 / float64(g.Play))
				if md == "arena" && g.FirstPlace > 0 {
					firstR = roundPct(float64(g.FirstPlace) * 100 / float64(g.Play))
					avgPl = round2(float64(g.TotalPlace) / float64(g.Play))
				}
			}
			res = append(res, BuildOption{
				Items:          refs,
				Play:           g.Play,
				Win:            g.Win,
				WinRate:        wr,
				PickRate:       roundPct(g.PickRate * 100),
				FirstPlaceRate: firstR,
				AvgPlace:       avgPl,
			})
			if limit > 0 && len(res) >= limit {
				break
			}
		}
		return res
	}

	out.StarterItems = mapGroups(d.StarterItems, 4, false)
	out.Boots = mapGroups(d.Boots, 4, false)
	out.CoreItems = mapGroups(d.CoreItems, 6, false)
	out.PrismItems = mapGroups(d.PrismItems, 6, false)
	out.SummonerSpells = mapGroups(d.SummonerSpells, 4, true)

	seenLast := map[int]bool{}
	for _, li := range d.LastItems {
		for _, id := range li.IDs {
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

	// Runes
	for _, rn := range d.Runes {
		prim := make([]RuneNodeRef, 0, len(rn.PrimaryRuneIDs))
		for _, id := range rn.PrimaryRuneIDs {
			prim = append(prim, cat.lookupRune(ddVer, id))
		}
		sec := make([]RuneNodeRef, 0, len(rn.SecondaryRuneIDs))
		for _, id := range rn.SecondaryRuneIDs {
			sec = append(sec, cat.lookupRune(ddVer, id))
		}
		shards := make([]RuneNodeRef, 0, len(rn.StatModIDs))
		for _, id := range rn.StatModIDs {
			shards = append(shards, cat.lookupRune(ddVer, id))
		}
		wr := 0.0
		if rn.Play > 0 {
			wr = roundPct(float64(rn.Win) * 100 / float64(rn.Play))
		}
		out.Runes = append(out.Runes, RunePageOption{
			PrimaryStyle:   cat.lookupRune(ddVer, rn.PrimaryPageID),
			PrimaryRunes:   prim,
			SecondaryStyle: cat.lookupRune(ddVer, rn.SecondaryPageID),
			SecondaryRunes: sec,
			StatShards:     shards,
			Play:           rn.Play,
			Win:            rn.Win,
			WinRate:        wr,
			PickRate:       roundPct(rn.PickRate * 100),
		})
		if len(out.Runes) >= 4 {
			break
		}
	}

	// Skills + Mastery priority
	masteryStr := ""
	var masteryOrder []string
	if len(d.SkillMasteries) > 0 {
		masteryOrder = d.SkillMasteries[0].IDs
		masteryStr = strings.Join(masteryOrder, " > ")
	}
	for _, sk := range d.Skills {
		wr := 0.0
		if sk.Play > 0 {
			wr = roundPct(float64(sk.Win) * 100 / float64(sk.Play))
		}
		out.Skills = append(out.Skills, SkillBuildOption{
			PriorityText: masteryStr,
			MasteryOrder: masteryOrder,
			Order:        sk.Order,
			Play:         sk.Play,
			Win:          sk.Win,
			WinRate:      wr,
			PickRate:     roundPct(sk.PickRate * 100),
		})
		if len(out.Skills) >= 3 {
			break
		}
	}

	// Counters (easy vs hard matchups)
	matchups := make([]MatchupEntry, 0, len(d.Counters))
	for _, cr := range d.Counters {
		if cr.Play <= 0 {
			continue
		}
		opp := cat.ByID[cr.ChampionID]
		if opp == nil {
			continue
		}
		wr := roundPct(float64(cr.Win) * 100 / float64(cr.Play))
		matchups = append(matchups, MatchupEntry{
			OpponentID:      opp.ChampionID,
			OpponentKey:     opp.Key,
			OpponentNameZh:  opp.DisplayZh,
			OpponentIconURL: opp.IconURL,
			Play:            cr.Play,
			Win:             cr.Win,
			WinRate:         wr,
			OpponentWinRate: roundPct(100.0 - wr),
			Delta:           round2(wr - 50.0),
		})
	}
	easyCopy := append([]MatchupEntry(nil), matchups...)
	sort.Slice(easyCopy, func(i, j int) bool { return easyCopy[i].WinRate > easyCopy[j].WinRate })
	if len(easyCopy) > 10 {
		easyCopy = easyCopy[:10]
	}
	hardCopy := append([]MatchupEntry(nil), matchups...)
	sort.Slice(hardCopy, func(i, j int) bool { return hardCopy[i].WinRate < hardCopy[j].WinRate })
	if len(hardCopy) > 10 {
		hardCopy = hardCopy[:10]
	}
	out.CountersEasy = easyCopy
	out.CountersHard = hardCopy

	// Patch Trends
	pickByVer := map[string]float64{}
	banByVer := map[string]float64{}
	for _, p := range d.Trends.Pick {
		pickByVer[p.Version] = roundPct(p.Rate * 100)
	}
	for _, b := range d.Trends.Ban {
		banByVer[b.Version] = roundPct(b.Rate * 100)
	}
	for i := len(d.Trends.Win) - 1; i >= 0; i-- {
		w := d.Trends.Win[i]
		out.Trends = append(out.Trends, TrendPoint{
			Version:  w.Version,
			WinRate:  roundPct(w.Rate * 100),
			PickRate: pickByVer[w.Version],
			BanRate:  banByVer[w.Version],
			Rank:     w.Rank,
		})
	}

	// Game Length Win-Rate Curve
	for _, gl := range d.GameLengths {
		out.GameLengths = append(out.GameLengths, GameLengthPoint{
			BucketLabel: FormatGameLengthBucket(gl.GameLength),
			MinuteMark:  gl.GameLength,
			WinRate:     roundPct(gl.Rate * 100),
			AverageRate: roundPct(gl.Average * 100),
			Rank:        gl.Rank,
		})
	}

	// Enrich concurrently with:
	// 1) Cross-region comparison across 6 servers
	// 2) MCP Synergies / ARAM Augments / Skin Popularity / Server OTP Leaderboard
	var wg sync.WaitGroup
	var synList []SynergyEntry
	var augList []AugmentEntry
	var skinList []SkinStatEntry
	var lbList []LeaderboardEntry
	var regCompare []RegionCompareEntry

	wg.Add(4)
	go func() {
		defer wg.Done()
		regCompare = s.buildRegionComparison(ctx, ch.ChampionID, md, tf, pos)
	}()
	go func() {
		defer wg.Done()
		if md == "ranked" {
			synList = s.fetchSynergiesMCP(ctx, cat, ch, pos)
		}
	}()
	go func() {
		defer wg.Done()
		if md == "aram" {
			augList = s.fetchAramAugmentsMCP(ctx, ch.ChampionID)
		} else if md == "arena" {
			for _, ag := range d.AugmentGroup {
				rl := arenaRarityZh[ag.Rarity]
				if rl == "" {
					rl = fmt.Sprintf("等级 %d 强化", ag.Rarity)
				}
				for i, aug := range ag.Augments {
					if i >= 6 {
						break
					}
					augList = append(augList, AugmentEntry{
						ID:          aug.ID,
						Name:        fmt.Sprintf("%s #%d", rl, aug.ID),
						Description: fmt.Sprintf("斗魂竞技场 %s 强化选项（登场 %d 场）", rl, aug.Play),
						RarityLabel: rl,
						WinRate:     roundPct(aug.WinRate * 100),
						PickRate:    roundPct(aug.PickRate * 100),
						Play:        aug.Play,
					})
				}
			}
		}
	}()
	go func() {
		defer wg.Done()
		skinList = s.fetchSkinsMCP(ctx, ch)
		lbReg := reg
		if lbReg == "global" {
			lbReg = "kr"
		}
		lbList, _ = s.GetChampionLeaderboard(ctx, lbReg, ch.Key)
	}()
	wg.Wait()

	out.RegionComparisons = regCompare
	out.Synergies = synList
	out.Augments = augList
	out.Skins = skinList
	out.Leaderboard = lbList

	out = sanitizeChampionAnalytics(out)
	_ = s.writeDiskJSON(cacheKey, out)
	return out, nil
}

func (s *Service) buildRegionComparison(ctx context.Context, champID int, md, tf, pos string) []RegionCompareEntry {
	regs := []string{"global", "cn", "kr", "tw", "na", "euw", "jp"}
	results := make([]*RegionCompareEntry, len(regs))
	var wg sync.WaitGroup
	for i, r := range regs {
		wg.Add(1)
		go func(idx int, reg string) {
			defer wg.Done()
			tCtx, cancel := context.WithTimeout(ctx, 10*time.Second)
			defer cancel()
			if reg == "cn" && md == "ranked" {
				if entry := s.lookupCNCompareEntry(tCtx, champID, tf, pos); entry != nil {
					results[idx] = entry
				}
				return
			}
			tl, err := s.GetTierList(tCtx, reg, md, tf, pos, false)
			if err != nil || tl == nil {
				return
			}
			for _, it := range tl.Items {
				if it.ChampionID == champID {
					results[idx] = &RegionCompareEntry{
						Region:    reg,
						RegionZh:  TranslateRegion(reg),
						Position:  it.PositionZh,
						TierLabel: it.TierLabel,
						Rank:      it.Rank,
						WinRate:   it.WinRate,
						PickRate:  it.PickRate,
						BanRate:   it.BanRate,
						KDA:       it.KDA,
						Play:      it.Play,
					}
					return
				}
			}
		}(i, r)
	}
	wg.Wait()

	out := make([]RegionCompareEntry, 0, len(regs))
	for _, r := range results {
		if r != nil {
			out = append(out, *r)
		}
	}
	return out
}

func (s *Service) fetchSynergiesMCP(ctx context.Context, cat *staticCatalog, ch *ChampionEncyclopedia, pos string) []SynergyEntry {
	allyPos := "jungle"
	if pos == "jungle" {
		allyPos = "mid"
	} else if pos == "adc" {
		allyPos = "support"
	} else if pos == "support" {
		allyPos = "adc"
	}
	tCtx, cancel := context.WithTimeout(ctx, 8*time.Second)
	defer cancel()
	raw, err := s.mcp.CallTool(tCtx, "lol_get_champion_synergies", map[string]any{
		"champion":         toUpperSnakeCase(ch.Key),
		"my_position":      pos,
		"synergy_position": allyPos,
		"lang":             "zh_CN",
	})
	if err != nil {
		return []SynergyEntry{}
	}
	dataMap := asMap(asMap(raw)["data"])
	items := asSlice(dataMap["synergies"])
	out := make([]SynergyEntry, 0, 8)
	for _, it := range items {
		m := asMap(it)
		aid := asInt(m["synergy_champion_id"])
		ally := cat.ByID[aid]
		nameZh := asString(m["synergy_champion_name"])
		icon := ""
		key := ""
		if ally != nil {
			nameZh = ally.DisplayZh
			icon = ally.IconURL
			key = ally.Key
		}
		tierLabel := ""
		if td := asMap(m["synergy_tier_data"]); td != nil {
			tierLabel = FormatTierBadge(asInt(td["tier"]))
		}
		out = append(out, SynergyEntry{
			AllyID:      aid,
			AllyKey:     key,
			AllyNameZh:  nameZh,
			AllyIconURL: icon,
			Position:    allyPos,
			PositionZh:  TranslatePosition(allyPos),
			Play:        asInt(m["play"]),
			Win:         asInt(m["win"]),
			WinRate:     roundPct(asFloat(m["win_rate"]) * 100),
			TierLabel:   tierLabel,
		})
		if len(out) >= 8 {
			break
		}
	}
	return out
}

func (s *Service) fetchAramAugmentsMCP(ctx context.Context, champID int) []AugmentEntry {
	tCtx, cancel := context.WithTimeout(ctx, 8*time.Second)
	defer cancel()
	raw, err := s.mcp.CallTool(tCtx, "lol_list_aram_augments", map[string]any{
		"champion_id": champID,
		"lang":        "zh_CN",
	})
	if err != nil {
		return []AugmentEntry{}
	}
	items := asSlice(asMap(asMap(raw)["data"])["augments"])
	out := make([]AugmentEntry, 0, len(items))
	for _, it := range items {
		m := asMap(it)
		tier := asInt(m["tier"])
		rLabel := fmt.Sprintf("T%d 强化", tier)
		if tier >= 3 {
			rLabel = "T3+ 推荐强化"
		}
		out = append(out, AugmentEntry{
			ID:          asInt(m["id"]),
			Name:        asString(m["name"]),
			Description: CleanDescriptionHTML(asString(m["desc"])),
			RarityLabel: rLabel,
			PickRate:    roundPct(asFloat(m["popular"]) * 100),
			Performance: round2(asFloat(m["performance"])),
		})
		if len(out) >= 12 {
			break
		}
	}
	return out
}

func (s *Service) fetchSkinsMCP(ctx context.Context, ch *ChampionEncyclopedia) []SkinStatEntry {
	tCtx, cancel := context.WithTimeout(ctx, 8*time.Second)
	defer cancel()
	raw, err := s.mcp.CallTool(tCtx, "lol_list_skin_stats_for_champion", map[string]any{
		"champion": toUpperSnakeCase(ch.Key),
		"lang":     "zh_CN",
		"sort_by":  "play",
	})
	if err != nil {
		return []SkinStatEntry{}
	}
	items := asSlice(asMap(raw)["data"])
	out := make([]SkinStatEntry, 0, len(items))
	for _, it := range items {
		m := asMap(it)
		sn := asString(m["skin_name"])
		if sn == "" {
			continue
		}
		out = append(out, SkinStatEntry{
			Rank:     asInt(m["rank"]),
			SkinID:   asInt(m["skin_id"]),
			SkinName: sn,
		})
		if len(out) >= 12 {
			break
		}
	}
	return out
}

// GetChampionLeaderboard fetches high-elo specialists (OTP rankings) for a champion on a regional server.
func (s *Service) GetChampionLeaderboard(ctx context.Context, region, champQuery string) ([]LeaderboardEntry, error) {
	cat, err := s.ensureStaticCatalog(ctx)
	if err != nil {
		return nil, err
	}
	ch := cat.lookupChampion(champQuery)
	if ch == nil {
		return nil, fmt.Errorf("未找到英雄: %s", champQuery)
	}
	reg := strings.ToUpper(normalizeRegion(region))
	if reg == "GLOBAL" {
		reg = "KR"
	}
	tCtx, cancel := context.WithTimeout(ctx, 10*time.Second)
	defer cancel()
	raw, err := s.mcp.CallTool(tCtx, "lol_list_champion_leaderboard", map[string]any{
		"region":   reg,
		"champion": toUpperSnakeCase(ch.Key),
	})
	if err != nil {
		return nil, err
	}

	items := asSlice(asMap(raw)["arg_2"])
	if len(items) == 0 {
		// Handle typed schema field "data" or "leaderboard"
		root := asMap(raw)
		for _, k := range []string{"data", "leaderboard", "leaderboards"} {
			if sl := asSlice(root[k]); len(sl) > 0 {
				items = sl
				break
			}
		}
		if len(items) == 0 {
			for _, v := range root {
				if sl := asSlice(v); len(sl) > 0 {
					items = sl
					break
				}
			}
		}
	}

	out := make([]LeaderboardEntry, 0, 20)
	for _, it := range items {
		row := asMap(it)
		sum := asMap(row["summoner"])
		if sum == nil {
			continue
		}
		gn := asString(sum["game_name"])
		tl := asString(sum["tagline"])
		if gn == "" {
			gn = asString(sum["name"])
		}
		tierName, divName, tierImg := "", "", ""
		lp := 0
		for _, ls := range asSlice(sum["league_stats"]) {
			lm := asMap(ls)
			if ti := asMap(lm["tier_info"]); ti != nil {
				tierName = asString(ti["tier"])
				divName = asString(ti["division"])
				lp = asInt(ti["lp"])
				tierImg = BuildMetaImgProxyURL(asString(ti["tier_image_url"]))
				break
			}
		}
		var play, win, lose, avgDmg int
		var kdaText string
		var opScore float64
		applyChampStat := func(mm map[string]any) {
			if mm == nil {
				return
			}
			p := asInt(mm["play"])
			if p <= 0 {
				return
			}
			play = p
			win = asInt(mm["win"])
			lose = asInt(mm["lose"])
			k := asFloat(mm["kill"]) / float64(play)
			d := asFloat(mm["death"]) / float64(play)
			a := asFloat(mm["assist"]) / float64(play)
			kdaText = fmt.Sprintf("%.1f / %.1f / %.1f", k, d, a)
			avgDmg = int(asFloat(mm["damage_dealt_to_champions"]) / float64(play))
			opScore = round2(asFloat(mm["op_score"]) / float64(play))
		}
		if directStat := asMap(row["most_champion_stat"]); directStat != nil {
			applyChampStat(directStat)
		}
		if play == 0 {
			for _, mc := range asSlice(sum["most_champions"]) {
				mm := asMap(mc)
				if asInt(mm["id"]) == ch.ChampionID || play == 0 {
					applyChampStat(mm)
					if asInt(mm["id"]) == ch.ChampionID && play > 0 {
						break
					}
				}
			}
		}
		wr := 0.0
		if play > 0 {
			wr = roundPct(float64(win) * 100 / float64(play))
		}
		out = append(out, LeaderboardEntry{
			Rank:        asInt(row["rank"]),
			GameName:    gn,
			TagLine:     tl,
			RiotID:      strings.TrimRight(gn+"#"+tl, "#"),
			Tier:        tierName,
			Division:    divName,
			LP:          lp,
			Play:        play,
			Win:         win,
			Lose:        lose,
			WinRate:     wr,
			KDA:         kdaText,
			AvgDamage:   avgDmg,
			OpScore:     opScore,
			IconURL:     BuildMetaImgProxyURL(asString(sum["profile_image_url"])),
			TierIconURL: tierImg,
		})
		if len(out) >= 20 {
			break
		}
	}
	return out, nil
}

// GetSummonerProfile queries live summoner rank, top champions, and recent match history via OP.GG MCP.
func (s *Service) GetSummonerProfile(ctx context.Context, region, riotID string) (*SummonerProfileResponse, error) {
	cat, err := s.ensureStaticCatalog(ctx)
	if err != nil {
		return nil, err
	}
	ddVer := cat.Patch + ".1"
	parts := strings.SplitN(strings.TrimSpace(riotID), "#", 2)
	gameName := strings.TrimSpace(parts[0])
	tagLine := ""
	if len(parts) == 2 {
		tagLine = strings.TrimSpace(parts[1])
	}
	if gameName == "" || tagLine == "" {
		return nil, errors.New("请输入完整 Riot ID（例如：Hide on bush#KR1）")
	}
	reg := strings.ToUpper(normalizeRegion(region))
	if reg == "GLOBAL" {
		reg = "KR"
	}

	var profRaw, matchesRaw any
	var profErr, matchErr error
	var wg sync.WaitGroup
	wg.Add(2)
	go func() {
		defer wg.Done()
		profRaw, profErr = s.mcp.CallTool(ctx, "lol_get_summoner_profile", map[string]any{
			"game_name": gameName,
			"tag_line":  tagLine,
			"region":    reg,
			"lang":      "zh_CN",
		})
	}()
	go func() {
		defer wg.Done()
		matchesRaw, matchErr = s.mcp.CallTool(ctx, "lol_list_summoner_matches", map[string]any{
			"game_name": gameName,
			"tag_line":  tagLine,
			"region":    reg,
			"lang":      "zh_CN",
			"limit":     15,
		})
	}()
	wg.Wait()
	if profErr != nil {
		return nil, fmt.Errorf("查询召唤师资料失败: %w", profErr)
	}

	sum := asMap(asMap(asMap(profRaw)["data"])["summoner"])
	if sum == nil {
		return nil, errors.New("未找到该召唤师")
	}

	out := &SummonerProfileResponse{
		RiotID:         strings.TrimRight(asString(sum["game_name"])+"#"+asString(sum["tagline"]), "#"),
		GameName:       asString(sum["game_name"]),
		TagLine:        asString(sum["tagline"]),
		Region:         reg,
		RegionZh:       TranslateRegion(strings.ToLower(reg)),
		Level:          asInt(sum["level"]),
		ProfileIconURL: BuildMetaImgProxyURL(asString(sum["profile_image_url"])),
		Ranks:          make([]SummonerRankEntry, 0),
		TopChampions:   make([]SummonerChampionStat, 0),
		RecentMatches:  make([]SummonerMatchEntry, 0),
		UpdatedAt:      time.Now().Format(time.RFC3339),
	}
	if out.GameName == "" {
		out.GameName = gameName
		out.TagLine = tagLine
		out.RiotID = gameName + "#" + tagLine
	}
	if pl := asMap(sum["player"]); pl != nil {
		out.ProNickname = asString(pl["nickname"])
		if pt := asMap(asMap(pl["current_pro_team"])["pro_team"]); pt != nil {
			out.ProTeam = asString(pt["short_name"])
		}
	}

	for _, ls := range asSlice(sum["league_stats"]) {
		lm := asMap(ls)
		ti := asMap(lm["tier_info"])
		if ti == nil || asString(ti["tier"]) == "" {
			continue
		}
		w := asInt(lm["win"])
		l := asInt(lm["lose"])
		wr := 0.0
		if w+l > 0 {
			wr = roundPct(float64(w) * 100 / float64(w+l))
		}
		qName := asString(lm["game_type"])
		if qName == "SOLORANKED" {
			qName = "单双排位"
		} else if qName == "FLEXRANKED" {
			qName = "灵活组排"
		}
		out.Ranks = append(out.Ranks, SummonerRankEntry{
			QueueType:   qName,
			Tier:        asString(ti["tier"]),
			Division:    asString(ti["division"]),
			LP:          asInt(ti["lp"]),
			Wins:        w,
			Losses:      l,
			WinRate:     wr,
			TierIconURL: BuildMetaImgProxyURL(asString(ti["tier_image_url"])),
		})
	}

	topRaw := asSlice(sum["most_champions"])
	if len(topRaw) == 0 {
		topRaw = asSlice(sum["ranked_most_champions"])
	}
	if len(topRaw) == 0 {
		topRaw = asSlice(sum["recent_champion_stats"])
	}
	for _, mc := range topRaw {
		mm := asMap(mc)
		cid := asInt(mm["id"])
		if cid == 0 {
			cid = asInt(mm["champion_id"])
		}
		ch := cat.ByID[cid]
		nameZh, key, icon := fmt.Sprintf("英雄#%d", cid), "", ""
		if ch != nil {
			nameZh = ch.DisplayZh
			key = ch.Key
			icon = ch.IconURL
		}
		play := asInt(mm["play"])
		w := asInt(mm["win"])
		l := asInt(mm["lose"])
		if play == 0 && w+l > 0 {
			play = w + l
		}
		wr, kdaText, avgDmg, opScore := 0.0, "-", 0, 0.0
		if play > 0 {
			wr = roundPct(float64(w) * 100 / float64(play))
			kdaText = fmt.Sprintf("%.1f/%.1f/%.1f", asFloat(mm["kill"])/float64(play), asFloat(mm["death"])/float64(play), asFloat(mm["assist"])/float64(play))
			avgDmg = int(asFloat(mm["damage_dealt_to_champions"]) / float64(play))
			opScore = round2(asFloat(mm["op_score"]) / float64(play))
		}
		out.TopChampions = append(out.TopChampions, SummonerChampionStat{
			ChampionID: cid,
			Key:        key,
			NameZh:     nameZh,
			IconURL:    icon,
			Play:       play,
			Win:        w,
			Lose:       l,
			WinRate:    wr,
			KDA:        kdaText,
			AvgDamage:  avgDmg,
			AvgOpScore: opScore,
		})
		if len(out.TopChampions) >= 8 {
			break
		}
	}

	if matchErr == nil && matchesRaw != nil {
		hist := asSlice(asMap(asMap(matchesRaw)["data"])["game_history"])
		for _, gh := range hist {
			gm := asMap(gh)
			partsSlice := asSlice(gm["participants"])
			if len(partsSlice) == 0 {
				continue
			}
			dur := asInt(gm["game_length_second"])
			teamKillsFromMeta := map[string]int{}
			teamDmgFromMeta := map[string]int{}
			for _, tmRaw := range asSlice(gm["teams"]) {
				tm := asMap(tmRaw)
				tk := strings.ToUpper(asString(tm["key"]))
				if tk == "" {
					continue
				}
				gs := asMap(tm["game_stat"])
				if gs != nil {
					if k := asInt(gs["kill"]); k > 0 {
						teamKillsFromMeta[tk] = k
					}
					if d := asInt(gs["total_damage_dealt_to_champions"]); d > 0 {
						teamDmgFromMeta[tk] = d
					}
				}
			}
			var built []SummonerMatchParticipant
			var focus SummonerMatchParticipant
			for _, p := range partsSlice {
				pm := asMap(p)
				cand := buildParticipant(cat, ddVer, pm)
				built = append(built, cand)
			}
			enrichParticipantsMetricsWithTeams(built, dur, teamKillsFromMeta, teamDmgFromMeta)
			for _, cand := range built {
				if focus.ChampionID == 0 || strings.EqualFold(cand.RiotID, out.RiotID) {
					focus = cand
				}
			}
			avgTier := ""
			if ati := asMap(gm["average_tier_info"]); ati != nil {
				avgTier = strings.TrimSpace(asString(ati["tier"]) + " " + asString(ati["division"]))
			}
			out.RecentMatches = append(out.RecentMatches, SummonerMatchEntry{
				GameID:      asString(gm["id"]),
				CreatedAt:   asString(gm["created_at"]),
				GameType:    asString(gm["game_type"]),
				GameMap:     asString(gm["game_map"]),
				DurationSec: dur,
				AverageTier: avgTier,
				Result:      focus.Result,
				Focus:       focus,
			})
		}
	}

	// Derive season summary from recent matches if upstream summoner profile omitted most_champions
	if len(out.TopChampions) == 0 && len(out.RecentMatches) > 0 {
		type agg struct {
			cid, play, win, k, d, a, dmg int
			op                           float64
			key, nameZh, icon            string
		}
		byHero := map[int]*agg{}
		for _, m := range out.RecentMatches {
			f := m.Focus
			if f.ChampionID <= 0 {
				continue
			}
			st := byHero[f.ChampionID]
			if st == nil {
				st = &agg{cid: f.ChampionID, key: f.ChampionKey, nameZh: f.ChampionNameZh, icon: f.ChampionIconURL}
				byHero[f.ChampionID] = st
			}
			st.play++
			if strings.EqualFold(m.Result, "WIN") {
				st.win++
			}
			st.k += f.Kills
			st.d += f.Deaths
			st.a += f.Assists
			st.dmg += f.Damage
			st.op += f.OpScore
		}
		aggList := make([]*agg, 0, len(byHero))
		for _, v := range byHero {
			aggList = append(aggList, v)
		}
		sort.SliceStable(aggList, func(i, j int) bool {
			if aggList[i].play != aggList[j].play {
				return aggList[i].play > aggList[j].play
			}
			return aggList[i].win > aggList[j].win
		})
		for _, st := range aggList {
			out.TopChampions = append(out.TopChampions, SummonerChampionStat{
				ChampionID: st.cid,
				Key:        st.key,
				NameZh:     st.nameZh,
				IconURL:    st.icon,
				Play:       st.play,
				Win:        st.win,
				Lose:       st.play - st.win,
				WinRate:    roundPct(float64(st.win) * 100 / float64(st.play)),
				KDA:        fmt.Sprintf("%.1f/%.1f/%.1f", float64(st.k)/float64(st.play), float64(st.d)/float64(st.play), float64(st.a)/float64(st.play)),
				AvgDamage:  st.dmg / st.play,
				AvgOpScore: round2(st.op / float64(st.play)),
			})
			if len(out.TopChampions) >= 8 {
				break
			}
		}
	}

	computeSummonerProfileStats(out)
	return sanitizeSummonerProfile(out), nil
}

// GetSummonerMatchDetail loads all 10 participants for one summoner game.
func (s *Service) GetSummonerMatchDetail(ctx context.Context, region, gameID, createdAt, riotID string) (*SummonerMatchEntry, error) {
	cat, err := s.ensureStaticCatalog(ctx)
	if err != nil {
		return nil, err
	}
	ddVer := cat.Patch + ".1"
	reg := strings.ToUpper(normalizeRegion(region))
	if reg == "GLOBAL" {
		reg = "KR"
	}
	parts := strings.SplitN(strings.TrimSpace(riotID), "#", 2)
	gn, tl := "", ""
	if len(parts) == 2 {
		gn = strings.TrimSpace(parts[0])
		tl = strings.TrimSpace(parts[1])
	}
	args := map[string]any{
		"region":  reg,
		"lang":    "zh_CN",
		"game_id": gameID,
	}
	if createdAt != "" {
		args["created_at"] = createdAt
	}
	if gn != "" && tl != "" {
		args["game_name"] = gn
		args["tag_line"] = tl
		args["focus_riot_id"] = gn + "#" + tl
	}
	raw, err := s.mcp.CallTool(ctx, "lol_get_summoner_game_detail", args)
	if err != nil {
		return nil, err
	}
	gd := asMap(asMap(raw)["data"])
	out := &SummonerMatchEntry{
		GameID:      asString(gd["id"]),
		CreatedAt:   asString(gd["created_at"]),
		GameType:    asString(gd["game_type"]),
		GameMap:     asString(gd["game_map"]),
		DurationSec: asInt(gd["game_length_second"]),
	}
	for _, p := range asSlice(gd["participants"]) {
		pt := buildParticipant(cat, ddVer, asMap(p))
		out.Participants = append(out.Participants, pt)
	}
	enrichParticipantsMetrics(out.Participants, out.DurationSec)
	for _, pt := range out.Participants {
		if strings.EqualFold(pt.RiotID, riotID) {
			out.Focus = pt
			out.Result = pt.Result
			break
		}
	}
	return sanitizeSummonerMatch(out), nil
}

func buildParticipant(cat *staticCatalog, ddVer string, pm map[string]any) SummonerMatchParticipant {
	cid := asInt(pm["champion_id"])
	ch := cat.ByID[cid]
	cKey, cName, cIcon := "", asString(pm["champion_name"]), ""
	if ch != nil {
		cKey = ch.Key
		cName = ch.DisplayZh
		cIcon = ch.IconURL
	}
	sum := asMap(pm["summoner"])
	rid := ""
	if sum != nil {
		rid = strings.TrimRight(asString(sum["game_name"])+"#"+asString(sum["tagline"]), "#")
	}
	st := asMap(pm["stats"])
	items := []EntityIconRef{}
	for _, iv := range asSlice(pm["items"]) {
		if id := asInt(iv); id > 0 {
			items = append(items, cat.lookupItem(ddVer, id))
		}
	}
	spells := []EntityIconRef{}
	for _, sv := range asSlice(pm["spells"]) {
		if id := asInt(sv); id > 0 {
			spells = append(spells, cat.lookupSpell(ddVer, id))
		}
	}
	var primRune *RuneNodeRef
	if rm := asMap(pm["rune"]); rm != nil {
		if rid := asInt(rm["primary_rune_id"]); rid > 0 {
			rn := cat.lookupRune(ddVer, rid)
			primRune = &rn
		}
	}
	cs := asInt(st["minion_kill"]) + asInt(st["neutral_minion_kill"])
	pos := normalizePosition(asString(pm["position"]))
	taken := asInt(st["total_damage_taken"])
	if taken == 0 {
		taken = asInt(st["damage_taken"])
	}
	vis := asInt(st["vision_score"])
	if vis == 0 {
		vis = asInt(st["ward_place"]) + asInt(st["ward_kill"])
	}
	multiLabel := ""
	switch asInt(st["largest_multi_kill"]) {
	case 5:
		multiLabel = "五杀"
	case 4:
		multiLabel = "四杀"
	case 3:
		multiLabel = "三杀"
	}
	if multiLabel == "" {
		if asInt(st["penta_kills"]) > 0 {
			multiLabel = "五杀"
		} else if asInt(st["quadra_kills"]) > 0 {
			multiLabel = "四杀"
		} else if asInt(st["triple_kills"]) > 0 {
			multiLabel = "三杀"
		}
	}
	isMvp := asBool(st["is_mvp"])
	kpVal := asFloat(st["kill_participation"])
	if kpVal > 0 && kpVal <= 1.0 {
		kpVal *= 100.0
	}
	dmgShVal := asFloat(st["damage_share"])
	if dmgShVal > 0 && dmgShVal <= 1.0 {
		dmgShVal *= 100.0
	}
	return SummonerMatchParticipant{
		RiotID:            rid,
		TeamKey:           asString(pm["team_key"]),
		Position:          pos,
		PositionZh:        TranslatePosition(pos),
		ChampionID:        cid,
		ChampionKey:       cKey,
		ChampionNameZh:    cName,
		ChampionIconURL:   cIcon,
		Level:             asInt(st["champion_level"]),
		Kills:             asInt(st["kill"]),
		Deaths:            asInt(st["death"]),
		Assists:           asInt(st["assist"]),
		CS:                cs,
		Damage:            asInt(st["total_damage_dealt_to_champions"]),
		Gold:              asInt(st["gold_earned"]),
		DamageTaken:       taken,
		VisionScore:       vis,
		KillParticipation: roundPct(kpVal),
		DamageShare:       roundPct(dmgShVal),
		MultiKillLabel:    multiLabel,
		IsMvp:             isMvp,
		OpScore:           round2(asFloat(st["op_score"])),
		OpScoreRank:       asInt(st["op_score_rank"]),
		Result:            asString(st["result"]),
		Items:             items,
		Spells:            spells,
		PrimaryRune:       primRune,
	}
}

func enrichParticipantsMetrics(parts []SummonerMatchParticipant, durSec int) {
	enrichParticipantsMetricsWithTeams(parts, durSec, nil, nil)
}

func enrichParticipantsMetricsWithTeams(parts []SummonerMatchParticipant, durSec int, metaKills, metaDmg map[string]int) {
	if len(parts) == 0 {
		return
	}
	teamCounts := map[string]int{}
	teamKills := map[string]int{}
	teamDmg := map[string]int{}
	for i := range parts {
		tk := strings.ToUpper(parts[i].TeamKey)
		teamCounts[tk]++
		teamKills[tk] += parts[i].Kills
		teamDmg[tk] += parts[i].Damage
	}
	for tk, k := range metaKills {
		if k > teamKills[tk] {
			teamKills[tk] = k
		}
	}
	for tk, d := range metaDmg {
		if d > teamDmg[tk] {
			teamDmg[tk] = d
		}
	}

	mins := math.Max(1.0, float64(durSec)/60.0)
	mvpIdx, svpIdx := -1, -1
	bestWinOp, bestLoseOp := -1.0, -1.0

	for i := range parts {
		p := &parts[i]
		tk := strings.ToUpper(p.TeamKey)
		// Only derive team ratios when full team data or team summary metadata is present
		hasTeamContext := teamCounts[tk] >= 2 || (metaKills != nil && metaKills[tk] > 0)
		if hasTeamContext && p.KillParticipation <= 0 && teamKills[tk] > 0 {
			kp := math.Round(float64(p.Kills+p.Assists)*1000.0/float64(teamKills[tk])) / 10.0
			if kp > 100.0 {
				kp = 100.0
			}
			p.KillParticipation = kp
		}
		if (teamCounts[tk] >= 2 || (metaDmg != nil && metaDmg[tk] > 0)) && p.DamageShare <= 0 && teamDmg[tk] > 0 {
			ds := math.Round(float64(p.Damage)*1000.0/float64(teamDmg[tk])) / 10.0
			if ds > 100.0 {
				ds = 100.0
			}
			p.DamageShare = ds
		}
		p.CsPerMin = math.Round(float64(p.CS)*10.0/mins) / 10.0
		p.DamagePerMin = int(math.Round(float64(p.Damage) / mins))
		p.GoldPerMin = int(math.Round(float64(p.Gold) / mins))

		if len(parts) >= 2 {
			if strings.EqualFold(p.Result, "WIN") && p.OpScore > bestWinOp {
				bestWinOp = p.OpScore
				mvpIdx = i
			} else if strings.EqualFold(p.Result, "LOSE") && p.OpScore > bestLoseOp {
				bestLoseOp = p.OpScore
				svpIdx = i
			}
		} else {
			if strings.EqualFold(p.Result, "WIN") && p.OpScoreRank == 1 {
				p.IsMvp = true
			} else if strings.EqualFold(p.Result, "LOSE") && p.OpScoreRank == 1 {
				p.IsSvp = true
			}
		}
	}
	if mvpIdx >= 0 && !parts[mvpIdx].IsMvp {
		parts[mvpIdx].IsMvp = true
	}
	if svpIdx >= 0 {
		parts[svpIdx].IsSvp = true
	}
}

func resolveTierBaselineMMR(tier, division string, lp int) float64 {
	t := strings.ToUpper(strings.TrimSpace(tier))
	base := 1350.0
	switch {
	case strings.Contains(t, "CHALLENGER") || strings.Contains(t, "王者"):
		base = 2750
	case strings.Contains(t, "GRANDMASTER") || strings.Contains(t, "宗师"):
		base = 2480
	case strings.Contains(t, "MASTER") || strings.Contains(t, "大师"):
		base = 2220
	case strings.Contains(t, "DIAMOND") || strings.Contains(t, "钻石"):
		base = 1920
	case strings.Contains(t, "EMERALD") || strings.Contains(t, "翡翠"):
		base = 1710
	case strings.Contains(t, "PLATINUM") || strings.Contains(t, "铂金"):
		base = 1530
	case strings.Contains(t, "GOLD") || strings.Contains(t, "黄金"):
		base = 1360
	case strings.Contains(t, "SILVER") || strings.Contains(t, "白银"):
		base = 1210
	case strings.Contains(t, "BRONZE") || strings.Contains(t, "黄铜"):
		base = 1060
	case strings.Contains(t, "IRON") || strings.Contains(t, "黑铁"):
		base = 920
	}
	div := strings.ToUpper(strings.TrimSpace(division))
	divOff := 0.0
	switch div {
	case "I", "1":
		divOff = 90
	case "II", "2":
		divOff = 50
	case "III", "3":
		divOff = 20
	}
	lpBoost := math.Max(0, math.Min(260, float64(lp)*0.4))
	return base + divOff + lpBoost
}

func computeSummonerProfileStats(out *SummonerProfileResponse) {
	if out == nil {
		return
	}
	baseline := 1350.0
	if len(out.Ranks) > 0 {
		solo := out.Ranks[0]
		for _, r := range out.Ranks {
			if strings.Contains(r.QueueType, "单双") {
				solo = r
				break
			}
		}
		baseline = resolveTierBaselineMMR(solo.Tier, solo.Division, solo.LP)
	}

	var valid []SummonerMatchEntry
	for _, m := range out.RecentMatches {
		if !strings.EqualFold(m.Result, "REMAKE") {
			valid = append(valid, m)
		}
	}

	winRate, avgKda, avgOp := 50.0, 2.5, 9.0
	isTenScale := false
	streak := 0
	if n := len(valid); n > 0 {
		wins, sumK, sumD, sumA := 0, 0, 0, 0
		sumOp, sumKp, kpCnt, sumDmgSh, dmgCnt, sumCsM, sumVis := 0.0, 0.0, 0, 0.0, 0, 0.0, 0.0
		sumDpm, sumGpm, mvpCnt, svpCnt, opCnt := 0, 0, 0, 0, 0
		maxOp := 0.0
		lobbySum, lobbyCnt := 0.0, 0
		for _, m := range valid {
			f := m.Focus
			if strings.EqualFold(m.Result, "WIN") {
				wins++
			}
			sumK += f.Kills
			sumD += f.Deaths
			sumA += f.Assists
			if f.OpScore > 0 {
				sumOp += f.OpScore
				opCnt++
				if f.OpScore > maxOp {
					maxOp = f.OpScore
				}
			}
			if f.KillParticipation > 0 {
				sumKp += f.KillParticipation
				kpCnt++
			}
			if f.DamageShare > 0 {
				sumDmgSh += f.DamageShare
				dmgCnt++
			}
			sumCsM += f.CsPerMin
			sumDpm += f.DamagePerMin
			sumGpm += f.GoldPerMin
			sumVis += float64(f.VisionScore)
			if f.IsMvp {
				mvpCnt++
			}
			if f.IsSvp {
				svpCnt++
			}
			if m.AverageTier != "" && (strings.Contains(m.GameType, "RANKED") || strings.Contains(m.GameType, "排位")) {
				tp := strings.Fields(m.AverageTier)
				tName := tp[0]
				tDiv := ""
				if len(tp) > 1 {
					tDiv = tp[1]
				}
				lobbySum += resolveTierBaselineMMR(tName, tDiv, 50)
				lobbyCnt++
			}
		}
		if opCnt > 0 && maxOp <= 10.5 {
			isTenScale = true
		}
		if lobbyCnt >= 2 {
			lobbyAvg := lobbySum / float64(lobbyCnt)
			if lobbyAvg > baseline {
				baseline = baseline*0.35 + lobbyAvg*0.65
			}
		}
		firstWin := strings.EqualFold(valid[0].Result, "WIN")
		for _, m := range valid {
			w := strings.EqualFold(m.Result, "WIN")
			if w == firstWin {
				if firstWin {
					streak++
				} else {
					streak--
				}
			} else {
				break
			}
		}
		winRate = roundPct(float64(wins) * 100.0 / float64(n))
		denD := math.Max(1.0, float64(sumD))
		avgKda = round2(float64(sumK+sumA) / denD)
		if opCnt > 0 {
			avgOp = math.Round((sumOp/float64(opCnt))*10.0) / 10.0
		} else if isTenScale {
			avgOp = 5.0
		}

		out.RecentWinRate = winRate
		out.AvgKdaRatio = avgKda
		out.AvgKdaLine = fmt.Sprintf("%.1f / %.1f / %.1f", float64(sumK)/float64(n), float64(sumD)/float64(n), float64(sumA)/float64(n))
		out.AvgOpScore = avgOp
		if kpCnt > 0 {
			out.AvgKp = math.Round((sumKp/float64(kpCnt))*10.0) / 10.0
		}
		if dmgCnt > 0 {
			out.AvgDmgShare = math.Round((sumDmgSh/float64(dmgCnt))*10.0) / 10.0
		}
		out.AvgCsPerMin = math.Round((sumCsM/float64(n))*10.0) / 10.0
		out.AvgDpm = sumDpm / n
		out.AvgGpm = sumGpm / n
		out.AvgVision = math.Round((sumVis/float64(n))*10.0) / 10.0
		out.MvpCount = mvpCnt
		out.SvpCount = svpCnt
		out.CurrentStreak = streak
	} else {
		out.RecentWinRate = 50.0
		out.AvgKdaRatio = 2.5
		out.AvgKdaLine = "0.0 / 0.0 / 0.0"
		out.AvgOpScore = 9.0
	}

	opDelta := (avgOp - 9.2) * 18.0
	if isTenScale {
		opDelta = (avgOp - 5.2) * 28.0
	}
	formDelta := (winRate-50.0)*3.8 + opDelta + float64(streak)*16.0 + math.Max(-1.5, math.Min(4.0, avgKda-2.4))*20.0
	formDelta = math.Max(-240, math.Min(320, formDelta))
	finalElo := math.Round(math.Max(750, math.Min(3200, baseline+formDelta)))
	out.EstimatedMmr = int(finalElo)
	switch {
	case finalElo >= 2450:
		out.MmrGrade = "S+"
	case finalElo >= 2100:
		out.MmrGrade = "S"
	case finalElo >= 1800:
		out.MmrGrade = "A"
	case finalElo >= 1520:
		out.MmrGrade = "B"
	case finalElo >= 1280:
		out.MmrGrade = "C"
	default:
		out.MmrGrade = "D"
	}
	switch {
	case finalElo >= 2650:
		out.MmrTierHint = "最强王者水准"
	case finalElo >= 2420:
		out.MmrTierHint = "傲世宗师水准"
	case finalElo >= 2180:
		out.MmrTierHint = "超凡大师水准"
	case finalElo >= 1880:
		out.MmrTierHint = "璀璨钻石水准"
	case finalElo >= 1680:
		out.MmrTierHint = "流光翡翠水准"
	case finalElo >= 1500:
		out.MmrTierHint = "华贵铂金水准"
	case finalElo >= 1330:
		out.MmrTierHint = "荣耀黄金水准"
	case finalElo >= 1180:
		out.MmrTierHint = "不屈白银水准"
	default:
		out.MmrTierHint = "黄铜及以下水准"
	}
}

// ServeImageProxy caches and serves trusted Riot Data Dragon & OP.GG CDN assets.
func (s *Service) ServeImageProxy(w http.ResponseWriter, r *http.Request) {
	rawURL := strings.TrimSpace(r.URL.Query().Get("u"))
	parsed, err := url.Parse(rawURL)
	if err != nil || !isAllowedMetaImageURL(parsed) {
		http.Error(w, "forbidden image host", http.StatusForbidden)
		return
	}
	norm := parsed.String()
	key := hashKey(norm)

	if s.cfg.CacheDir != "" {
		binPath := filepath.Join(s.cfg.CacheDir, "images", key+".bin")
		ctPath := filepath.Join(s.cfg.CacheDir, "images", key+".ct")
		if info, err := os.Stat(binPath); err == nil && time.Since(info.ModTime()) < metaImgCacheTTL {
			if data, err := os.ReadFile(binPath); err == nil && len(data) > 0 {
				ct := "image/png"
				if ctb, err := os.ReadFile(ctPath); err == nil && len(ctb) > 0 {
					ct = string(ctb)
				}
				w.Header().Set("Content-Type", ct)
				w.Header().Set("Cache-Control", "public, max-age=86400")
				_, _ = w.Write(data)
				return
			}
		}
	}

	req, err := http.NewRequestWithContext(r.Context(), http.MethodGet, norm, nil)
	if err != nil {
		http.Error(w, "invalid url", http.StatusBadRequest)
		return
	}
	req.Header.Set("User-Agent", "Mozilla/5.0")
	resp, err := s.httpClient.Do(req)
	if err != nil || resp.StatusCode != http.StatusOK {
		if resp != nil {
			resp.Body.Close()
		}
		http.Error(w, "upstream image unavailable", http.StatusBadGateway)
		return
	}
	defer resp.Body.Close()
	data, err := io.ReadAll(io.LimitReader(resp.Body, 8<<20))
	if err != nil || len(data) == 0 {
		http.Error(w, "empty upstream image", http.StatusBadGateway)
		return
	}
	ct := resp.Header.Get("Content-Type")
	if ct == "" {
		ct = "image/png"
	}
	if s.cfg.CacheDir != "" {
		_ = os.WriteFile(filepath.Join(s.cfg.CacheDir, "images", key+".bin"), data, 0o600)
		_ = os.WriteFile(filepath.Join(s.cfg.CacheDir, "images", key+".ct"), []byte(ct), 0o600)
	}
	w.Header().Set("Content-Type", ct)
	w.Header().Set("Cache-Control", "public, max-age=86400")
	_, _ = w.Write(data)
}

func isAllowedMetaImageURL(u *url.URL) bool {
	if u == nil || (u.Scheme != "https" && u.Scheme != "http") {
		return false
	}
	h := strings.ToLower(u.Hostname())
	return h == "ddragon.leagueoflegends.com" ||
		h == "opgg-static.akamaized.net" ||
		h == "c-tft-api.op.gg" ||
		h == "static.metatft.com" ||
		h == "cdn.metatft.com" ||
		h == "raw.communitydragon.org" ||
		h == "cdragon.leagueoflegends.com" ||
		h == "game.gtimg.cn" ||
		h == "s-qwer.op.gg" ||
		h == "s-lol-web.op.gg" ||
		h == "127.0.0.1" ||
		h == "localhost"
}

func (s *Service) simpleGET(ctx context.Context, rawURL string) ([]byte, error) {
	req, err := http.NewRequestWithContext(ctx, http.MethodGet, rawURL, nil)
	if err != nil {
		return nil, err
	}
	req.Header.Set("User-Agent", "RuneterraVault/1.0.0")
	req.Header.Set("Accept", "application/json")
	resp, err := s.httpClient.Do(req)
	if err != nil {
		return nil, err
	}
	defer resp.Body.Close()
	b, err := io.ReadAll(io.LimitReader(resp.Body, 16<<20))
	if err != nil {
		return nil, err
	}
	if resp.StatusCode != http.StatusOK {
		return nil, fmt.Errorf("http %d on %s", resp.StatusCode, rawURL)
	}
	return b, nil
}

func (s *Service) opggGET(ctx context.Context, rawURL string) ([]byte, error) {
	req, err := http.NewRequestWithContext(ctx, http.MethodGet, rawURL, nil)
	if err != nil {
		return nil, err
	}
	req.Header.Set("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) RuneterraVault/1.0.0")
	req.Header.Set("Accept", "application/json")
	resp, err := s.httpClient.Do(req)
	if err != nil {
		return nil, err
	}
	defer resp.Body.Close()
	b, err := io.ReadAll(io.LimitReader(resp.Body, 8<<20))
	if err != nil {
		return nil, err
	}
	if resp.StatusCode != http.StatusOK {
		return nil, fmt.Errorf("opgg http %d on %s", resp.StatusCode, rawURL)
	}
	return b, nil
}

func (s *Service) htmlGET(ctx context.Context, rawURL string) ([]byte, error) {
	req, err := http.NewRequestWithContext(ctx, http.MethodGet, rawURL, nil)
	if err != nil {
		return nil, err
	}
	req.Header.Set("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/134.0.0.0 Safari/537.36")
	req.Header.Set("Accept", "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8")
	req.Header.Set("Accept-Language", "zh-CN,zh;q=0.9,en;q=0.8")
	resp, err := s.httpClient.Do(req)
	if err != nil {
		return nil, err
	}
	defer resp.Body.Close()
	b, err := io.ReadAll(io.LimitReader(resp.Body, 16<<20))
	if err != nil {
		return nil, err
	}
	if resp.StatusCode != http.StatusOK {
		return nil, fmt.Errorf("html http %d on %s", resp.StatusCode, rawURL)
	}
	return b, nil
}

func (s *Service) readDiskJSON(rel string, maxAge time.Duration, dst any) bool {
	if s.cfg.CacheDir == "" {
		return false
	}
	p := filepath.Join(s.cfg.CacheDir, rel)
	info, err := os.Stat(p)
	if err != nil || (maxAge > 0 && time.Since(info.ModTime()) > maxAge) {
		return false
	}
	b, err := os.ReadFile(p)
	if err != nil {
		return false
	}
	return json.Unmarshal(b, dst) == nil
}

func (s *Service) writeDiskJSON(rel string, v any) error {
	if s.cfg.CacheDir == "" {
		return nil
	}
	p := filepath.Join(s.cfg.CacheDir, rel)
	if err := os.MkdirAll(filepath.Dir(p), 0o700); err != nil {
		return err
	}
	b, err := json.Marshal(v)
	if err != nil {
		return err
	}
	tmp := p + ".tmp"
	if err := os.WriteFile(tmp, b, 0o600); err != nil {
		return err
	}
	return os.Rename(tmp, p)
}

func hashKey(v string) string {
	h := sha256.Sum256([]byte(v))
	return hex.EncodeToString(h[:16])
}

func normalizeRegion(r string) string {
	low := strings.ToLower(strings.TrimSpace(r))
	if _, ok := regionLabelMap[low]; ok {
		return low
	}
	return "global"
}

func normalizeMode(m string) string {
	low := strings.ToLower(strings.TrimSpace(m))
	switch low {
	case "mayhem", "kiwi", "aram-mayhem", "aram_mayhem":
		return "aram_mayhem"
	case "ranked", "aram", "arena", "urf", "nexus_blitz":
		return low
	default:
		return "ranked"
	}
}

func normalizeTierFilter(t string) string {
	low := strings.ToLower(strings.TrimSpace(t))
	if _, ok := tierLabelMap[low]; ok {
		return low
	}
	return "emerald_plus"
}

func normalizePosition(p string) string {
	low := strings.ToLower(strings.TrimSpace(p))
	switch low {
	case "top":
		return "top"
	case "jungle", "jng", "jug":
		return "jungle"
	case "mid", "middle":
		return "mid"
	case "adc", "bot", "bottom":
		return "adc"
	case "support", "sup", "utility":
		return "support"
	case "none":
		return "none"
	default:
		return "all"
	}
}

func roundPct(v float64) float64 {
	return float64(int(v*10+0.5)) / 10.0
}

func round2(v float64) float64 {
	return float64(int(v*100+0.5)) / 100.0
}

func asMap(v any) map[string]any {
	if m, ok := v.(map[string]any); ok {
		return m
	}
	return nil
}

func asSlice(v any) []any {
	if s, ok := v.([]any); ok {
		return s
	}
	return nil
}

func asString(v any) string {
	if s, ok := v.(string); ok {
		return s
	}
	if v == nil {
		return ""
	}
	return fmt.Sprintf("%v", v)
}

func asInt(v any) int {
	switch x := v.(type) {
	case float64:
		return int(x)
	case int:
		return x
	case int64:
		return int(x)
	case string:
		i, _ := strconv.Atoi(x)
		return i
	default:
		return 0
	}
}

func asFloat(v any) float64 {
	switch x := v.(type) {
	case float64:
		return x
	case int:
		return float64(x)
	case int64:
		return float64(x)
	case string:
		f, _ := strconv.ParseFloat(x, 64)
		return f
	default:
		return 0
	}
}

func asBool(v any) bool {
	switch x := v.(type) {
	case bool:
		return x
	case string:
		return strings.EqualFold(x, "true") || x == "1"
	case float64:
		return x != 0
	case int:
		return x != 0
	default:
		return false
	}
}

func nonNilSlice[T any](s []T) []T {
	if s == nil {
		return make([]T, 0)
	}
	return s
}

func sanitizeBuildSlice(in []BuildOption) []BuildOption {
	out := nonNilSlice(in)
	for i := range out {
		out[i].Items = nonNilSlice(out[i].Items)
	}
	return out
}

func sanitizeTierListResponse(out *TierListResponse) *TierListResponse {
	if out == nil {
		return nil
	}
	out.Items = nonNilSlice(out.Items)
	for i := range out.Items {
		out.Items[i].AllPositions = nonNilSlice(out.Items[i].AllPositions)
		out.Items[i].Counters = nonNilSlice(out.Items[i].Counters)
	}
	return out
}

func sanitizeChampionAnalytics(out *ChampionAnalyticsResponse) *ChampionAnalyticsResponse {
	if out == nil {
		return nil
	}
	out.Encyclopedia.Tags = nonNilSlice(out.Encyclopedia.Tags)
	out.Encyclopedia.TagsZh = nonNilSlice(out.Encyclopedia.TagsZh)
	out.Encyclopedia.AllyTips = nonNilSlice(out.Encyclopedia.AllyTips)
	out.Encyclopedia.EnemyTips = nonNilSlice(out.Encyclopedia.EnemyTips)
	out.Encyclopedia.Spells = nonNilSlice(out.Encyclopedia.Spells)
	out.Positions = nonNilSlice(out.Positions)
	out.StarterItems = sanitizeBuildSlice(out.StarterItems)
	out.Boots = sanitizeBuildSlice(out.Boots)
	out.CoreItems = sanitizeBuildSlice(out.CoreItems)
	out.LastItems = nonNilSlice(out.LastItems)
	out.PrismItems = sanitizeBuildSlice(out.PrismItems)
	out.SummonerSpells = sanitizeBuildSlice(out.SummonerSpells)
	out.Runes = nonNilSlice(out.Runes)
	for i := range out.Runes {
		out.Runes[i].PrimaryRunes = nonNilSlice(out.Runes[i].PrimaryRunes)
		out.Runes[i].SecondaryRunes = nonNilSlice(out.Runes[i].SecondaryRunes)
		out.Runes[i].StatShards = nonNilSlice(out.Runes[i].StatShards)
	}
	out.Skills = nonNilSlice(out.Skills)
	for i := range out.Skills {
		out.Skills[i].MasteryOrder = nonNilSlice(out.Skills[i].MasteryOrder)
		out.Skills[i].Order = nonNilSlice(out.Skills[i].Order)
	}
	out.CountersEasy = nonNilSlice(out.CountersEasy)
	out.CountersHard = nonNilSlice(out.CountersHard)
	out.Synergies = nonNilSlice(out.Synergies)
	out.Trends = nonNilSlice(out.Trends)
	out.GameLengths = nonNilSlice(out.GameLengths)
	out.RegionComparisons = nonNilSlice(out.RegionComparisons)
	out.Augments = nonNilSlice(out.Augments)
	out.Skins = nonNilSlice(out.Skins)
	out.Leaderboard = nonNilSlice(out.Leaderboard)
	return out
}

func sanitizeSummonerMatch(out *SummonerMatchEntry) *SummonerMatchEntry {
	if out == nil {
		return nil
	}
	out.Focus.Items = nonNilSlice(out.Focus.Items)
	out.Focus.Spells = nonNilSlice(out.Focus.Spells)
	out.Participants = nonNilSlice(out.Participants)
	for i := range out.Participants {
		out.Participants[i].Items = nonNilSlice(out.Participants[i].Items)
		out.Participants[i].Spells = nonNilSlice(out.Participants[i].Spells)
	}
	return out
}

func sanitizeSummonerProfile(out *SummonerProfileResponse) *SummonerProfileResponse {
	if out == nil {
		return nil
	}
	out.Ranks = nonNilSlice(out.Ranks)
	out.TopChampions = nonNilSlice(out.TopChampions)
	out.RecentMatches = nonNilSlice(out.RecentMatches)
	for i := range out.RecentMatches {
		sanitizeSummonerMatch(&out.RecentMatches[i])
	}
	return out
}
