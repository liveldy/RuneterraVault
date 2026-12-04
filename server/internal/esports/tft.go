package esports

import (
	"compress/gzip"
	"context"
	"encoding/json"
	"fmt"
	"io"
	"net/http"
	"net/url"
	"regexp"
	"sort"
	"strconv"
	"strings"
	"time"
)

// TftStandingRow captures one player's placement and prize USD in a Liquipedia S-Tier TFT tournament.
type TftStandingRow struct {
	PlaceNumber int    `json:"place_number"`
	PlaceLabel  string `json:"place_label"`
	Player      string `json:"player"`
	Flag        string `json:"flag"`
	CountryZh   string `json:"country_zh"`
	Team        string `json:"team,omitempty"`
	PrizeUsd    string `json:"prize_usd,omitempty"`
	PrizeValue  int    `json:"-"`
}

// TftTournamentSummary describes one official international S-Tier TFT championship or Open event.
type TftTournamentSummary struct {
	Page         string `json:"page"`
	Name         string `json:"name"`
	ShortName    string `json:"short_name"`
	Series       string `json:"series,omitempty"`
	Year         int    `json:"year"`
	StartDate    string `json:"start_date,omitempty"`
	EndDate      string `json:"end_date,omitempty"`
	Location     string `json:"location,omitempty"`
	CountryZh    string `json:"country_zh,omitempty"`
	Patch        string `json:"patch,omitempty"`
	PrizePoolUSD string `json:"prizepool_usd,omitempty"`
	Participants int    `json:"participants,omitempty"`
	Champion     string `json:"champion,omitempty"`
	ChampFlag    string `json:"champion_flag,omitempty"`
	RunnerUp     string `json:"runner_up,omitempty"`
	RunnerFlag   string `json:"runner_flag,omitempty"`
	BilibiliURL  string `json:"bilibili_url,omitempty"`
	YouTubeURL   string `json:"youtube_url,omitempty"`
}

// TftPlayerRank aggregates global S-Tier TFT tournament performance for leaderboard players.
type TftPlayerRank struct {
	Rank        int    `json:"rank"`
	Player      string `json:"player"`
	Flag        string `json:"flag"`
	CountryZh   string `json:"country_zh"`
	Titles      int    `json:"titles"`
	Top4Count   int    `json:"top4_count"`
	Appearances int    `json:"appearances"`
	TotalPrize  int    `json:"total_prize"`
	LatestEvent string `json:"latest_event"`
}

// TftOverviewResponse is returned by GET /api/v1/esports/tft/overview.
type TftOverviewResponse struct {
	UpdatedAt   string                 `json:"updated_at"`
	DataSource  string                 `json:"data_source"`
	Tournaments []TftTournamentSummary `json:"tournaments"`
	TopPlayers  []TftPlayerRank        `json:"top_players"`
}

// TftTournamentDetailResponse is returned by GET /api/v1/esports/tft/tournament.
type TftTournamentDetailResponse struct {
	Summary   TftTournamentSummary `json:"summary"`
	Standings []TftStandingRow     `json:"standings"`
}

var (
	infoboxFieldRe  = regexp.MustCompile(`(?m)^\|([A-Za-z0-9_-]+)\s*=\s*(.*)$`)
	soloOpponentRe  = regexp.MustCompile(`\{\{SoloOpponent\|([^|}]+)(?:\|([^}]*))?\}\}`)
	yearFourDigitRe = regexp.MustCompile(`20\d{2}`)
)

func (s *Service) liquipediaTftGET(ctx context.Context, vals url.Values) ([]byte, error) {
	base := strings.TrimRight(s.cfg.LiquipediaTftAPIURL, "/")
	u := base + "?" + vals.Encode()
	req, err := http.NewRequestWithContext(ctx, http.MethodGet, u, nil)
	if err != nil {
		return nil, err
	}
	req.Header.Set("User-Agent", "RuneterraVault/1.0 (https://runeterravault.lmliheng.work)")
	req.Header.Set("Accept", "application/json")
	req.Header.Set("Accept-Encoding", "gzip")

	resp, err := s.cdnClient.Do(req)
	if err != nil {
		return nil, err
	}
	defer resp.Body.Close()

	var reader io.Reader = resp.Body
	if strings.EqualFold(resp.Header.Get("Content-Encoding"), "gzip") {
		gz, gerr := gzip.NewReader(resp.Body)
		if gerr == nil {
			defer gz.Close()
			reader = gz
		}
	}
	b, err := io.ReadAll(io.LimitReader(reader, 12<<20))
	if err != nil {
		return nil, err
	}
	if resp.StatusCode != http.StatusOK {
		return nil, fmt.Errorf("liquipedia tft http %d", resp.StatusCode)
	}
	return b, nil
}

