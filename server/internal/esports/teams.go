package esports

import (
	"context"
	"fmt"
	"math"
	"sort"
	"strings"
	"time"
)

// ClubSummary represents a LoL Esports club/organization with Worlds & MSI achievements.
type ClubSummary struct {
	ID                string          `json:"id"`
	Name              string          `json:"name"`
	Short             string          `json:"short"`
	DisplayName       string          `json:"display_name"`
	Region            string          `json:"region"`
	RegionZh          string          `json:"region_zh"`
	Location          string          `json:"location,omitempty"`
	LogoURL           string          `json:"logo_url,omitempty"`
	WorldsTitles      int             `json:"worlds_titles"`
	MsiTitles         int             `json:"msi_titles"`
	Appearances       int             `json:"appearances"`
	BestFinishNumber  int             `json:"best_finish_number"`
	BestHonorLabel    string          `json:"best_honor_label"`
	IsDisbanded       bool            `json:"is_disbanded"`
	RosterCount       int             `json:"roster_count"`
	Honors            []HonorItem     `json:"honors"`
	ActiveRoster      []PlayerSummary `json:"active_roster"`
	SortScore         int             `json:"-"`
}

// ClubsDirectoryResponse is returned by GET /api/v1/esports/teams.
type ClubsDirectoryResponse struct {
	UpdatedAt    string        `json:"updated_at"`
	DataSource   string        `json:"data_source"`
	Total        int           `json:"total"`
	RegionFacets []string      `json:"region_facets"`
	Items        []ClubSummary `json:"items"`
}

// ClubTournamentRecord captures one Worlds or MSI participation entry for a club.
type ClubTournamentRecord struct {
	OverviewPage  string `json:"overview_page"`
	EventType     string `json:"event_type"`
	Code          string `json:"code"`
	Name          string `json:"name"`
	Year          int    `json:"year"`
	Place         string `json:"place"`
	PlaceLabel    string `json:"place_label"`
	PlaceNumber   int    `json:"place_number"`
	PrizeUsd      string `json:"prize_usd,omitempty"`
	RosterSummary string `json:"roster_summary,omitempty"`
}

// ClubDetailResponse is returned by GET /api/v1/esports/team.
type ClubDetailResponse struct {
	Summary       ClubSummary            `json:"summary"`
	Coach         string                 `json:"coach,omitempty"`
	Twitter       string                 `json:"twitter,omitempty"`
	Youtube       string                 `json:"youtube,omitempty"`
	Honors        []HonorItem            `json:"honors"`
	History       []ClubTournamentRecord `json:"history"`
	Roster        []PlayerSummary        `json:"roster"`
	RecentMatches []MatchEntry           `json:"recent_matches"`
	ChampionStats []ChampionPickStat     `json:"champion_stats"`
}

// GetTeams builds the authoritative directory of Worlds & MSI esports clubs.
func (s *Service) GetTeams(ctx context.Context, forceRefresh bool) (*ClubsDirectoryResponse, error) {
	const cacheRel = "teams/directory.json"
	if !forceRefresh {
		var cached ClubsDirectoryResponse
		if s.readDiskJSON(cacheRel, overviewSnapshotTTL, &cached) && len(cached.Items) > 0 {
			return &cached, nil
		}
	}

	res, err := s.doFlight("esports_teams", func() (any, error) {
		return s.buildTeamsDirectory(ctx, cacheRel)
	})
	if err != nil {
		var stale ClubsDirectoryResponse
		if s.readDiskJSON(cacheRel, 365*24*time.Hour, &stale) && len(stale.Items) > 0 {
			return &stale, nil
		}
		return nil, err
	}
	return res.(*ClubsDirectoryResponse), nil
}