func formatUSDString(v int) string {
	if v <= 0 {
		return ""
	}
	s := strconv.Itoa(v)
	var out []byte
	for i, c := range s {
		if i > 0 && (len(s)-i)%3 == 0 {
			out = append(out, ',')
		}
		out = append(out, byte(c))
	}
	return "$" + string(out)
}

func translateTftFlag(flag string) string {
	low := strings.ToLower(strings.TrimSpace(flag))
	switch low {
	case "cn", "china":
		return "中国"
	case "kr", "south korea":
		return "韩国"
	case "us", "usa":
		return "美国"
	case "tw":
		return "中国台湾"
	case "hk":
		return "中国香港"
	case "jp":
		return "日本"
	case "fr":
		return "法国"
	case "es":
		return "西班牙"
	case "de":
		return "德国"
	case "pl":
		return "波兰"
	case "vn":
		return "越南"
	case "th":
		return "泰国"
	case "br":
		return "巴西"
	case "uk", "gb":
		return "英国"
	case "ca":
		return "加拿大"
	case "au":
		return "澳大利亚"
	case "ph":
		return "菲律宾"
	case "":
		return "国际"
	default:
		return strings.ToUpper(low)
	}
}

func parseTftWikitextPage(title, wt string) (TftTournamentSummary, []TftStandingRow) {
	fields := map[string]string{}
	for _, m := range infoboxFieldRe.FindAllStringSubmatch(wt, -1) {
		k := strings.ToLower(strings.TrimSpace(m[1]))
		v := CleanWikitext(m[2])
		if v != "" {
			if _, exists := fields[k]; !exists {
				fields[k] = v
			}
		}
	}
	name := firstNonEmpty(fields["name"], strings.ReplaceAll(title, "_", " "))
	short := firstNonEmpty(fields["shortname"], fields["tickername"], name)
	sdate := fields["sdate"]
	edate := fields["edate"]
	if sdate == "" {
		sdate = fields["date"]
	}
	year := 0
	for _, cand := range []string{sdate, edate, fields["date"], title} {
		if ym := yearFourDigitRe.FindString(cand); ym != "" {
			year, _ = strconv.Atoi(ym)
			break
		}
	}
	prize := fields["prizepoolusd"]
	if prize != "" && !strings.HasPrefix(prize, "$") {
		prize = "$" + prize
	}
	country := fields["country"]
	city := fields["city"]
	loc := strings.Trim(strings.TrimSpace(city+" · "+country), " ·")
	partsCount, _ := strconv.Atoi(strings.ReplaceAll(fields["participants_number"], ",", ""))

	summary := TftTournamentSummary{
		Page:         title,
		Name:         name,
		ShortName:    short,
		Series:       fields["series"],
		Year:         year,
		StartDate:    sdate,
		EndDate:      edate,
		Location:     loc,
		CountryZh:    TranslateCountry(country),
		Patch:        fields["patch"],
		PrizePoolUSD: prize,
		Participants: partsCount,
		BilibiliURL:  BuildBilibiliVideoSearchURL("云顶之弈", short),
		YouTubeURL:   BuildYouTubeVideoSearchURL("TFT", short, "Finals"),
	}

	var standings []TftStandingRow
	rankCounter := 1
	// Split lines around {{Slot| to robustly capture multi-player tie slots too
	lines := strings.Split(wt, "{{Slot|")
	for i := 1; i < len(lines); i++ {
		chunk := lines[i]
		end := strings.Index(chunk, "}}\n")
		if end < 0 {
			end = len(chunk)
		}
		if end > 900 {
			end = 900
		}
		seg := chunk[:end]

		usd := 0
		if um := regexp.MustCompile(`usdprize=([0-9,]+)`).FindStringSubmatch(seg); len(um) == 2 {
			usd, _ = strconv.Atoi(strings.ReplaceAll(um[1], ",", ""))
		}
		if pm := regexp.MustCompile(`place=([0-9]+)`).FindStringSubmatch(seg); len(pm) == 2 {
			if explicitRank, err := strconv.Atoi(pm[1]); err == nil && explicitRank > 0 {
				rankCounter = explicitRank
			}
		}

		opps := soloOpponentRe.FindAllStringSubmatch(seg, -1)
		if len(opps) == 0 {
			continue
		}
		slotRank := rankCounter
		for _, om := range opps {
			playerName := strings.TrimSpace(om[1])
			if playerName == "" || strings.EqualFold(playerName, "TBD") {
				continue
			}
			extra := ""
			if len(om) >= 3 {
				extra = om[2]
			}
			flag, team := "", ""
			if fm := regexp.MustCompile(`flag=([a-zA-Z0-9_-]*)`).FindStringSubmatch(extra); len(fm) == 2 {
				flag = strings.ToLower(strings.TrimSpace(fm[1]))
			}
			if tm := regexp.MustCompile(`team=([^|}]+)`).FindStringSubmatch(extra); len(tm) == 2 {
				team = strings.TrimSpace(tm[1])
			}
			standings = append(standings, TftStandingRow{
				PlaceNumber: slotRank,
				PlaceLabel:  FormatPlacementLabel(slotRank, ""),
				Player:      playerName,
				Flag:        flag,
				CountryZh:   translateTftFlag(flag),
				Team:        team,
				PrizeUsd:    formatUSDString(usd),
				PrizeValue:  usd,
			})
			if len(standings) >= 64 {
				break
			}
		}
		rankCounter += len(opps)
		if len(standings) >= 64 {
			break
		}
	}

	if len(standings) >= 1 {
		summary.Champion = standings[0].Player
		summary.ChampFlag = standings[0].CountryZh
	}
	if len(standings) >= 2 {
		summary.RunnerUp = standings[1].Player
		summary.RunnerFlag = standings[1].CountryZh
	}
	return summary, nonNilSliceEsports(standings)
}