func (s *Service) buildTeamsDirectory(ctx context.Context, cacheRel string) (*ClubsDirectoryResponse, error) {
	ov, err := s.GetOverview(ctx, false)
	if err != nil {
		return nil, err
	}

	// Collect all teams appearing in Worlds/MSI results & players
	rRows, _ := s.cargoQueryAll(ctx, cargoQueryParams{
		Tables: "TournamentResults=TR,Tournaments=T",
		JoinOn: "TR.OverviewPage=T.OverviewPage",
		Fields: "TR.OverviewPage,TR.Team,TR.Place,TR.Place_Number,TR.Prize_USD,T.League,T.Region",
		Where:  "(T.League='World Championship' OR T.League='Mid-Season Invitational')",
	})

	type clubAcc struct {
		summary    ClubSummary
		seenEvents map[string]bool
		seenHonors map[string]bool
		teamKeys   map[string]bool
	}
	clubs := map[string]*clubAcc{}
	allRawNames := map[string]bool{}

	ensureClub := func(rawTeam string) *clubAcc {
		disp := TranslateTeamName(rawTeam)
		key := strings.ToLower(strings.TrimSpace(disp))
		if key == "" {
			key = strings.ToLower(strings.TrimSpace(rawTeam))
		}
		if key == "" {
			return nil
		}
		allRawNames[rawTeam] = true
		if c, ok := clubs[key]; ok {
			c.teamKeys[rawTeam] = true
			return c
		}
		c := &clubAcc{
			summary: ClubSummary{
				ID:               rawTeam,
				Name:             rawTeam,
				Short:            disp,
				DisplayName:      disp,
				BestFinishNumber: 99,
				Honors:           make([]HonorItem, 0),
				ActiveRoster:     make([]PlayerSummary, 0),
			},
			seenEvents: make(map[string]bool),
			seenHonors: make(map[string]bool),
			teamKeys:   map[string]bool{rawTeam: true},
		}
		clubs[key] = c
		return c
	}

	// Map tournament lookup for years/codes
	edByBase := map[string]TournamentSummary{}
	for _, w := range ov.Worlds {
		edByBase[strings.ToLower(w.OverviewPage)] = w
	}
	for _, m := range ov.Msi {
		edByBase[strings.ToLower(m.OverviewPage)] = m
	}

	for _, r := range rRows {
		ovPage := strings.TrimSpace(r["OverviewPage"])
		league := strings.TrimSpace(r["League"])
		reg := strings.TrimSpace(r["Region"])
		if !IsOfficialWorldsOrMsiOverview(ovPage, league, reg) || isShowmatchSubpage(ovPage) {
			continue
		}
		team := strings.TrimSpace(r["Team"])
		if team == "" {
			continue
		}
		acc := ensureClub(team)
		if acc == nil {
			continue
		}
		base := BaseTournamentKey(ovPage)
		ed, hasEd := edByBase[strings.ToLower(base)]
		evType := EventTypeForLeague(league, ovPage)
		yr := 0
		code := evType
		if hasEd {
			yr = ed.Year
			code = ed.Code
		}
		if !acc.seenEvents[base] {
			acc.seenEvents[base] = true
			acc.summary.Appearances++
		}
		pNum := parsePlaceNum(r["Place_Number"], r["Place"])
		if pNum > 0 && pNum < acc.summary.BestFinishNumber {
			acc.summary.BestFinishNumber = pNum
		}
		if pNum > 0 && pNum <= 4 {
			hk := fmt.Sprintf("%s_%d", base, pNum)
			if !acc.seenHonors[hk] {
				acc.seenHonors[hk] = true
				if pNum == 1 {
					if evType == "MSI" {
						acc.summary.MsiTitles++
					} else {
						acc.summary.WorldsTitles++
					}
				}
				acc.summary.Honors = append(acc.summary.Honors, HonorItem{
					TournamentPage: base,
					EventType:      evType,
					Code:           code,
					Year:           yr,
					Title:          FormatHonorTitle(evType, yr, code, pNum, r["Place"], false),
					Team:           team,
					TeamZh:         acc.summary.DisplayName,
					PlaceNumber:    pNum,
					IsChampion:     pNum == 1,
				})
			}
		}
	}

	// Attach players from GetOverview directory to their club
	for _, pl := range ov.HotPlayers {
		t := strings.TrimSpace(pl.Team)
		if t == "" {
			continue
		}
		acc := ensureClub(t)
		if acc == nil {
			continue
		}
		if acc.summary.LogoURL == "" && pl.TeamLogoURL != "" {
			acc.summary.LogoURL = pl.TeamLogoURL
		}
		if acc.summary.Region == "" && pl.Region != "" {
			acc.summary.Region = pl.Region
			acc.summary.RegionZh = pl.RegionZh
		}
		if !pl.IsRetired && len(acc.summary.ActiveRoster) < 8 {
			acc.summary.ActiveRoster = append(acc.summary.ActiveRoster, pl)
		}
		acc.summary.RosterCount++
	}

	// Batch query Leaguepedia Teams table for official logos, short names, regions & disbanded status
	teamNames := mapKeys(allRawNames)
	riot := s.fetchRiotEsportsAssets(ctx)
	logos := s.fetchTeamLogos(ctx, teamNames)
	for k, v := range riot.TeamLogos {
		if _, ok := logos[k]; !ok {
			logos[k] = v
		}
	}

	// Also fetch Short/Region/Location/IsDisbanded in chunks
	teamMetaMap := map[string]map[string]string{}
	for start := 0; start < len(teamNames); start += 40 {
		end := start + 40
		if end > len(teamNames) {
			end = len(teamNames)
		}
		quoted := make([]string, 0, end-start)
		for _, tn := range teamNames[start:end] {
			quoted = append(quoted, "'"+escapeCargoStr(tn)+"'")
		}
		inList := strings.Join(quoted, ",")
		tRows, err := s.cargoQuery(ctx, cargoQueryParams{
			Tables: "Teams",
			Fields: "Name,OverviewPage,Short,Region,Location,Image,IsDisbanded",
			Where:  fmt.Sprintf("Name IN (%s) OR OverviewPage IN (%s)", inList, inList),
			Limit:  80,
		})
		if err != nil {
			continue
		}
		for _, r := range tRows {
			if n := strings.ToLower(strings.TrimSpace(r["Name"])); n != "" {
				teamMetaMap[n] = r
			}
			if ovp := strings.ToLower(strings.TrimSpace(r["OverviewPage"])); ovp != "" {
				teamMetaMap[ovp] = r
			}
		}
	}

	regionSet := map[string]bool{}
	items := make([]ClubSummary, 0, len(clubs))
	for _, acc := range clubs {
		c := acc.summary
		for tk := range acc.teamKeys {
			lk := strings.ToLower(tk)
			if c.LogoURL == "" {
				c.LogoURL = logos[lk]
			}
			if meta := teamMetaMap[lk]; meta != nil {
				if c.LogoURL == "" && meta["Image"] != "" {
					c.LogoURL = BuildFileProxyURL(meta["Image"])
				}
				if c.Region == "" && meta["Region"] != "" {
					c.Region = meta["Region"]
					c.RegionZh = TranslateRegion(meta["Region"])
				}
				if c.Location == "" && meta["Location"] != "" {
					c.Location = meta["Location"]
				}
				if meta["Short"] != "" && len(meta["Short"]) <= 8 {
					c.Short = meta["Short"]
				}
				if meta["IsDisbanded"] == "1" || strings.EqualFold(meta["IsDisbanded"], "Yes") {
					c.IsDisbanded = true
				}
			}
		}
		if c.RegionZh == "" {
			c.RegionZh = "国际俱乐部"
		} else {
			regionSet[c.RegionZh] = true
		}
		if c.BestFinishNumber < 99 {
			c.BestHonorLabel = FormatPlacementLabel(c.BestFinishNumber, "")
		} else {
			c.BestHonorLabel = "参赛俱乐部"
		}
		sort.Slice(c.Honors, func(i, j int) bool {
			if c.Honors[i].PlaceNumber != c.Honors[j].PlaceNumber {
				return c.Honors[i].PlaceNumber < c.Honors[j].PlaceNumber
			}
			return c.Honors[i].Year > c.Honors[j].Year
		})
		for i := range c.Honors {
			c.Honors[i].TeamLogoURL = c.LogoURL
		}
		c.SortScore = c.WorldsTitles*10000 + c.MsiTitles*4000 + c.Appearances*80 + len(c.ActiveRoster)*15
		if c.BestFinishNumber < 99 {
			c.SortScore += (10 - minZero(c.BestFinishNumber, 9)) * 40
		}
		items = append(items, c)
	}

	sort.Slice(items, func(i, j int) bool {
		if items[i].SortScore != items[j].SortScore {
			return items[i].SortScore > items[j].SortScore
		}
		return items[i].DisplayName < items[j].DisplayName
	})

	regions := make([]string, 0, len(regionSet))
	for r := range regionSet {
		regions = append(regions, r)
	}
	sort.Strings(regions)

	out := &ClubsDirectoryResponse{
		UpdatedAt:    time.Now().Format(time.RFC3339),
		DataSource:   "Leaguepedia Cargo Teams & Worlds/MSI Snapshots",
		Total:        len(items),
		RegionFacets: regions,
		Items:        items,
	}
	_ = s.writeDiskJSON(cacheRel, out)
	return out, nil
}

// GetTeamDetail resolves comprehensive tournament history, honors, roster, club BP stats & matches for one club.
func (s *Service) GetTeamDetail(ctx context.Context, teamID string) (*ClubDetailResponse, error) {
	id := strings.TrimSpace(teamID)
	if id == "" {
		return nil, fmt.Errorf("missing team id")
	}
	cacheRel := "teams/detail_" + hashKey(strings.ToLower(id)) + ".json"
	var cached ClubDetailResponse
	if s.readDiskJSON(cacheRel, tournamentRecentTTL, &cached) && cached.Summary.ID != "" {
		return &cached, nil
	}

	dir, err := s.GetTeams(ctx, false)
	if err != nil {
		return nil, err
	}
	var summary ClubSummary
	found := false
	for _, c := range dir.Items {
		if strings.EqualFold(c.ID, id) || strings.EqualFold(c.Name, id) || strings.EqualFold(c.DisplayName, id) || strings.EqualFold(c.Short, id) {
			summary = c
			found = true
			break
		}
	}
	if !found {
		return nil, fmt.Errorf("未找到战队俱乐部: %s", id)
	}

	ov, _ := s.GetOverview(ctx, false)
	edByBase := map[string]TournamentSummary{}
	var rosterPlayers []PlayerSummary
	if ov != nil {
		for _, w := range ov.Worlds {
			edByBase[strings.ToLower(w.OverviewPage)] = w
		}
		for _, m := range ov.Msi {
			edByBase[strings.ToLower(m.OverviewPage)] = m
		}
		for _, p := range ov.HotPlayers {
			if strings.EqualFold(p.Team, summary.Name) ||
				strings.EqualFold(p.TeamZh, summary.DisplayName) ||
				strings.EqualFold(TranslateTeamName(p.Team), summary.DisplayName) {
				rosterPlayers = append(rosterPlayers, p)
			}
		}
	}

	escaped := escapeCargoStr(summary.Name)
	dispEsc := escapeCargoStr(summary.DisplayName)
	teamWhere := fmt.Sprintf("(Team='%s' OR Team='%s')", escaped, dispEsc)

	// Query social/coach metadata
	var coach, twitter, youtube string
	if metaRows, err := s.cargoQuery(ctx, cargoQueryParams{
		Tables: "Teams",
		Fields: "Name,HeadCoach,Twitter,Youtube,Instagram",
		Where:  fmt.Sprintf("Name='%s' OR OverviewPage='%s'", escaped, escaped),
		Limit:  3,
	}); err == nil && len(metaRows) > 0 {
		coach = strings.TrimSpace(metaRows[0]["HeadCoach"])
		twitter = strings.TrimSpace(metaRows[0]["Twitter"])
		youtube = strings.TrimSpace(metaRows[0]["Youtube"])
	}

	// Tournament History from TournamentResults
	rRows, _ := s.cargoQueryAll(ctx, cargoQueryParams{
		Tables: "TournamentResults=TR,Tournaments=T",
		JoinOn: "TR.OverviewPage=T.OverviewPage",
		Fields: "TR.OverviewPage,TR.Place,TR.Place_Number,TR.Prize_USD,TR.RosterLinks,T.League,T.Region",
		Where:  fmt.Sprintf("(T.League='World Championship' OR T.League='Mid-Season Invitational') AND (TR.Team='%s' OR TR.Team='%s')", escaped, dispEsc),
	})
	_ = teamWhere

	histMap := map[string]ClubTournamentRecord{}
	for _, r := range rRows {
		ovp := strings.TrimSpace(r["OverviewPage"])
		if !IsOfficialWorldsOrMsiOverview(ovp, r["League"], r["Region"]) || isShowmatchSubpage(ovp) {
			continue
		}
		base := BaseTournamentKey(ovp)
		evType := EventTypeForLeague(r["League"], ovp)
		ed, ok := edByBase[strings.ToLower(base)]
		yr, name, code := 0, base, evType
		if ok {
			yr = ed.Year
			name = ed.NameZh
			code = ed.Code
		}
		pNum := parsePlaceNum(r["Place_Number"], r["Place"])
		rosterList := ParseDelimiterList(r["RosterLinks"])
		if prev, exists := histMap[strings.ToLower(base)]; !exists || (pNum > 0 && (prev.PlaceNumber == 0 || pNum < prev.PlaceNumber)) {
			histMap[strings.ToLower(base)] = ClubTournamentRecord{
				OverviewPage:  base,
				EventType:     evType,
				Code:          code,
				Name:          name,
				Year:          yr,
				Place:         strings.TrimSpace(r["Place"]),
				PlaceLabel:    FormatPlacementLabel(pNum, r["Place"]),
				PlaceNumber:   pNum,
				PrizeUsd:      strings.TrimSpace(r["Prize_USD"]),
				RosterSummary: strings.Join(rosterList, " · "),
			}
		}
	}
	history := make([]ClubTournamentRecord, 0, len(histMap))
	for _, h := range histMap {
		history = append(history, h)
	}
	sort.Slice(history, func(i, j int) bool { return history[i].Year > history[j].Year })

	// Recent Worlds/MSI series matches for this club
	matchRows, _ := s.cargoQueryAll(ctx, cargoQueryParams{
		Tables: "MatchSchedule=M,Tournaments=T",
		JoinOn: "M.OverviewPage=T.OverviewPage",
		Fields: "M.OverviewPage,M.Tab,M.MatchId,M.Team1,M.Team2,M.Team1Score,M.Team2Score,M.Winner,M.BestOf,M.DateTime_UTC,M.Round,M.VodHighlights,M.VodInterview,T.League,T.Region",
		Where: fmt.Sprintf("(T.League='World Championship' OR T.League='Mid-Season Invitational') AND (M.Team1='%s' OR M.Team2='%s' OR M.Team1='%s' OR M.Team2='%s')",
			escaped, escaped, dispEsc, dispEsc),
		OrderBy: "M.DateTime_UTC DESC",
	})
	var matches []MatchEntry
	for _, mr := range matchRows {
		if !IsOfficialWorldsOrMsiOverview(mr["OverviewPage"], mr["League"], mr["Region"]) {
			continue
		}
		t1 := TranslateTeamName(mr["Team1"])
		t2 := TranslateTeamName(mr["Team2"])
		if t1 == "" && t2 == "" {
			continue
		}
		base := BaseTournamentKey(mr["OverviewPage"])
		ed := edByBase[strings.ToLower(base)]
		vod := firstNonEmpty(mr["VodHighlights"], mr["VodInterview"])
		yt := vod
		if yt == "" {
			yt = BuildYouTubeVideoSearchURL(ed.Code, t1, "vs", t2)
		}
		matches = append(matches, MatchEntry{
			MatchID:         strings.TrimSpace(mr["MatchId"]),
			Tab:             firstNonEmpty(ed.Code, strings.TrimSpace(mr["Tab"])),
			Round:           strings.TrimSpace(firstNonEmpty(mr["Round"], mr["Tab"])),
			BestOf:          mr["BestOf"],
			Team1:           t1,
			Team1Zh:         t1,
			Team2:           t2,
			Team2Zh:         t2,
			Score1:          mr["Team1Score"],
			Score2:          mr["Team2Score"],
			Winner:          mr["Winner"],
			DateTimeUTC:     pickDateTime(mr),
			VodHighlightURL: vod,
			BilibiliURL:     BuildBilibiliVideoSearchURL(ed.Code, t1, "vs", t2),
			YouTubeURL:      yt,
		})
		if len(matches) >= 30 {
			break
		}
	}

	// Club Signature Champions across Worlds/MSI
	champMap := s.ensureChampions(ctx)
	gRows, _ := s.cargoQueryAll(ctx, cargoQueryParams{
		Tables: "ScoreboardGames=SG,Tournaments=T",
		JoinOn: "SG.OverviewPage=T.OverviewPage",
		Fields: "SG.Team1,SG.Team2,SG.Winner,SG.Team1Picks,SG.Team2Picks,SG.Team1Bans,SG.Team2Bans,T.League,T.Region",
		Where: fmt.Sprintf("(T.League='World Championship' OR T.League='Mid-Season Invitational') AND (SG.Team1='%s' OR SG.Team2='%s' OR SG.Team1='%s' OR SG.Team2='%s')",
			escaped, escaped, dispEsc, dispEsc),
	})
	type chAcc struct {
		ref         ChampionRef
		picks, wins int
	}
	chStats := map[string]*chAcc{}
	for _, gr := range gRows {
		t1 := TranslateTeamName(gr["Team1"])
		t2 := TranslateTeamName(gr["Team2"])
		win := strings.TrimSpace(gr["Winner"])
		var sidePicks []string
		sideWon := false
		if strings.EqualFold(gr["Team1"], summary.Name) || strings.EqualFold(t1, summary.DisplayName) {
			sidePicks = ParseCommaList(gr["Team1Picks"])
			sideWon = win == "1"
		} else if strings.EqualFold(gr["Team2"], summary.Name) || strings.EqualFold(t2, summary.DisplayName) {
			sidePicks = ParseCommaList(gr["Team2Picks"])
			sideWon = win == "2"
		}
		for _, cname := range sidePicks {
			ref := s.resolveChampionRef(champMap, cname)
			k := strings.ToLower(firstNonEmpty(ref.Key, ref.NameEn))
			acc := chStats[k]
			if acc == nil {
				acc = &chAcc{ref: ref}
				chStats[k] = acc
			}
			acc.picks++
			if sideWon {
				acc.wins++
			}
		}
	}
	champList := make([]ChampionPickStat, 0, len(chStats))
	totalTeamGames := maxInt(len(gRows), 1)
	for _, acc := range chStats {
		wr := math.Round(float64(acc.wins)*1000/float64(acc.picks)) / 10.0
		pres := math.Round(float64(acc.picks)*1000/float64(totalTeamGames)) / 10.0
		champList = append(champList, ChampionPickStat{
			Champion:    acc.ref,
			Picks:       acc.picks,
			Wins:        acc.wins,
			WinRate:     wr,
			PresencePct: pres,
		})
	}
	sort.Slice(champList, func(i, j int) bool {
		if champList[i].Picks != champList[j].Picks {
			return champList[i].Picks > champList[j].Picks
		}
		return champList[i].WinRate > champList[j].WinRate
	})
	if len(champList) > 20 {
		champList = champList[:20]
	}

	out := &ClubDetailResponse{
		Summary:       summary,
		Coach:         coach,
		Twitter:       twitter,
		Youtube:       youtube,
		Honors:        nonNilSliceEsports(summary.Honors),
		History:       nonNilSliceEsports(history),
		Roster:        nonNilSliceEsports(rosterPlayers),
		RecentMatches: nonNilSliceEsports(matches),
		ChampionStats: nonNilSliceEsports(champList),
	}
	_ = s.writeDiskJSON(cacheRel, out)
	return out, nil
}

func nonNilSliceEsports[T any](s []T) []T {
	if s == nil {
		return make([]T, 0)
	}
	return s
}

func minZero(a, b int) int {
	if a < b {
		return a
	}
	return b
}

func maxInt(a, b int) int {
	if a > b {
		return a
	}
	return b
}