func isRelevantTftEventTitle(title string) bool {
	low := strings.ToLower(title)
	rejects := []string{"/statistics", "/tournaments", "esports", "open championship"}
	for _, r := range rejects {
		if strings.HasSuffix(low, r) || low == "tft open championship" {
			return false
		}
	}
	return true
}

// GetTftOverview fetches official international S-Tier TFT tournaments & top players via Liquipedia TFT API.
func (s *Service) GetTftOverview(ctx context.Context, forceRefresh bool) (*TftOverviewResponse, error) {
	const cacheRel = "tft_esports/overview.json"
	if !forceRefresh {
		var cached TftOverviewResponse
		if s.readDiskJSON(cacheRel, overviewSnapshotTTL, &cached) && len(cached.Tournaments) > 0 {
			return &cached, nil
		}
	}

	res, err := s.doFlight("tft_esports_overview", func() (any, error) {
		return s.buildTftOverview(ctx, cacheRel)
	})
	if err != nil {
		var stale TftOverviewResponse
		if s.readDiskJSON(cacheRel, 365*24*time.Hour, &stale) && len(stale.Tournaments) > 0 {
			return &stale, nil
		}
		return nil, err
	}
	return res.(*TftOverviewResponse), nil
}

func (s *Service) buildTftOverview(ctx context.Context, cacheRel string) (*TftOverviewResponse, error) {
	titlesSet := map[string]bool{}
	var orderedTitles []string
	addTitle := func(t string) {
		t = strings.TrimSpace(t)
		if t == "" || !isRelevantTftEventTitle(t) || titlesSet[t] {
			return
		}
		titlesSet[t] = true
		orderedTitles = append(orderedTitles, t)
	}

	// 1. Category:S-Tier_Tournaments
	vals := url.Values{
		"action":  {"query"},
		"list":    {"categorymembers"},
		"cmtitle": {"Category:S-Tier_Tournaments"},
		"cmlimit": {"150"},
		"format":  {"json"},
	}
	if raw, err := s.liquipediaTftGET(ctx, vals); err == nil {
		var catResp struct {
			Query struct {
				CategoryMembers []struct {
					Title string `json:"title"`
				} `json:"categorymembers"`
			} `json:"query"`
		}
		if json.Unmarshal(raw, &catResp) == nil {
			for _, m := range catResp.Query.CategoryMembers {
				addTitle(m.Title)
			}
		}
	}

	// 2. Search "Tacticians Crown" so newest Set Championships are always included
	sVals := url.Values{
		"action":   {"query"},
		"list":     {"search"},
		"srsearch": {"Tacticians Crown"},
		"srlimit":  {"16"},
		"format":   {"json"},
	}
	if raw, err := s.liquipediaTftGET(ctx, sVals); err == nil {
		var sr struct {
			Query struct {
				Search []struct {
					Title string `json:"title"`
				} `json:"search"`
			} `json:"query"`
		}
		if json.Unmarshal(raw, &sr) == nil {
			for _, m := range sr.Query.Search {
				addTitle(m.Title)
			}
		}
	}

	// Prioritize flagship global tournaments first in batching
	sort.SliceStable(orderedTitles, func(i, j int) bool {
		score := func(t string) int {
			low := strings.ToLower(t)
			s := 0
			if strings.Contains(low, "crown") || strings.Contains(low, "championship") || strings.Contains(low, "open") {
				s += 100
			}
			if strings.Contains(low, "2026") || strings.Contains(low, "2025") || strings.Contains(low, "paris") || strings.Contains(low, "macao") {
				s += 50
			}
			return s
		}
		si, sj := score(orderedTitles[i]), score(orderedTitles[j])
		if si != sj {
			return si > sj
		}
		return orderedTitles[i] > orderedTitles[j]
	})
	if len(orderedTitles) > 42 {
		orderedTitles = orderedTitles[:42]
	}

	type playerAcc struct {
		rank TftPlayerRank
	}
	playerAgg := map[string]*playerAcc{}
	var summaries []TftTournamentSummary

	for start := 0; start < len(orderedTitles); start += 40 {
		if start > 0 {
			time.Sleep(1500 * time.Millisecond)
		}
		end := start + 40
		if end > len(orderedTitles) {
			end = len(orderedTitles)
		}
		qVals := url.Values{
			"action":  {"query"},
			"titles":  {strings.Join(orderedTitles[start:end], "|")},
			"prop":    {"revisions"},
			"rvprop":  {"content"},
			"rvslots": {"main"},
			"format":  {"json"},
		}
		raw, err := s.liquipediaTftGET(ctx, qVals)
		if err != nil {
			continue
		}
		var pResp struct {
			Query struct {
				Pages map[string]struct {
					Title     string `json:"title"`
					Missing   any    `json:"missing"`
					Revisions []struct {
						Slots struct {
							Main struct {
								Star string `json:"*"`
							} `json:"main"`
						} `json:"slots"`
					} `json:"revisions"`
				} `json:"pages"`
			} `json:"query"`
		}
		if json.Unmarshal(raw, &pResp) != nil {
			continue
		}
		for _, pg := range pResp.Query.Pages {
			if pg.Missing != nil || len(pg.Revisions) == 0 {
				continue
			}
			wt := pg.Revisions[0].Slots.Main.Star
			if !strings.Contains(wt, "Infobox") && !strings.Contains(wt, "PrizePool") {
				continue
			}
			sum, rows := parseTftWikitextPage(pg.Title, wt)
			// Cache tournament detail immediately so opening it is instant
			detail := &TftTournamentDetailResponse{
				Summary:   sum,
				Standings: rows,
			}
			_ = s.writeDiskJSON("tft_esports/detail_"+hashKey(strings.ToLower(pg.Title))+".json", detail)

			summaries = append(summaries, sum)
			for _, st := range rows {
				pk := strings.ToLower(st.Player)
				pa := playerAgg[pk]
				if pa == nil {
					pa = &playerAcc{
						rank: TftPlayerRank{
							Player:    st.Player,
							Flag:      st.Flag,
							CountryZh: st.CountryZh,
						},
					}
					playerAgg[pk] = pa
				}
				pa.rank.Appearances++
				pa.rank.TotalPrize += st.PrizeValue
				if st.PlaceNumber == 1 {
					pa.rank.Titles++
				}
				if st.PlaceNumber > 0 && st.PlaceNumber <= 4 {
					pa.rank.Top4Count++
				}
				if pa.rank.LatestEvent == "" || sum.Year >= 2024 {
					pa.rank.LatestEvent = sum.ShortName
				}
				if pa.rank.Flag == "" && st.Flag != "" {
					pa.rank.Flag = st.Flag
					pa.rank.CountryZh = st.CountryZh
				}
			}
		}
	}

	sort.Slice(summaries, func(i, j int) bool {
		if summaries[i].Year != summaries[j].Year {
			return summaries[i].Year > summaries[j].Year
		}
		if summaries[i].StartDate != summaries[j].StartDate {
			return summaries[i].StartDate > summaries[j].StartDate
		}
		return summaries[i].ShortName < summaries[j].ShortName
	})

	topPlayers := make([]TftPlayerRank, 0, len(playerAgg))
	for _, pa := range playerAgg {
		topPlayers = append(topPlayers, pa.rank)
	}
	sort.Slice(topPlayers, func(i, j int) bool {
		if topPlayers[i].Titles != topPlayers[j].Titles {
			return topPlayers[i].Titles > topPlayers[j].Titles
		}
		if topPlayers[i].TotalPrize != topPlayers[j].TotalPrize {
			return topPlayers[i].TotalPrize > topPlayers[j].TotalPrize
		}
		if topPlayers[i].Top4Count != topPlayers[j].Top4Count {
			return topPlayers[i].Top4Count > topPlayers[j].Top4Count
		}
		return topPlayers[i].Appearances > topPlayers[j].Appearances
	})
	if len(topPlayers) > 60 {
		topPlayers = topPlayers[:60]
	}
	for i := range topPlayers {
		topPlayers[i].Rank = i + 1
	}

	out := &TftOverviewResponse{
		UpdatedAt:   time.Now().Format(time.RFC3339),
		DataSource:  "Liquipedia TFT Official S-Tier Archives",
		Tournaments: nonNilSliceEsports(summaries),
		TopPlayers:  nonNilSliceEsports(topPlayers),
	}
	_ = s.writeDiskJSON(cacheRel, out)
	return out, nil
}

// GetTftTournamentDetail returns standings & prize pool for a single international TFT event.
func (s *Service) GetTftTournamentDetail(ctx context.Context, page string) (*TftTournamentDetailResponse, error) {
	clean := strings.TrimSpace(page)
	if clean == "" {
		return nil, fmt.Errorf("missing page parameter")
	}
	cacheRel := "tft_esports/detail_" + hashKey(strings.ToLower(clean)) + ".json"
	var cached TftTournamentDetailResponse
	if s.readDiskJSON(cacheRel, overviewSnapshotTTL, &cached) && cached.Summary.Page != "" {
		cached.Standings = nonNilSliceEsports(cached.Standings)
		return &cached, nil
	}

	qVals := url.Values{
		"action":  {"query"},
		"titles":  {clean},
		"prop":    {"revisions"},
		"rvprop":  {"content"},
		"rvslots": {"main"},
		"format":  {"json"},
	}
	raw, err := s.liquipediaTftGET(ctx, qVals)
	if err != nil {
		return nil, err
	}
	var pResp struct {
		Query struct {
			Pages map[string]struct {
				Title     string `json:"title"`
				Missing   any    `json:"missing"`
				Revisions []struct {
					Slots struct {
						Main struct {
							Star string `json:"*"`
						} `json:"main"`
					} `json:"slots"`
				} `json:"revisions"`
			} `json:"pages"`
		} `json:"query"`
	}
	if err := json.Unmarshal(raw, &pResp); err != nil {
		return nil, err
	}
	for _, pg := range pResp.Query.Pages {
		if pg.Missing != nil || len(pg.Revisions) == 0 {
			continue
		}
		sum, rows := parseTftWikitextPage(pg.Title, pg.Revisions[0].Slots.Main.Star)
		out := &TftTournamentDetailResponse{
			Summary:   sum,
			Standings: rows,
		}
		_ = s.writeDiskJSON(cacheRel, out)
		return out, nil
	}
	return nil, fmt.Errorf("未找到 TFT 赛事页面: %s", clean)
}
