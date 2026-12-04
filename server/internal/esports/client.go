package esports

import (
	"context"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"html"
	"io"
	"math"
	"net/http"
	"net/http/cookiejar"
	"net/url"
	"os"
	"path/filepath"
	"regexp"
	"sort"
	"strconv"
	"strings"
	"sync"
	"sync/atomic"
	"time"
)

// Config configures the Leaguepedia Cargo & Data Dragon esports proxy service.
type Config struct {
	LeaguepediaAPIURL    string
	LiquipediaTftAPIURL  string
	DataDragonBaseURL    string
	Username             string
	Password             string
	CacheDir             string
}

// Service fetches, caches, localizes, and serves LoL Worlds & MSI esports data.
type Service struct {
	cfg        Config
	httpClient *http.Client
	cdnClient  *http.Client

	cargoMu     sync.Mutex
	loggedIn    bool
	lastCargoAt time.Time

	flightMu sync.Mutex
	flights  map[string]*flightCall

	memMu         sync.RWMutex
	overviewCache *OverviewResponse
	overviewAt    time.Time
	fileURLCache  map[string]cachedFileURL
	champMap      map[string]ChampionRef
	champAt       time.Time
	ddVer         string
	riotCache     *riotAssetsCache
	riotAt        time.Time
	refreshBusy   atomic.Bool
}

type riotPortraitEntry struct {
	URL       string
	Timestamp int64
	IsAcademy bool
}

type riotAssetsCache struct {
	WorldsLogoURL   string            `json:"worlds_logo_url"`
	MsiLogoURL      string            `json:"msi_logo_url"`
	PlayerPortraits map[string]string `json:"player_portraits"`
	TeamLogos       map[string]string `json:"team_logos"`
}

type flightCall struct {
	wg  sync.WaitGroup
	val any
	err error
}

type cachedFileURL struct {
	URL       string    `json:"url"`
	UpdatedAt time.Time `json:"updated_at"`
}

// ChampionRef describes a localized League of Legends champion with Data Dragon icon proxy URL.
type ChampionRef struct {
	Key     string `json:"key"`
	NameEn  string `json:"name_en"`
	NameZh  string `json:"name_zh"`
	TitleZh string `json:"title_zh,omitempty"`
	IconURL string `json:"icon_url"`
}

// TournamentSummary describes one Worlds or MSI edition on the overview grid.
type TournamentSummary struct {
	OverviewPage      string   `json:"overview_page"`
	SubPages          []string `json:"sub_pages,omitempty"`
	EventType         string   `json:"event_type"` // "Worlds" | "MSI"
	Code              string   `json:"code"`       // "S14", "MSI 2024"
	Name              string   `json:"name"`
	NameZh            string   `json:"name_zh"`
	Year              int      `json:"year"`
	DateStart         string   `json:"date_start,omitempty"`
	DateEnd           string   `json:"date_end,omitempty"`
	Region            string   `json:"region,omitempty"`
	Country           string   `json:"country,omitempty"`
	CountryZh         string   `json:"country_zh,omitempty"`
	Prizepool         string   `json:"prizepool,omitempty"`
	Champion          string   `json:"champion,omitempty"`
	ChampionZh        string   `json:"champion_zh,omitempty"`
	ChampionLogoURL   string   `json:"champion_logo_url,omitempty"`
	RunnerUp          string   `json:"runner_up,omitempty"`
	RunnerUpZh        string   `json:"runner_up_zh,omitempty"`
	RunnerUpLogoURL   string   `json:"runner_up_logo_url,omitempty"`
	FinalsMvp         string   `json:"finals_mvp,omitempty"`
	TeamCount         int      `json:"team_count"`
	ParticipantCount  int      `json:"participant_count"`
	LeagueLogoURL     string   `json:"league_logo_url,omitempty"`
}

// HonorItem represents a strictly Worlds or MSI achievement.
type HonorItem struct {
	TournamentPage string `json:"tournament_page"`
	EventType      string `json:"event_type"` // "Worlds" | "MSI"
	Code           string `json:"code"`
	Year           int    `json:"year"`
	Title          string `json:"title"`
	Team           string `json:"team"`
	TeamZh         string `json:"team_zh"`
	TeamLogoURL    string `json:"team_logo_url,omitempty"`
	PlaceNumber    int    `json:"place_number"`
	IsChampion     bool   `json:"is_champion"`
	IsMvp          bool   `json:"is_mvp"`
}

// TournamentAppearance describes one Worlds/MSI appearance by a player.
type TournamentAppearance struct {
	TournamentPage string `json:"tournament_page"`
	TournamentName string `json:"tournament_name"`
	EventType      string `json:"event_type"`
	Code           string `json:"code"`
	Year           int    `json:"year"`
	Team           string `json:"team"`
	TeamZh         string `json:"team_zh"`
	TeamLogoURL    string `json:"team_logo_url,omitempty"`
	Role           string `json:"role"`
	RoleZh         string `json:"role_zh"`
	Place          string `json:"place"`
	PlaceNumber    int    `json:"place_number"`
	PrizeUsd       string `json:"prize_usd,omitempty"`
}

// PlayerSummary represents a Worlds/MSI-eligible pro player card in the directory.
type PlayerSummary struct {
	ID                  string   `json:"id"`
	OverviewPage        string   `json:"overview_page"`
	DisplayName         string   `json:"display_name"`
	NameZh              string   `json:"name_zh"`
	NativeName          string   `json:"native_name,omitempty"`
	NameFull            string   `json:"name_full,omitempty"`
	Role                string   `json:"role"`
	RoleZh              string   `json:"role_zh"`
	RoleBucket          string   `json:"role_bucket"`
	Team                string   `json:"team"`
	TeamZh              string   `json:"team_zh"`
	TeamLogoURL         string   `json:"team_logo_url,omitempty"`
	Region              string   `json:"region"`
	RegionZh            string   `json:"region_zh"`
	Country             string   `json:"country,omitempty"`
	CountryZh           string   `json:"country_zh,omitempty"`
	Age                 string   `json:"age,omitempty"`
	IsRetired           bool     `json:"is_retired"`
	PortraitURL         string   `json:"portrait_url,omitempty"`
	WorldsAppearances   int      `json:"worlds_appearances"`
	MsiAppearances      int      `json:"msi_appearances"`
	WorldsChampionships int      `json:"worlds_championships"`
	MsiChampionships    int      `json:"msi_championships"`
	LatestYear          int      `json:"latest_year"`
	BestFinishNumber    int      `json:"best_finish_number"`
	BestHonorLabel      string   `json:"best_honor_label"`
	Honors              []HonorItem `json:"honors,omitempty"`
	EventsPlayed        []string `json:"events_played,omitempty"`
	SortScore           int      `json:"-"`
}

// OverviewResponse is returned by GET /api/v1/esports/overview.
type OverviewResponse struct {
	Worlds        []TournamentSummary `json:"worlds"`
	Msi           []TournamentSummary `json:"msi"`
	HotPlayers    []PlayerSummary     `json:"hot_players"`
	TotalPlayers  int                 `json:"total_players"`
	RegionFacets  []string            `json:"region_facets"`
	RoleFacets    []string            `json:"role_facets"`
	ChampionsZh   int                 `json:"champions_zh_count"`
	UpdatedAt     string              `json:"updated_at"`
	DataSource    string              `json:"data_source"`
	Notice        string              `json:"notice,omitempty"`
}

// PlayersSearchResponse is returned by GET /api/v1/esports/players.
type PlayersSearchResponse struct {
	Items        []PlayerSummary `json:"items"`
	Total        int             `json:"total"`
	RegionFacets []string        `json:"region_facets"`
	RoleFacets   []string        `json:"role_facets"`
}

// RosterMember represents a single player slot in a tournament roster.
type RosterMember struct {
	PlayerID    string `json:"player_id"`
	DisplayName string `json:"display_name"`
	Role        string `json:"role"`
	RoleZh      string `json:"role_zh"`
	Flag        string `json:"flag,omitempty"`
	CountryZh   string `json:"country_zh,omitempty"`
	PortraitURL string `json:"portrait_url,omitempty"`
}

// TeamStanding holds placement, prize, team logo, and roster for one team in a tournament.
type TeamStanding struct {
	Place       string         `json:"place"`
	PlaceLabel  string         `json:"place_label,omitempty"`
	PlaceNumber int            `json:"place_number"`
	Team        string         `json:"team"`
	TeamZh      string         `json:"team_zh"`
	TeamShort   string         `json:"team_short,omitempty"`
	TeamLogoURL string         `json:"team_logo_url,omitempty"`
	Region      string         `json:"region,omitempty"`
	RegionZh    string         `json:"region_zh,omitempty"`
	Prize       string         `json:"prize,omitempty"`
	PrizeUsd    string         `json:"prize_usd,omitempty"`
	Phase       string         `json:"phase,omitempty"`
	Roster      []RosterMember `json:"roster,omitempty"`
}

// MatchEntry holds one scheduled series in Worlds or MSI.
type MatchEntry struct {
	MatchID         string `json:"match_id"`
	Tab             string `json:"tab"`
	Round           string `json:"round"`
	NMatchInTab     int    `json:"n_match_in_tab,omitempty"`
	NTabInPage      int    `json:"n_tab_in_page,omitempty"`
	BestOf          string `json:"best_of"`
	Team1           string `json:"team1"`
	Team1Zh         string `json:"team1_zh"`
	Team1Logo       string `json:"team1_logo,omitempty"`
	Team2           string `json:"team2"`
	Team2Zh         string `json:"team2_zh"`
	Team2Logo       string `json:"team2_logo,omitempty"`
	Score1          string `json:"score1"`
	Score2          string `json:"score2"`
	Winner          string `json:"winner"`
	DateTimeUTC     string `json:"datetime_utc"`
	VodHighlightURL string `json:"vod_highlight_url,omitempty"`
	VodInterviewURL string `json:"vod_interview_url,omitempty"`
	BilibiliURL     string `json:"bilibili_url,omitempty"`
	YouTubeURL      string `json:"youtube_url,omitempty"`
}

// GameEntry holds one individual game with localized draft picks, bans, and dual VOD channels.
type GameEntry struct {
	GameID      string        `json:"game_id"`
	MatchID     string        `json:"match_id,omitempty"`
	GameInMatch int           `json:"game_in_match,omitempty"`
	Team1       string        `json:"team1"`
	Team2       string        `json:"team2"`
	Winner      string        `json:"winner"`
	Gamelength  string        `json:"gamelength"`
	Patch       string        `json:"patch"`
	DateTimeUTC string        `json:"datetime_utc"`
	Team1Bans   []ChampionRef `json:"team1_bans"`
	Team2Bans   []ChampionRef `json:"team2_bans"`
	Team1Picks  []ChampionRef `json:"team1_picks"`
	Team2Picks  []ChampionRef `json:"team2_picks"`
	VodURL      string        `json:"vod_url,omitempty"`
	BilibiliURL string        `json:"bilibili_url,omitempty"`
	YouTubeURL  string        `json:"youtube_url,omitempty"`
}

// ChampionPickStat aggregates pick/ban statistics across a tournament.
type ChampionPickStat struct {
	Champion    ChampionRef `json:"champion"`
	Picks       int         `json:"picks"`
	Bans        int         `json:"bans"`
	Wins        int         `json:"wins"`
	WinRate     float64     `json:"win_rate"`
	PresencePct float64     `json:"presence_pct"`
}

// TournamentDetailResponse is returned by GET /api/v1/esports/tournament.
type TournamentDetailResponse struct {
	Summary       TournamentSummary  `json:"summary"`
	Standings     []TeamStanding     `json:"standings"`
	Matches       []MatchEntry       `json:"matches"`
	Games         []GameEntry        `json:"games"`
	ChampionStats []ChampionPickStat `json:"champion_stats"`
	TotalGames    int                `json:"total_games"`
}

// PlayerAggregateStats summarizes S/MSI match performance.
type PlayerAggregateStats struct {
	Games           int     `json:"games"`
	Wins            int     `json:"wins"`
	Losses          int     `json:"losses"`
	WinRate         float64 `json:"win_rate"`
	AvgKills        float64 `json:"avg_kills"`
	AvgDeaths       float64 `json:"avg_deaths"`
	AvgAssists      float64 `json:"avg_assists"`
	Kda             float64 `json:"kda"`
	AvgCs           float64 `json:"avg_cs"`
	AvgGold         float64 `json:"avg_gold"`
	AvgDamage       float64 `json:"avg_damage"`
	UniqueChampions int     `json:"unique_champions"`
	WorldsGames     int     `json:"worlds_games"`
	MsiGames        int     `json:"msi_games"`
}

// PlayerChampionStat describes one champion's performance in S/MSI.
type PlayerChampionStat struct {
	Champion   ChampionRef `json:"champion"`
	Games      int         `json:"games"`
	Wins       int         `json:"wins"`
	WinRate    float64     `json:"win_rate"`
	AvgKills   float64     `json:"avg_kills"`
	AvgDeaths  float64     `json:"avg_deaths"`
	AvgAssists float64     `json:"avg_assists"`
	Kda        float64     `json:"kda"`
	AvgCs      float64     `json:"avg_cs"`
	AvgDamage  float64     `json:"avg_damage"`
}

// PlayerMatchGame holds one official S/MSI game row for a player.
type PlayerMatchGame struct {
	TournamentPage string      `json:"tournament_page"`
	TournamentName string      `json:"tournament_name"`
	EventType      string      `json:"event_type"`
	DateTimeUTC    string      `json:"datetime_utc"`
	Team           string      `json:"team"`
	Opponent       string      `json:"opponent"`
	Role           string      `json:"role"`
	RoleZh         string      `json:"role_zh"`
	Champion       ChampionRef `json:"champion"`
	Win            bool        `json:"win"`
	Kills          int         `json:"kills"`
	Deaths         int         `json:"deaths"`
	Assists        int         `json:"assists"`
	Cs             int         `json:"cs"`
	Gold           int         `json:"gold"`
	Damage         int         `json:"damage"`
	Gamelength     string      `json:"gamelength"`
	BilibiliURL    string      `json:"bilibili_url,omitempty"`
	YouTubeURL     string      `json:"youtube_url,omitempty"`
}

// PlayerImageItem represents a historical player portrait from Leaguepedia PlayerImages.
type PlayerImageItem struct {
	FileName   string `json:"file_name"`
	ImageURL   string `json:"image_url"`
	Team       string `json:"team,omitempty"`
	Tournament string `json:"tournament,omitempty"`
	ImageType  string `json:"image_type,omitempty"`
	Caption    string `json:"caption,omitempty"`
	SortDate   string `json:"sort_date,omitempty"`
}

// PlayerDetailResponse is returned by GET /api/v1/esports/player.
type PlayerDetailResponse struct {
	Summary      PlayerSummary          `json:"summary"`
	Birthdate    string                 `json:"birthdate,omitempty"`
	Residency    string                 `json:"residency,omitempty"`
	ResidencyZh  string                 `json:"residency_zh,omitempty"`
	Contract     string                 `json:"contract,omitempty"`
	SoloqueueIDs []string               `json:"soloqueue_ids,omitempty"`
	Twitter      string                 `json:"twitter,omitempty"`
	Stream       string                 `json:"stream,omitempty"`
	FavChamps    []ChampionRef          `json:"fav_champs,omitempty"`
	Honors       []HonorItem            `json:"honors"`
	Appearances  []TournamentAppearance `json:"appearances"`
	CareerStats  PlayerAggregateStats   `json:"career_stats"`
	ChampionPool []PlayerChampionStat   `json:"champion_pool"`
	RecentGames  []PlayerMatchGame      `json:"recent_games"`
	Images       []PlayerImageItem      `json:"images"`
}

// New creates a new Esports service with disk caches and HTTP cookie persistence.
func New(cfg Config) (*Service, error) {
	if strings.TrimSpace(cfg.LeaguepediaAPIURL) == "" {
		cfg.LeaguepediaAPIURL = "https://lol.fandom.com/api.php"
	}
	if strings.TrimSpace(cfg.LiquipediaTftAPIURL) == "" {
		cfg.LiquipediaTftAPIURL = "https://liquipedia.net/tft/api.php"
	}
	if strings.TrimSpace(cfg.DataDragonBaseURL) == "" {
		cfg.DataDragonBaseURL = "https://ddragon.leagueoflegends.com"
	}
	if cfg.CacheDir != "" {
		for _, sub := range []string{"", "tournaments", "players", "images", "teams", "tft_esports"} {
			if err := os.MkdirAll(filepath.Join(cfg.CacheDir, sub), 0o755); err != nil {
				return nil, fmt.Errorf("create esports cache dir: %w", err)
			}
		}
	}
	jar, _ := cookiejar.New(nil)
	s := &Service{
		cfg:          cfg,
		httpClient:   &http.Client{Timeout: 35 * time.Second, Jar: jar},
		cdnClient:    &http.Client{Timeout: 25 * time.Second},
		flights:      make(map[string]*flightCall),
		fileURLCache: make(map[string]cachedFileURL),
		champMap:     make(map[string]ChampionRef),
	}
	s.loadFileURLDiskCache()
	return s, nil
}

const (
	overviewSnapshotTTL    = 24 * time.Hour
	tournamentRecentTTL    = 24 * time.Hour
	tournamentArchiveTTL   = 30 * 24 * time.Hour
	playerDetailTTL        = 24 * time.Hour
	riotOfficialAPIKey     = "0TvQnueqKa5mxJntVWt0w4LpLfEkrV1Ta8rQBb9Z"
	defaultWorldsLogoHTTPS = "https://static.lolesports.com/leagues/1592594612171_WorldsDarkBG.png"
	defaultMsiLogoHTTPS    = "https://static.lolesports.com/leagues/1592594634248_MSIDarkBG.png"
)

// StartSnapshotDaemon warms the daily snapshot on startup and refreshes every 24h in background.
func (s *Service) StartSnapshotDaemon(ctx context.Context) {
	if strings.Contains(s.cfg.LeaguepediaAPIURL, "127.0.0.1") || strings.Contains(s.cfg.LeaguepediaAPIURL, "localhost") {
		return
	}
	go func() {
		select {
		case <-ctx.Done():
			return
		case <-time.After(2 * time.Second):
		}
		s.WarmAllSnapshots(ctx, false)

		tick := time.NewTicker(24 * time.Hour)
		defer tick.Stop()
		for {
			select {
			case <-ctx.Done():
				return
			case <-tick.C:
				s.WarmAllSnapshots(ctx, true)
			}
		}
	}()
}

// WarmAllSnapshots refreshes overview + all Worlds/MSI tournament caches + key image assets.
func (s *Service) WarmAllSnapshots(ctx context.Context, forceOverview bool) {
	if !s.refreshBusy.CompareAndSwap(false, true) {
		return
	}
	defer s.refreshBusy.Store(false)

	ovCtx, cancel := context.WithTimeout(ctx, 3*time.Minute)
	ov, err := s.GetOverview(ovCtx, forceOverview)
	cancel()
	if err != nil || ov == nil {
		return
	}

	// Warm all Worlds and MSI tournament details first so client switches are instant,
	// then warm portrait/crest image assets into disk cache.
	allEditions := make([]TournamentSummary, 0, len(ov.Worlds)+len(ov.Msi))
	allEditions = append(allEditions, ov.Worlds...)
	allEditions = append(allEditions, ov.Msi...)
	for _, ed := range allEditions {
		if ctx.Err() != nil {
			return
		}
		tCtx, tCancel := context.WithTimeout(ctx, 45*time.Second)
		_, _ = s.GetTournamentDetail(tCtx, ed.OverviewPage)
		tCancel()
		select {
		case <-ctx.Done():
			return
		case <-time.After(250 * time.Millisecond):
		}
	}

	s.prewarmImages(ctx, ov)

	teamsCtx, teamsCancel := context.WithTimeout(ctx, 45*time.Second)
	_, _ = s.GetTeams(teamsCtx, forceOverview)
	teamsCancel()

	tftCtx, tftCancel := context.WithTimeout(ctx, 45*time.Second)
	_, _ = s.GetTftOverview(tftCtx, forceOverview)
	tftCancel()
}

func (s *Service) prewarmImages(ctx context.Context, ov *OverviewResponse) {
	var targets []string
	seen := make(map[string]bool)
	addImg := func(raw string) {
		if raw == "" || seen[raw] {
			return
		}
		seen[raw] = true
		if strings.HasPrefix(raw, "/api/v1/esports/img?u=") {
			if u, err := url.QueryUnescape(strings.TrimPrefix(raw, "/api/v1/esports/img?u=")); err == nil {
				targets = append(targets, u)
			}
		}
	}
	addImg(BuildImgProxyURL(defaultWorldsLogoHTTPS))
	addImg(BuildImgProxyURL(defaultMsiLogoHTTPS))
	for _, w := range ov.Worlds {
		addImg(w.LeagueLogoURL)
		addImg(w.ChampionLogoURL)
		addImg(w.RunnerUpLogoURL)
	}
	for _, m := range ov.Msi {
		addImg(m.LeagueLogoURL)
		addImg(m.ChampionLogoURL)
		addImg(m.RunnerUpLogoURL)
	}
	for i := 0; i < len(ov.HotPlayers) && i < 160; i++ {
		addImg(ov.HotPlayers[i].PortraitURL)
		addImg(ov.HotPlayers[i].TeamLogoURL)
	}
	for _, rawURL := range targets {
		if ctx.Err() != nil {
			return
		}
		norm := normalizeExternalImageURL(rawURL)
		key := hashKey(norm)
		if s.cfg.CacheDir != "" {
			if _, err := os.Stat(filepath.Join(s.cfg.CacheDir, "images", key+".bin")); err == nil {
				continue
			}
		}
		imgCtx, cancel := context.WithTimeout(ctx, 12*time.Second)
		_, _, _ = s.fetchAndCacheImageBytes(imgCtx, norm)
		cancel()
	}
}

// GetOverview returns cached or freshly built Worlds/MSI editions & eligible hot players with SWR background refresh.
func (s *Service) GetOverview(ctx context.Context, forceRefresh bool) (*OverviewResponse, error) {
	if !forceRefresh {
		s.memMu.RLock()
		if s.overviewCache != nil && time.Since(s.overviewAt) < overviewSnapshotTTL {
			out := s.overviewCache
			s.memMu.RUnlock()
			return out, nil
		}
		s.memMu.RUnlock()

		var disk OverviewResponse
		if s.readDiskJSON("overview.json", overviewSnapshotTTL, &disk) && (len(disk.Worlds) > 0 || len(disk.Msi) > 0) {
			s.memMu.Lock()
			s.overviewCache = &disk
			s.overviewAt = time.Now()
			s.memMu.Unlock()
			return &disk, nil
		}

		// SWR: return stale disk snapshot immediately in <1ms and refresh asynchronously in background.
		var stale OverviewResponse
		if s.readDiskJSON("overview.json", 365*24*time.Hour, &stale) && (len(stale.Worlds) > 0 || len(stale.Msi) > 0) {
			s.memMu.Lock()
			s.overviewCache = &stale
			s.overviewAt = time.Now().Add(-overviewSnapshotTTL + 10*time.Minute)
			s.memMu.Unlock()
			go s.WarmAllSnapshots(context.Background(), true)
			return &stale, nil
		}
	}

	res, err := s.doFlight("overview", func() (any, error) {
		return s.buildOverview(ctx)
	})
	if err != nil {
		// Fall back to stale disk cache if live API fails temporarily.
		var stale OverviewResponse
		if s.readDiskJSON("overview.json", 365*24*time.Hour, &stale) && (len(stale.Worlds) > 0 || len(stale.Msi) > 0) {
			stale.Notice = "当前显示缓存赛事数据（实时刷新暂不可用：" + err.Error() + "）"
			return &stale, nil
		}
		return nil, err
	}
	ov := res.(*OverviewResponse)
	s.memMu.Lock()
	s.overviewCache = ov
	s.overviewAt = time.Now()
	s.memMu.Unlock()
	_ = s.writeDiskJSON("overview.json", ov)
	return ov, nil
}

func (s *Service) buildOverview(ctx context.Context) (*OverviewResponse, error) {
	champs := s.ensureChampions(ctx)

	// 1. Fetch all official Worlds + MSI tournament pages.
	tRows, err := s.cargoQueryAll(ctx, cargoQueryParams{
		Tables: "Tournaments",
		Fields: "OverviewPage,Name,StandardName,DateStart,Date,League,Region,Country,EventType,Prizepool,Year,TournamentLevel",
		Where:  "(League='World Championship' OR League='Mid-Season Invitational')",
	})
	if err != nil {
		return nil, fmt.Errorf("query tournaments: %w", err)
	}

	type editionAcc struct {
		summary  TournamentSummary
		hasRoot  bool
		teamsSet map[string]bool
	}
	editions := make(map[string]*editionAcc)
	allValidPages := make(map[string]string) // OverviewPage -> BaseKey

	for _, r := range tRows {
		ov := strings.TrimSpace(r["OverviewPage"])
		league := strings.TrimSpace(r["League"])
		region := strings.TrimSpace(r["Region"])
		if !IsOfficialWorldsOrMsiOverview(ov, league, region) || isShowmatchSubpage(ov) {
			continue
		}
		base := BaseTournamentKey(ov)
		allValidPages[ov] = base
		evType := EventTypeForLeague(league, ov)
		year := ExtractYear(r["Year"], r["DateStart"], base)
		code := TournamentShortCode(evType, year, base)

		acc, exists := editions[base]
		if !exists {
			acc = &editionAcc{
				summary: TournamentSummary{
					OverviewPage: base,
					EventType:    evType,
					Code:         code,
					Name:         base,
					NameZh:       TranslateTournamentName(evType, year, base, r["Name"]),
					Year:         year,
				},
				teamsSet: make(map[string]bool),
			}
			editions[base] = acc
		}
		isRoot := strings.EqualFold(strings.ReplaceAll(ov, "_", " "), base)
		if !isRoot {
			acc.summary.SubPages = appendUniqueStr(acc.summary.SubPages, ov)
		}
		if isRoot || !acc.hasRoot {
			if isRoot {
				acc.hasRoot = true
			}
			if n := strings.TrimSpace(r["Name"]); n != "" && (isRoot || acc.summary.Name == base) {
				acc.summary.Name = n
			}
			if ds := strings.TrimSpace(r["DateStart"]); ds != "" && (acc.summary.DateStart == "" || ds < acc.summary.DateStart) {
				acc.summary.DateStart = ds
			}
			if de := strings.TrimSpace(r["Date"]); de != "" && (acc.summary.DateEnd == "" || de > acc.summary.DateEnd) {
				acc.summary.DateEnd = de
			}
			if rg := strings.TrimSpace(r["Region"]); rg != "" {
				acc.summary.Region = rg
			}
			if c := strings.TrimSpace(r["Country"]); c != "" {
				acc.summary.Country = c
				acc.summary.CountryZh = TranslateCountry(c)
			}
			if p := strings.TrimSpace(r["Prizepool"]); p != "" {
				acc.summary.Prizepool = p
			}
		}
	}

	// 2. Fetch TournamentResults for Worlds & MSI.
	rRows, err := s.cargoQueryAll(ctx, cargoQueryParams{
		Tables: "TournamentResults=TR,Tournaments=T",
		JoinOn: "TR.OverviewPage=T.OverviewPage",
		Fields: "TR.OverviewPage,TR.Place,TR.Place_Number,TR.Team,TR.Prize,TR.Prize_USD,TR.Phase,TR.Event,T.League,T.Region",
		Where:  "(T.League='World Championship' OR T.League='Mid-Season Invitational')",
	})
	if err != nil {
		return nil, fmt.Errorf("query tournament results: %w", err)
	}

	type resultEntry struct {
		Place       string
		PlaceNumber int
		Team        string
		PrizeUsd    string
		IsRootRow   bool
	}
	// resultsByBase[base][strings.ToLower(team)] -> resultEntry
	resultsByBase := make(map[string]map[string]resultEntry)
	allTeams := make(map[string]bool)

	for _, r := range rRows {
		ov := strings.TrimSpace(r["OverviewPage"])
		league := strings.TrimSpace(r["League"])
		region := strings.TrimSpace(r["Region"])
		if !IsOfficialWorldsOrMsiOverview(ov, league, region) || isShowmatchSubpage(ov) {
			continue
		}
		base := BaseTournamentKey(ov)
		team := strings.TrimSpace(r["Team"])
		if team == "" || base == "" {
			continue
		}
		allTeams[team] = true
		if acc, ok := editions[base]; ok {
			acc.teamsSet[team] = true
		}

		pNum := parsePlaceNum(r["Place_Number"], r["Place"])
		isRootRow := strings.EqualFold(strings.ReplaceAll(ov, "_", " "), base)

		byTeam, ok := resultsByBase[base]
		if !ok {
			byTeam = make(map[string]resultEntry)
			resultsByBase[base] = byTeam
		}
		tk := strings.ToLower(team)
		prev, hasPrev := byTeam[tk]
		if !hasPrev || (!prev.IsRootRow && isRootRow) || (prev.IsRootRow == isRootRow && pNum > 0 && (prev.PlaceNumber == 0 || pNum < prev.PlaceNumber)) {
			byTeam[tk] = resultEntry{
				Place:       strings.TrimSpace(r["Place"]),
				PlaceNumber: pNum,
				Team:        team,
				PrizeUsd:    strings.TrimSpace(r["Prize_USD"]),
				IsRootRow:   isRootRow,
			}
		}
	}

	// 3. Fetch TournamentRosters for all official Worlds & MSI events to extract ALL participating pro players.
	rosters, err := s.cargoQueryAll(ctx, cargoQueryParams{
		Tables: "TournamentRosters=TR,Tournaments=T",
		JoinOn: "TR.OverviewPage=T.OverviewPage",
		Fields: "TR.OverviewPage,TR.Team,TR.Region,TR.RosterLinks,TR.Roles,TR.Short,TR.Flags,T.League,T.Name,T.DateStart,T.Region=TRegion",
		Where:  "(T.League='World Championship' OR T.League='Mid-Season Invitational')",
	})
	if err != nil {
		return nil, fmt.Errorf("query tournament rosters: %w", err)
	}

	// Batch lookup Teams logos + Official Riot LoL Esports studio assets BEFORE constructing PlayerSummary & TournamentSummary.
	riot := s.fetchRiotEsportsAssets(ctx)
	teamLogos := s.fetchTeamLogos(ctx, mapKeys(allTeams))
	for k, v := range riot.TeamLogos {
		if _, exists := teamLogos[k]; !exists {
			teamLogos[k] = v
		}
	}

	type playerAcc struct {
		summary        PlayerSummary
		worldsEvents   map[string]bool
		msiEvents      map[string]bool
		honorsSeen     map[string]bool
		teamHistory    []TournamentAppearance
		teamSeenLatest int
	}
	players := make(map[string]*playerAcc)

	// Record champion & runner-up teams onto TournamentSummary.
	for base, acc := range editions {
		byTeam := resultsByBase[base]
		mvp := LookupFinalsMVP(base)
		acc.summary.FinalsMvp = mvp
		for _, res := range byTeam {
			if res.PlaceNumber == 1 && acc.summary.Champion == "" {
				acc.summary.Champion = res.Team
				acc.summary.ChampionZh = TranslateTeamName(res.Team)
				acc.summary.ChampionLogoURL = teamLogos[strings.ToLower(res.Team)]
			} else if res.PlaceNumber == 2 && acc.summary.RunnerUp == "" {
				acc.summary.RunnerUp = res.Team
				acc.summary.RunnerUpZh = TranslateTeamName(res.Team)
				acc.summary.RunnerUpLogoURL = teamLogos[strings.ToLower(res.Team)]
			}
		}
	}

	for _, r := range rosters {
		ov := strings.TrimSpace(r["OverviewPage"])
		league := strings.TrimSpace(r["League"])
		tRegion := strings.TrimSpace(r["TRegion"])
		if !IsOfficialWorldsOrMsiOverview(ov, league, tRegion) || isShowmatchSubpage(ov) {
			continue
		}
		base := BaseTournamentKey(ov)
		accEd := editions[base]
		if accEd == nil {
			continue
		}
		team := strings.TrimSpace(r["Team"])
		if team != "" {
			allTeams[team] = true
			accEd.teamsSet[team] = true
		}
		teamRegion := strings.TrimSpace(r["Region"])
		links := ParseDelimiterList(r["RosterLinks"])
		roles := ParseDelimiterList(r["Roles"])
		flags := ParseDelimiterList(r["Flags"])

		evType := accEd.summary.EventType
		year := accEd.summary.Year
		code := accEd.summary.Code

		resEntry, hasRes := resultsByBase[base][strings.ToLower(team)]

		for i, rawID := range links {
			pid := strings.TrimSpace(rawID)
			if pid == "" {
				continue
			}
			role := ""
			if i < len(roles) {
				role = roles[i]
			}
			flag := ""
			if i < len(flags) {
				flag = flags[i]
			}
			// Do not exclude substitutes, but skip pure team managers/owners if flagged explicitly.
			roleLower := strings.ToLower(role)
			if strings.Contains(roleLower, "manager") || strings.Contains(roleLower, "owner") {
				continue
			}

			key := strings.ToLower(pid)
			pAcc, ok := players[key]
			if !ok {
				pAcc = &playerAcc{
					summary: PlayerSummary{
						ID:               pid,
						OverviewPage:     pid,
						DisplayName:      pid,
						NameZh:           TranslatePlayerName(pid, "", ""),
						Role:             role,
						RoleZh:           TranslateRole(role),
						RoleBucket:       CanonicalPrimaryRole(role),
						Team:             team,
						TeamZh:           TranslateTeamName(team),
						TeamLogoURL:      teamLogos[strings.ToLower(team)],
						Region:           teamRegion,
						RegionZh:         TranslateRegion(teamRegion),
						Country:          flag,
						CountryZh:        TranslateCountry(flag),
						BestFinishNumber: 999,
					},
					worldsEvents: make(map[string]bool),
					msiEvents:    make(map[string]bool),
					honorsSeen:   make(map[string]bool),
				}
				players[key] = pAcc
			}

			if evType == "Worlds" {
				pAcc.worldsEvents[base] = true
			} else if evType == "MSI" {
				pAcc.msiEvents[base] = true
			}

			// Update most recent team/role/region seen.
			if year >= pAcc.teamSeenLatest {
				pAcc.teamSeenLatest = year
				pAcc.summary.LatestYear = year
				if team != "" {
					pAcc.summary.Team = team
					pAcc.summary.TeamZh = TranslateTeamName(team)
					if logo := teamLogos[strings.ToLower(team)]; logo != "" {
						pAcc.summary.TeamLogoURL = logo
					}
				}
				if teamRegion != "" {
					pAcc.summary.Region = teamRegion
					pAcc.summary.RegionZh = TranslateRegion(teamRegion)
				}
				if role != "" {
					pAcc.summary.Role = role
					pAcc.summary.RoleZh = TranslateRole(role)
					pAcc.summary.RoleBucket = CanonicalPrimaryRole(role)
				}
				if flag != "" && pAcc.summary.Country == "" {
					pAcc.summary.Country = flag
					pAcc.summary.CountryZh = TranslateCountry(flag)
				}
			}

			// Attach official Worlds/MSI honors strictly (Champion, Runner-up, Top 4 + FMVP).
			if hasRes && resEntry.PlaceNumber > 0 {
				if resEntry.PlaceNumber < pAcc.summary.BestFinishNumber {
					pAcc.summary.BestFinishNumber = resEntry.PlaceNumber
				}
				if resEntry.PlaceNumber <= 4 {
					honorKey := fmt.Sprintf("%s|%d", base, resEntry.PlaceNumber)
					if !pAcc.honorsSeen[honorKey] {
						pAcc.honorsSeen[honorKey] = true
						isChamp := resEntry.PlaceNumber == 1
						if isChamp {
							if evType == "Worlds" {
								pAcc.summary.WorldsChampionships++
							} else if evType == "MSI" {
								pAcc.summary.MsiChampionships++
							}
						}
						pAcc.summary.Honors = append(pAcc.summary.Honors, HonorItem{
							TournamentPage: base,
							EventType:      evType,
							Code:           code,
							Year:           year,
							Title:          FormatHonorTitle(evType, year, code, resEntry.PlaceNumber, resEntry.Place, false),
							Team:           team,
							TeamZh:         TranslateTeamName(team),
							TeamLogoURL:    teamLogos[strings.ToLower(team)],
							PlaceNumber:    resEntry.PlaceNumber,
							IsChampion:     isChamp,
						})
					}
				}
			}
			mvpID := LookupFinalsMVP(base)
			if mvpID != "" && strings.EqualFold(mvpID, pid) {
				mvpKey := base + "|MVP"
				if !pAcc.honorsSeen[mvpKey] {
					pAcc.honorsSeen[mvpKey] = true
					pAcc.summary.Honors = append(pAcc.summary.Honors, HonorItem{
						TournamentPage: base,
						EventType:      evType,
						Code:           code,
						Year:           year,
						Title:          FormatHonorTitle(evType, year, code, 1, "1", true),
						Team:           team,
						TeamZh:         TranslateTeamName(team),
						TeamLogoURL:    teamLogos[strings.ToLower(team)],
						PlaceNumber:    1,
						IsChampion:     true,
						IsMvp:          true,
					})
				}
			}
		}
	}

	// Ensure newly discovered teams also get logos if missing.
	if len(allTeams) > len(teamLogos) {
		var missing []string
		for t := range allTeams {
			if _, ok := teamLogos[strings.ToLower(t)]; !ok {
				missing = append(missing, t)
			}
		}
		for k, v := range s.fetchTeamLogos(ctx, missing) {
			teamLogos[k] = v
		}
	}

	// Finalize tournament lists cleanly (ignore empty future stub pages).
	var worldsList, msiList []TournamentSummary
	for _, acc := range editions {
		acc.summary.TeamCount = len(acc.teamsSet)
		if acc.summary.TeamCount == 0 && acc.summary.Champion == "" && acc.summary.DateStart == "" {
			continue
		}
		if acc.summary.EventType == "MSI" {
			acc.summary.LeagueLogoURL = riot.MsiLogoURL
		} else {
			acc.summary.LeagueLogoURL = riot.WorldsLogoURL
		}
		if acc.summary.Champion != "" && acc.summary.ChampionLogoURL == "" {
			acc.summary.ChampionLogoURL = teamLogos[strings.ToLower(acc.summary.Champion)]
		}
		if acc.summary.RunnerUp != "" && acc.summary.RunnerUpLogoURL == "" {
			acc.summary.RunnerUpLogoURL = teamLogos[strings.ToLower(acc.summary.RunnerUp)]
		}
		if acc.summary.EventType == "MSI" {
			msiList = append(msiList, acc.summary)
		} else {
			worldsList = append(worldsList, acc.summary)
		}
	}
	sortTournaments := func(items []TournamentSummary) {
		sort.Slice(items, func(i, j int) bool {
			if items[i].Year != items[j].Year {
				return items[i].Year > items[j].Year
			}
			return items[i].DateStart > items[j].DateStart
		})
	}
	sortTournaments(worldsList)
	sortTournaments(msiList)

	// Finalize players, sort by prestige + participation, and enrich top 80 players' portraits/native names.
	regionSet := make(map[string]bool)
	roleSet := make(map[string]bool)
	allPlayers := make([]PlayerSummary, 0, len(players))

	for _, pAcc := range players {
		pAcc.summary.WorldsAppearances = len(pAcc.worldsEvents)
		pAcc.summary.MsiAppearances = len(pAcc.msiEvents)
		if pAcc.summary.WorldsAppearances > 0 {
			pAcc.summary.EventsPlayed = append(pAcc.summary.EventsPlayed, "Worlds")
		}
		if pAcc.summary.MsiAppearances > 0 {
			pAcc.summary.EventsPlayed = append(pAcc.summary.EventsPlayed, "MSI")
		}
		if pAcc.summary.BestFinishNumber == 999 {
			pAcc.summary.BestFinishNumber = 0
		}
		sort.Slice(pAcc.summary.Honors, func(i, j int) bool {
			if pAcc.summary.Honors[i].Year != pAcc.summary.Honors[j].Year {
				return pAcc.summary.Honors[i].Year > pAcc.summary.Honors[j].Year
			}
			return pAcc.summary.Honors[i].PlaceNumber < pAcc.summary.Honors[j].PlaceNumber
		})
		if len(pAcc.summary.Honors) > 0 {
			// Highlight highest honor badge cleanly.
			best := pAcc.summary.Honors[0]
			for _, h := range pAcc.summary.Honors {
				if h.PlaceNumber > 0 && h.PlaceNumber < best.PlaceNumber {
					best = h
				}
			}
			pAcc.summary.BestHonorLabel = best.Title
		} else if pAcc.summary.WorldsAppearances > 0 && pAcc.summary.MsiAppearances > 0 {
			pAcc.summary.BestHonorLabel = fmt.Sprintf("Worlds ×%d · MSI ×%d", pAcc.summary.WorldsAppearances, pAcc.summary.MsiAppearances)
		} else if pAcc.summary.WorldsAppearances > 0 {
			pAcc.summary.BestHonorLabel = fmt.Sprintf("Worlds ×%d", pAcc.summary.WorldsAppearances)
		} else {
			pAcc.summary.BestHonorLabel = fmt.Sprintf("MSI ×%d", pAcc.summary.MsiAppearances)
		}
		if pAcc.summary.Team != "" && pAcc.summary.TeamLogoURL == "" {
			pAcc.summary.TeamLogoURL = teamLogos[strings.ToLower(pAcc.summary.Team)]
		}

		// Score: Champions way on top, then podium honors, then total international appearances, then recency.
		score := pAcc.summary.WorldsChampionships*200 +
			pAcc.summary.MsiChampionships*120 +
			len(pAcc.summary.Honors)*35 +
			(pAcc.summary.WorldsAppearances+pAcc.summary.MsiAppearances)*18
		if pAcc.summary.LatestYear >= 2023 {
			score += 12
		}
		pAcc.summary.SortScore = score

		if pAcc.summary.RegionZh != "" {
			regionSet[pAcc.summary.RegionZh] = true
		}
		if pAcc.summary.RoleBucket != "" && pAcc.summary.RoleBucket != "未知位置" {
			roleSet[pAcc.summary.RoleBucket] = true
		}
		allPlayers = append(allPlayers, pAcc.summary)
	}

	sort.Slice(allPlayers, func(i, j int) bool {
		if allPlayers[i].SortScore != allPlayers[j].SortScore {
			return allPlayers[i].SortScore > allPlayers[j].SortScore
		}
		if allPlayers[i].LatestYear != allPlayers[j].LatestYear {
			return allPlayers[i].LatestYear > allPlayers[j].LatestYear
		}
		return allPlayers[i].ID < allPlayers[j].ID
	})

	// Populate edition participant counts from rosters.
	edParticipant := make(map[string]int)
	for _, p := range players {
		for ev := range p.worldsEvents {
			edParticipant[ev]++
		}
		for ev := range p.msiEvents {
			edParticipant[ev]++
		}
	}
	for i := range worldsList {
		worldsList[i].ParticipantCount = edParticipant[worldsList[i].OverviewPage]
	}
	for i := range msiList {
		msiList[i].ParticipantCount = edParticipant[msiList[i].OverviewPage]
	}
	// Drop unstarted future placeholder tournaments that have neither participants nor champions.
	filterStarted := func(in []TournamentSummary) []TournamentSummary {
		out := make([]TournamentSummary, 0, len(in))
		for _, item := range in {
			if item.ParticipantCount > 0 || item.Champion != "" {
				out = append(out, item)
			}
		}
		return out
	}
	worldsList = filterStarted(worldsList)
	msiList = filterStarted(msiList)

	// Enrich ALL eligible players once per 24h snapshot so scrolling/filtering never stalls on external Cargo calls.
	s.enrichPlayerSummaries(ctx, allPlayers, teamLogos, riot.PlayerPortraits)

	regions := mapKeys(regionSet)
	sort.Strings(regions)
	roles := []string{"上单", "打野", "中单", "下路", "辅助", "教练"}

	return &OverviewResponse{
		Worlds:       worldsList,
		Msi:          msiList,
		HotPlayers:   allPlayers,
		TotalPlayers: len(allPlayers),
		RegionFacets: regions,
		RoleFacets:   roles,
		ChampionsZh:  len(champs),
		UpdatedAt:    time.Now().Format(time.RFC3339),
		DataSource:   "Leaguepedia Cargo API + Riot Data Dragon zh_CN",
	}, nil
}

// SearchPlayers filters Worlds/MSI-eligible players and enriches the current page slice with portraits/bios.
func (s *Service) SearchPlayers(ctx context.Context, query, eventFilter, regionFilter, roleFilter string, championOnly, activeOnly bool, limit, offset int) (*PlayersSearchResponse, error) {
	ov, err := s.GetOverview(ctx, false)
	if err != nil {
		return nil, err
	}
	if limit <= 0 || limit > 60 {
		limit = 24
	}
	if offset < 0 {
		offset = 0
	}

	q := strings.ToLower(strings.TrimSpace(query))
	evF := strings.TrimSpace(eventFilter)
	regF := strings.TrimSpace(regionFilter)
	roleF := strings.TrimSpace(roleFilter)

	matched := make([]PlayerSummary, 0, limit)
	for _, p := range ov.HotPlayers {
		if evF == "Worlds" && p.WorldsAppearances == 0 {
			continue
		}
		if evF == "MSI" && p.MsiAppearances == 0 {
			continue
		}
		if regF != "" && regF != "全部" && p.RegionZh != regF && !strings.EqualFold(p.Region, regF) {
			continue
		}
		if roleF != "" && roleF != "全部" && p.RoleBucket != roleF {
			continue
		}
		if championOnly && p.WorldsChampionships == 0 && p.MsiChampionships == 0 {
			continue
		}
		if activeOnly && p.IsRetired {
			continue
		}
		if q != "" {
			haystack := strings.ToLower(strings.Join([]string{
				p.ID, p.DisplayName, p.NameZh, p.NativeName, p.NameFull, p.Team, p.TeamZh, p.CountryZh,
			}, " "))
			if !strings.Contains(haystack, q) {
				continue
			}
		}
		matched = append(matched, p)
	}

	total := len(matched)
	if offset >= total {
		return &PlayersSearchResponse{
			Items:        []PlayerSummary{},
			Total:        total,
			RegionFacets: ov.RegionFacets,
			RoleFacets:   ov.RoleFacets,
		}, nil
	}
	end := offset + limit
	if end > total {
		end = total
	}
	page := make([]PlayerSummary, end-offset)
	copy(page, matched[offset:end])
	var needsEnrich []int
	for i := range page {
		if page[i].PortraitURL == "" && page[i].NativeName == "" {
			needsEnrich = append(needsEnrich, i)
		}
	}
	if len(needsEnrich) > 0 {
		riot := s.fetchRiotEsportsAssets(ctx)
		s.enrichPlayerSummaries(ctx, page, nil, riot.PlayerPortraits)
	}

	return &PlayersSearchResponse{
		Items:        page,
		Total:        total,
		RegionFacets: ov.RegionFacets,
		RoleFacets:   ov.RoleFacets,
	}, nil
}

// GetTournamentDetail loads complete standings, full rosters, matches, scoreboard games & pick/ban stats.
func (s *Service) GetTournamentDetail(ctx context.Context, basePage string) (*TournamentDetailResponse, error) {
	base := BaseTournamentKey(basePage)
	if base == "" {
		return nil, errors.New("missing tournament overview page")
	}
	cacheKey := "tournaments/" + hashKey(base) + ".json"
	var cached TournamentDetailResponse
	ttl := tournamentArchiveTTL
	if ExtractYear("", "", base) >= time.Now().Year()-1 {
		ttl = tournamentRecentTTL
	}
	if s.readDiskJSON(cacheKey, ttl, &cached) && cached.Summary.OverviewPage != "" {
		return &cached, nil
	}

	res, err := s.doFlight("tour:"+strings.ToLower(base), func() (any, error) {
		return s.buildTournamentDetail(ctx, base, cacheKey)
	})
	if err != nil {
		return nil, err
	}
	return res.(*TournamentDetailResponse), nil
}

func (s *Service) buildTournamentDetail(ctx context.Context, base, cacheKey string) (*TournamentDetailResponse, error) {
	ov, err := s.GetOverview(ctx, false)
	if err != nil {
		return nil, err
	}
	champs := s.ensureChampions(ctx)
	riot := s.fetchRiotEsportsAssets(ctx)
	playerPortraits := make(map[string]string, len(ov.HotPlayers)+len(riot.PlayerPortraits))
	for k, v := range riot.PlayerPortraits {
		playerPortraits[k] = v
	}
	for _, p := range ov.HotPlayers {
		if p.PortraitURL != "" {
			lk := strings.ToLower(p.ID)
			if existing, ok := playerPortraits[lk]; !ok || strings.Contains(existing, "silhouette") {
				playerPortraits[lk] = p.PortraitURL
			}
		}
	}

	var summary TournamentSummary
	found := false
	for _, w := range ov.Worlds {
		if strings.EqualFold(w.OverviewPage, base) {
			summary = w
			found = true
			break
		}
	}
	if !found {
		for _, m := range ov.Msi {
			if strings.EqualFold(m.OverviewPage, base) {
				summary = m
				found = true
				break
			}
		}
	}
	if !found {
		return nil, fmt.Errorf("tournament not found in official Worlds/MSI catalog: %s", base)
	}

	escBase := escapeCargoStr(base)
	escBaseUnder := escapeCargoStr(strings.ReplaceAll(base, " ", "_"))
	pageWhere := fmt.Sprintf("(OverviewPage='%s' OR OverviewPage LIKE '%s/%%' OR OverviewPage='%s' OR OverviewPage LIKE '%s/%%')",
		escBase, escBase, escBaseUnder, escBaseUnder)

	// 1. Results
	resRows, err := s.cargoQueryAll(ctx, cargoQueryParams{
		Tables: "TournamentResults",
		Fields: "OverviewPage,Place,Place_Number,Team,Prize,Prize_USD,Phase,Event",
		Where:  pageWhere,
	})
	if err != nil {
		return nil, err
	}

	// 2. Rosters
	rosterRows, err := s.cargoQueryAll(ctx, cargoQueryParams{
		Tables: "TournamentRosters",
		Fields: "OverviewPage,Team,Region,RosterLinks,Roles,Short,Flags",
		Where:  pageWhere,
	})
	if err != nil {
		return nil, err
	}

	// 3. Schedule, Games & MatchScheduleGame VOD links
	matchRows, matchErr := s.cargoQueryAll(ctx, cargoQueryParams{
		Tables:  "MatchSchedule",
		Fields:  "OverviewPage,Tab,MatchId,N_MatchInTab,N_TabInPage,Team1,Team2,Team1Score,Team2Score,Winner,BestOf,DateTime_UTC,Round,VodHighlights,VodInterview",
		Where:   pageWhere,
		OrderBy: "DateTime_UTC ASC",
	})
	gameRows, gameErr := s.cargoQueryAll(ctx, cargoQueryParams{
		Tables:  "ScoreboardGames",
		Fields:  "OverviewPage,GameId,Team1,Team2,Winner,Gamelength,DateTime_UTC,Patch,Team1Bans,Team2Bans,Team1Picks,Team2Picks",
		Where:   pageWhere,
		OrderBy: "DateTime_UTC DESC",
	})
	vodRows, _ := s.cargoQueryAll(ctx, cargoQueryParams{
		Tables: "MatchScheduleGame",
		Fields: "OverviewPage,GameId,MatchId,N_GameInMatch,Vod,VodPB,VodGameStart,VodPostgame,VodHighlights",
		Where:  pageWhere,
	})
	vodByGameID := make(map[string]map[string]string, len(vodRows))
	for _, vr := range vodRows {
		if gid := strings.TrimSpace(vr["GameId"]); gid != "" {
			vodByGameID[gid] = vr
		}
	}

	// Build team roster map & collect all teams.
	teamSet := make(map[string]bool)
	rosterByTeam := make(map[string][]RosterMember)
	teamMeta := make(map[string][2]string) // [short, region]

	for _, rr := range rosterRows {
		if !strings.EqualFold(BaseTournamentKey(rr["OverviewPage"]), base) || isShowmatchSubpage(rr["OverviewPage"]) {
			continue
		}
		team := strings.TrimSpace(rr["Team"])
		if team == "" {
			continue
		}
		teamSet[team] = true
		tk := strings.ToLower(team)
		teamMeta[tk] = [2]string{strings.TrimSpace(rr["Short"]), strings.TrimSpace(rr["Region"])}

		links := ParseDelimiterList(rr["RosterLinks"])
		roles := ParseDelimiterList(rr["Roles"])
		flags := ParseDelimiterList(rr["Flags"])
		members := rosterByTeam[tk]
		seenM := make(map[string]bool)
		for _, m := range members {
			seenM[strings.ToLower(m.PlayerID)] = true
		}
		for i, lid := range links {
			pid := strings.TrimSpace(lid)
			if pid == "" || seenM[strings.ToLower(pid)] {
				continue
			}
			seenM[strings.ToLower(pid)] = true
			role := ""
			if i < len(roles) {
				role = roles[i]
			}
			flag := ""
			if i < len(flags) {
				flag = flags[i]
			}
			members = append(members, RosterMember{
				PlayerID:    pid,
				DisplayName: pid,
				Role:        role,
				RoleZh:      TranslateRole(role),
				Flag:        flag,
				CountryZh:   TranslateCountry(flag),
				PortraitURL: playerPortraits[strings.ToLower(pid)],
			})
		}
		rosterByTeam[tk] = members
	}

	standingMap := make(map[string]TeamStanding)
	for _, rs := range resRows {
		if !strings.EqualFold(BaseTournamentKey(rs["OverviewPage"]), base) || isShowmatchSubpage(rs["OverviewPage"]) {
			continue
		}
		team := strings.TrimSpace(rs["Team"])
		if team == "" {
			continue
		}
		teamSet[team] = true
		tk := strings.ToLower(team)
		ov := strings.TrimSpace(rs["OverviewPage"])
		isRoot := strings.EqualFold(strings.ReplaceAll(ov, "_", " "), base)
		pNum := parsePlaceNum(rs["Place_Number"], rs["Place"])
		prev, exists := standingMap[tk]
		if !exists || (!prev.hasRoot(base) && isRoot) || (pNum > 0 && (prev.PlaceNumber == 0 || pNum < prev.PlaceNumber)) {
			standingMap[tk] = TeamStanding{
				Place:       strings.TrimSpace(rs["Place"]),
				PlaceLabel:  FormatPlacementLabel(pNum, rs["Place"]),
				PlaceNumber: pNum,
				Team:        team,
				TeamZh:      TranslateTeamName(team),
				Prize:       strings.TrimSpace(rs["Prize"]),
				PrizeUsd:    strings.TrimSpace(rs["Prize_USD"]),
				Phase:       ov,
			}
		}
	}
	// Ensure teams that only have rosters (e.g. upcoming tournament or missing result row) also show up.
	for tk, members := range rosterByTeam {
		if _, exists := standingMap[tk]; !exists && len(members) > 0 {
			// Reconstruct original team casing cleanly.
			orig := ""
			for t := range teamSet {
				if strings.EqualFold(t, tk) {
					orig = t
					break
				}
			}
			if orig != "" {
				standingMap[tk] = TeamStanding{
					Place:       "-",
					PlaceLabel:  "-",
					PlaceNumber: 999,
					Team:        orig,
					TeamZh:      TranslateTeamName(orig),
				}
			}
		}
	}

	for _, mr := range matchRows {
		if t1 := strings.TrimSpace(mr["Team1"]); t1 != "" {
			teamSet[t1] = true
		}
		if t2 := strings.TrimSpace(mr["Team2"]); t2 != "" {
			teamSet[t2] = true
		}
	}
	logos := s.fetchTeamLogos(ctx, mapKeys(teamSet))
	for k, v := range riot.TeamLogos {
		if _, ok := logos[k]; !ok {
			logos[k] = v
		}
	}

	standings := make([]TeamStanding, 0, len(standingMap))
	for tk, st := range standingMap {
		meta := teamMeta[tk]
		st.TeamShort = meta[0]
		st.Region = meta[1]
		st.RegionZh = TranslateRegion(meta[1])
		st.TeamLogoURL = logos[tk]
		st.Roster = rosterByTeam[tk]
		if st.PlaceNumber == 999 {
			st.PlaceNumber = 0
		}
		standings = append(standings, st)
	}
	sort.Slice(standings, func(i, j int) bool {
		pi, pj := standings[i].PlaceNumber, standings[j].PlaceNumber
		if pi == 0 {
			pi = 9999
		}
		if pj == 0 {
			pj = 9999
		}
		if pi != pj {
			return pi < pj
		}
		return standings[i].Team < standings[j].Team
	})

	matches := make([]MatchEntry, 0, len(matchRows))
	for _, mr := range matchRows {
		if !strings.EqualFold(BaseTournamentKey(mr["OverviewPage"]), base) {
			continue
		}
		t1 := strings.TrimSpace(mr["Team1"])
		t2 := strings.TrimSpace(mr["Team2"])
		t1Display := TranslateTeamName(t1)
		t2Display := TranslateTeamName(t2)
		vodHi := strings.TrimSpace(mr["VodHighlights"])
		vodInt := strings.TrimSpace(mr["VodInterview"])
		ytDirect := firstNonEmpty(vodHi, vodInt)
		if ytDirect == "" {
			ytDirect = BuildYouTubeVideoSearchURL(summary.Code, summary.EventType, t1Display, "vs", t2Display)
		}
		biliURL := BuildBilibiliVideoSearchURL(summary.Code, t1Display, "vs", t2Display)
		matches = append(matches, MatchEntry{
			MatchID:         strings.TrimSpace(mr["MatchId"]),
			Tab:             strings.TrimSpace(mr["Tab"]),
			Round:           strings.TrimSpace(mr["Round"]),
			NMatchInTab:     atoiZero(pickFirstField(mr, "N MatchInTab", "N_MatchInTab")),
			NTabInPage:      atoiZero(pickFirstField(mr, "N TabInPage", "N_TabInPage")),
			BestOf:          strings.TrimSpace(mr["BestOf"]),
			Team1:           t1,
			Team1Zh:         t1Display,
			Team1Logo:       logos[strings.ToLower(t1)],
			Team2:           t2,
			Team2Zh:         t2Display,
			Team2Logo:       logos[strings.ToLower(t2)],
			Score1:          strings.TrimSpace(mr["Team1Score"]),
			Score2:          strings.TrimSpace(mr["Team2Score"]),
			Winner:          strings.TrimSpace(mr["Winner"]),
			DateTimeUTC:     pickDateTime(mr),
			VodHighlightURL: vodHi,
			VodInterviewURL: vodInt,
			BilibiliURL:     biliURL,
			YouTubeURL:      ytDirect,
		})
	}

	// Build GameEntry list + ChampionPickStat aggregation.
	type champStatAcc struct {
		ref   ChampionRef
		picks int
		bans  int
		wins  int
	}
	statMap := make(map[string]*champStatAcc)
	getAcc := func(raw string) (*champStatAcc, ChampionRef) {
		ref := s.resolveChampionRef(champs, raw)
		key := strings.ToLower(ref.NameEn)
		acc, ok := statMap[key]
		if !ok {
			acc = &champStatAcc{ref: ref}
			statMap[key] = acc
		}
		return acc, ref
	}

	games := make([]GameEntry, 0, len(gameRows))
	for _, gr := range gameRows {
		if !strings.EqualFold(BaseTournamentKey(gr["OverviewPage"]), base) {
			continue
		}
		winnerSide := strings.TrimSpace(gr["Winner"]) // "1" or "2"
		t1BansRaw := ParseCommaList(gr["Team1Bans"])
		t2BansRaw := ParseCommaList(gr["Team2Bans"])
		t1PicksRaw := ParseCommaList(gr["Team1Picks"])
		t2PicksRaw := ParseCommaList(gr["Team2Picks"])

		toRefs := func(raws []string, isBan, sideWon bool) []ChampionRef {
			refs := make([]ChampionRef, 0, len(raws))
			for _, name := range raws {
				acc, ref := getAcc(name)
				if isBan {
					acc.bans++
				} else {
					acc.picks++
					if sideWon {
						acc.wins++
					}
				}
				refs = append(refs, ref)
			}
			return refs
		}

		gid := strings.TrimSpace(gr["GameId"])
		vr := vodByGameID[gid]
		gTeam1 := TranslateTeamName(gr["Team1"])
		gTeam2 := TranslateTeamName(gr["Team2"])
		gNum := atoiZero(pickFirstField(vr, "N GameInMatch", "N_GameInMatch"))
		vodURL := firstNonEmpty(vr["VodGameStart"], vr["VodPB"], vr["Vod"], vr["VodHighlights"], vr["VodPostgame"])
		ytURL := vodURL
		if ytURL == "" {
			if gNum > 0 {
				ytURL = BuildYouTubeVideoSearchURL(summary.Code, gTeam1, "vs", gTeam2, fmt.Sprintf("Game %d", gNum))
			} else {
				ytURL = BuildYouTubeVideoSearchURL(summary.Code, gTeam1, "vs", gTeam2)
			}
		}
		biliGameURL := BuildBilibiliVideoSearchURL(summary.Code, gTeam1, "vs", gTeam2)
		if gNum > 0 {
			biliGameURL = BuildBilibiliVideoSearchURL(summary.Code, gTeam1, "vs", gTeam2, fmt.Sprintf("G%d", gNum))
		}

		games = append(games, GameEntry{
			GameID:      gid,
			MatchID:     strings.TrimSpace(vr["MatchId"]),
			GameInMatch: gNum,
			Team1:       gTeam1,
			Team2:       gTeam2,
			Winner:      winnerSide,
			Gamelength:  strings.TrimSpace(gr["Gamelength"]),
			Patch:       strings.TrimSpace(gr["Patch"]),
			DateTimeUTC: pickDateTime(gr),
			Team1Bans:   toRefs(t1BansRaw, true, false),
			Team2Bans:   toRefs(t2BansRaw, true, false),
			Team1Picks:  toRefs(t1PicksRaw, false, winnerSide == "1"),
			Team2Picks:  toRefs(t2PicksRaw, false, winnerSide == "2"),
			VodURL:      vodURL,
			BilibiliURL: biliGameURL,
			YouTubeURL:  ytURL,
		})
	}

	champStats := make([]ChampionPickStat, 0, len(statMap))
	totalGames := len(games)
	for _, acc := range statMap {
		wr := 0.0
		if acc.picks > 0 {
			wr = math.Round(float64(acc.wins)*1000/float64(acc.picks)) / 10.0
		}
		pres := 0.0
		if totalGames > 0 {
			pres = math.Round(float64(acc.picks+acc.bans)*1000/float64(totalGames)) / 10.0
		}
		champStats = append(champStats, ChampionPickStat{
			Champion:    acc.ref,
			Picks:       acc.picks,
			Bans:        acc.bans,
			Wins:        acc.wins,
			WinRate:     wr,
			PresencePct: pres,
		})
	}
	sort.Slice(champStats, func(i, j int) bool {
		ti := champStats[i].Picks + champStats[i].Bans
		tj := champStats[j].Picks + champStats[j].Bans
		if ti != tj {
			return ti > tj
		}
		return champStats[i].Picks > champStats[j].Picks
	})

	detail := &TournamentDetailResponse{
		Summary:       summary,
		Standings:     standings,
		Matches:       matches,
		Games:         games,
		ChampionStats: champStats,
		TotalGames:    totalGames,
	}
	if !((matchErr != nil || gameErr != nil) && len(matches) == 0 && len(games) == 0) {
		_ = s.writeDiskJSON(cacheKey, detail)
	}
	return detail, nil
}

func isShowmatchSubpage(ov string) bool {
	low := strings.ToLower(strings.TrimSpace(ov))
	return strings.Contains(low, "showmatch") ||
		strings.Contains(low, "show match") ||
		strings.Contains(low, "show_match") ||
		strings.Contains(low, "all-star") ||
		strings.Contains(low, "exhibition") ||
		strings.Contains(low, "charity") ||
		strings.Contains(low, "/1v1")
}

func (ts TeamStanding) hasRoot(base string) bool {
	return strings.EqualFold(strings.ReplaceAll(ts.Phase, "_", " "), base)
}

// GetPlayerDetail loads full bio, localized info, portraits gallery, S/MSI honors, appearances, champion pool, and game log.
func (s *Service) GetPlayerDetail(ctx context.Context, playerID string) (*PlayerDetailResponse, error) {
	pid := strings.TrimSpace(playerID)
	if pid == "" {
		return nil, errors.New("missing player id")
	}
	cacheKey := "players/" + hashKey(strings.ToLower(pid)) + ".json"
	var cached PlayerDetailResponse
	if s.readDiskJSON(cacheKey, playerDetailTTL, &cached) && cached.Summary.ID != "" {
		return &cached, nil
	}

	ov, err := s.GetOverview(ctx, false)
	if err != nil {
		return nil, err
	}
	champs := s.ensureChampions(ctx)
	riot := s.fetchRiotEsportsAssets(ctx)

	var baseSummary PlayerSummary
	found := false
	for _, p := range ov.HotPlayers {
		if strings.EqualFold(p.ID, pid) || strings.EqualFold(p.OverviewPage, pid) {
			baseSummary = p
			found = true
			pid = p.ID
			break
		}
	}
	if !found {
		baseSummary = PlayerSummary{
			ID:           pid,
			OverviewPage: pid,
			DisplayName:  pid,
			NameZh:       TranslatePlayerName(pid, "", ""),
		}
	}

	escPID := escapeCargoStr(pid)

	// 1. Players bio row.
	pRows, _ := s.cargoQuery(ctx, cargoQueryParams{
		Tables: "Players",
		Fields: "ID,OverviewPage,Player,Name,NativeName,NameFull,Country,Age,Birthdate,Residency,Role,Team,IsRetired,Contract,FavChamps,SoloqueueIds,Image,Twitter,Stream",
		Where:  fmt.Sprintf("OverviewPage='%s' OR ID='%s'", escPID, escPID),
		Limit:  5,
	})

	var detail PlayerDetailResponse
	detail.Summary = baseSummary
	detail.Honors = append([]HonorItem(nil), baseSummary.Honors...)

	if len(pRows) > 0 {
		pr := pRows[0]
		native := strings.TrimSpace(pr["NativeName"])
		full := strings.TrimSpace(pr["NameFull"])
		if native != "" {
			detail.Summary.NativeName = native
		}
		if full != "" {
			detail.Summary.NameFull = full
		}
		detail.Summary.NameZh = TranslatePlayerName(pid, native, full)
		if c := strings.TrimSpace(pr["Country"]); c != "" {
			detail.Summary.Country = c
			detail.Summary.CountryZh = TranslateCountry(c)
		}
		detail.Summary.Age = strings.TrimSpace(pr["Age"])
		detail.Summary.IsRetired = strings.EqualFold(strings.TrimSpace(pr["IsRetired"]), "Yes") || strings.TrimSpace(pr["IsRetired"]) == "1"
		if r := strings.TrimSpace(pr["Role"]); r != "" {
			detail.Summary.Role = r
			detail.Summary.RoleZh = TranslateRole(r)
			detail.Summary.RoleBucket = CanonicalPrimaryRole(r)
		}
		if t := strings.TrimSpace(pr["Team"]); t != "" {
			detail.Summary.Team = t
			detail.Summary.TeamZh = TranslateTeamName(t)
			logos := s.fetchTeamLogos(ctx, []string{t})
			if logo := logos[strings.ToLower(t)]; logo != "" {
				detail.Summary.TeamLogoURL = logo
			}
		}
		if img := strings.TrimSpace(pr["Image"]); img != "" && detail.Summary.PortraitURL == "" {
			detail.Summary.PortraitURL = BuildFileProxyURL(img)
		}
		detail.Birthdate = strings.TrimSpace(pr["Birthdate"])
		detail.Residency = strings.TrimSpace(pr["Residency"])
		detail.ResidencyZh = TranslateRegion(detail.Residency)
		detail.Contract = CleanWikitext(pr["Contract"])
		detail.Twitter = strings.TrimSpace(pr["Twitter"])
		detail.Stream = strings.TrimSpace(pr["Stream"])
		detail.SoloqueueIDs = ParseSoloqueueIDs(pr["SoloqueueIds"])
		for _, fc := range ParseCommaList(pr["FavChamps"]) {
			detail.FavChamps = append(detail.FavChamps, s.resolveChampionRef(champs, fc))
		}
	}

	// 2. Historical Portrait Gallery (PlayerImages), sorted by real extracted year + split + Headshot type so newest portraits always win.
	imgRows, _ := s.cargoQuery(ctx, cargoQueryParams{
		Tables: "PlayerImages",
		Fields: "FileName,Link,Team,Tournament,ImageType,Caption,SortDate,IsProfileImage",
		Where:  fmt.Sprintf("Link='%s'", escPID),
		Limit:  100,
	})
	type scoredImg struct {
		item  PlayerImageItem
		score int
	}
	var scoredImgs []scoredImg
	seenImg := make(map[string]bool)
	for _, ir := range imgRows {
		fn := strings.TrimSpace(ir["FileName"])
		if fn == "" || seenImg[fn] {
			continue
		}
		seenImg[fn] = true
		item := PlayerImageItem{
			FileName:   fn,
			ImageURL:   BuildFileProxyURL(fn),
			Team:       strings.TrimSpace(ir["Team"]),
			Tournament: strings.TrimSpace(ir["Tournament"]),
			ImageType:  strings.TrimSpace(ir["ImageType"]),
			Caption:    CleanWikitext(ir["Caption"]),
			SortDate:   strings.TrimSpace(ir["SortDate"]),
		}
		scoredImgs = append(scoredImgs, scoredImg{item: item, score: scorePlayerImageRow(ir)})
	}
	sort.Slice(scoredImgs, func(i, j int) bool {
		if scoredImgs[i].score != scoredImgs[j].score {
			return scoredImgs[i].score > scoredImgs[j].score
		}
		return scoredImgs[i].item.FileName > scoredImgs[j].item.FileName
	})
	for _, si := range scoredImgs {
		detail.Images = append(detail.Images, si.item)
	}
	if riotURL := riot.PlayerPortraits[strings.ToLower(pid)]; riotURL != "" {
		detail.Summary.PortraitURL = riotURL
	} else if len(detail.Images) > 0 {
		detail.Summary.PortraitURL = detail.Images[0].ImageURL
	}

	// 3. Worlds & MSI Appearances from rosters & standings map.
	edByKey := make(map[string]TournamentSummary)
	for _, w := range ov.Worlds {
		edByKey[w.OverviewPage] = w
	}
	for _, m := range ov.Msi {
		edByKey[m.OverviewPage] = m
	}

	rosterAppearRows, _ := s.cargoQuery(ctx, cargoQueryParams{
		Tables: "TournamentRosters=TR,Tournaments=T",
		JoinOn: "TR.OverviewPage=T.OverviewPage",
		Fields: "TR.OverviewPage,TR.Team,TR.RosterLinks,TR.Roles,T.League,T.Region",
		Where:  fmt.Sprintf("(T.League='World Championship' OR T.League='Mid-Season Invitational') AND TR.RosterLinks LIKE '%%%s%%'", escPID),
		Limit:  200,
	})
	// Fetch results lookup per relevant base page.
	resRows, _ := s.cargoQueryAll(ctx, cargoQueryParams{
		Tables: "TournamentResults=TR,Tournaments=T",
		JoinOn: "TR.OverviewPage=T.OverviewPage",
		Fields: "TR.OverviewPage,TR.Place,TR.Place_Number,TR.Team,TR.Prize_USD,T.League,T.Region",
		Where:  "(T.League='World Championship' OR T.League='Mid-Season Invitational')",
	})
	resMap := make(map[string]map[string][3]string) // base -> lower(team) -> [place, placeNum, prizeUsd]
	for _, rr := range resRows {
		if !IsOfficialWorldsOrMsiOverview(rr["OverviewPage"], rr["League"], rr["Region"]) {
			continue
		}
		base := BaseTournamentKey(rr["OverviewPage"])
		tm := strings.ToLower(strings.TrimSpace(rr["Team"]))
		if tm == "" {
			continue
		}
		if resMap[base] == nil {
			resMap[base] = make(map[string][3]string)
		}
		pNum := parsePlaceNum(rr["Place_Number"], rr["Place"])
		isRoot := strings.EqualFold(strings.ReplaceAll(rr["OverviewPage"], "_", " "), base)
		if cur, ok := resMap[base][tm]; !ok || isRoot || (pNum > 0 && atoiZero(cur[1]) == 0) {
			resMap[base][tm] = [3]string{strings.TrimSpace(rr["Place"]), strconv.Itoa(pNum), strings.TrimSpace(rr["Prize_USD"])}
		}
	}

	appSeen := make(map[string]bool)
	appTeams := make(map[string]bool)
	for _, rr := range rosterAppearRows {
		ovp := strings.TrimSpace(rr["OverviewPage"])
		if !IsOfficialWorldsOrMsiOverview(ovp, rr["League"], rr["Region"]) {
			continue
		}
		links := ParseDelimiterList(rr["RosterLinks"])
		roles := ParseDelimiterList(rr["Roles"])
		role := ""
		matchedExact := false
		for i, lid := range links {
			if strings.EqualFold(strings.TrimSpace(lid), pid) {
				matchedExact = true
				if i < len(roles) {
					role = roles[i]
				}
				break
			}
		}
		if !matchedExact {
			continue
		}
		base := BaseTournamentKey(ovp)
		team := strings.TrimSpace(rr["Team"])
		ak := base + "|" + strings.ToLower(team)
		if appSeen[ak] {
			continue
		}
		appSeen[ak] = true
		appTeams[team] = true

		ed := edByKey[base]
		if ed.OverviewPage == "" {
			evType := EventTypeForLeague(rr["League"], ovp)
			yr := ExtractYear("", "", base)
			ed = TournamentSummary{
				OverviewPage: base,
				EventType:    evType,
				Code:         TournamentShortCode(evType, yr, base),
				NameZh:       TranslateTournamentName(evType, yr, base, base),
				Year:         yr,
			}
		}
		rInfo := resMap[base][strings.ToLower(team)]
		detail.Appearances = append(detail.Appearances, TournamentAppearance{
			TournamentPage: base,
			TournamentName: ed.NameZh,
			EventType:      ed.EventType,
			Code:           ed.Code,
			Year:           ed.Year,
			Team:           team,
			TeamZh:         TranslateTeamName(team),
			Role:           role,
			RoleZh:         TranslateRole(role),
			Place:          rInfo[0],
			PlaceNumber:    atoiZero(rInfo[1]),
			PrizeUsd:       rInfo[2],
		})
	}
	appLogos := s.fetchTeamLogos(ctx, mapKeys(appTeams))
	for i := range detail.Appearances {
		detail.Appearances[i].TeamLogoURL = appLogos[strings.ToLower(detail.Appearances[i].Team)]
	}
	sort.Slice(detail.Appearances, func(i, j int) bool {
		if detail.Appearances[i].Year != detail.Appearances[j].Year {
			return detail.Appearances[i].Year > detail.Appearances[j].Year
		}
		return detail.Appearances[i].EventType > detail.Appearances[j].EventType
	})

	// 4. ScoreboardPlayers across Worlds & MSI.
	spRows, _ := s.cargoQueryAll(ctx, cargoQueryParams{
		Tables:  "ScoreboardPlayers=SP,Tournaments=T,ScoreboardGames=SG",
		JoinOn:  "SP.OverviewPage=T.OverviewPage,SP.GameId=SG.GameId",
		Fields:  "SP.OverviewPage,SP.Link,SP.Team,SP.Champion,SP.Kills,SP.Deaths,SP.Assists,SP.CS,SP.Gold,SP.DamageToChampions,SP.Role,SP.PlayerWin,T.League,T.Region,SG.Team1,SG.Team2,SG.DateTime_UTC,SG.Gamelength",
		Where:   fmt.Sprintf("SP.Link='%s' AND (T.League='World Championship' OR T.League='Mid-Season Invitational')", escPID),
		OrderBy: "SG.DateTime_UTC DESC",
	})

	type champAcc struct {
		ref    ChampionRef
		games  int
		wins   int
		k, d, a int
		cs     int
		dmg    int
	}
	pool := make(map[string]*champAcc)
	var sumK, sumD, sumA, sumCS, sumGold, sumDmg int

	for _, sr := range spRows {
		ovp := strings.TrimSpace(sr["OverviewPage"])
		if !IsOfficialWorldsOrMsiOverview(ovp, sr["League"], sr["Region"]) {
			continue
		}
		base := BaseTournamentKey(ovp)
		evType := EventTypeForLeague(sr["League"], ovp)
		yr := ExtractYear("", "", base)
		tNameZh := TranslateTournamentName(evType, yr, base, base)

		team := TranslateTeamName(strings.TrimSpace(sr["Team"]))
		t1 := strings.TrimSpace(sr["Team1"])
		t2 := strings.TrimSpace(sr["Team2"])
		oppRaw := t1
		if strings.EqualFold(strings.TrimSpace(sr["Team"]), t1) {
			oppRaw = t2
		}
		opp := TranslateTeamName(oppRaw)

		win := strings.EqualFold(strings.TrimSpace(sr["PlayerWin"]), "Yes")
		k := atoiZero(sr["Kills"])
		d := atoiZero(sr["Deaths"])
		a := atoiZero(sr["Assists"])
		cs := atoiZero(sr["CS"])
		gold := atoiZero(sr["Gold"])
		dmg := atoiZero(sr["DamageToChampions"])
		role := strings.TrimSpace(sr["Role"])
		cRef := s.resolveChampionRef(champs, sr["Champion"])

		detail.CareerStats.Games++
		if evType == "Worlds" {
			detail.CareerStats.WorldsGames++
		} else if evType == "MSI" {
			detail.CareerStats.MsiGames++
		}
		if win {
			detail.CareerStats.Wins++
		} else {
			detail.CareerStats.Losses++
		}
		sumK += k
		sumD += d
		sumA += a
		sumCS += cs
		sumGold += gold
		sumDmg += dmg

		ck := strings.ToLower(cRef.NameEn)
		ca, ok := pool[ck]
		if !ok {
			ca = &champAcc{ref: cRef}
			pool[ck] = ca
		}
		ca.games++
		if win {
			ca.wins++
		}
		ca.k += k
		ca.d += d
		ca.a += a
		ca.cs += cs
		ca.dmg += dmg

		detail.RecentGames = append(detail.RecentGames, PlayerMatchGame{
			TournamentPage: base,
			TournamentName: tNameZh,
			EventType:      evType,
			DateTimeUTC:    pickDateTime(sr),
			Team:           team,
			Opponent:       opp,
			Role:           role,
			RoleZh:         TranslateRole(role),
			Champion:       cRef,
			Win:            win,
			Kills:          k,
			Deaths:         d,
			Assists:        a,
			Cs:             cs,
			Gold:           gold,
			Damage:         dmg,
			Gamelength:     strings.TrimSpace(sr["Gamelength"]),
			BilibiliURL:    BuildBilibiliVideoSearchURL(edCodeOrYear(yr, evType), team, "vs", opp, pid),
			YouTubeURL:     BuildYouTubeVideoSearchURL(edCodeOrYear(yr, evType), team, "vs", opp, pid),
		})
	}

	if g := detail.CareerStats.Games; g > 0 {
		detail.CareerStats.WinRate = round1(float64(detail.CareerStats.Wins) * 100 / float64(g))
		detail.CareerStats.AvgKills = round1(float64(sumK) / float64(g))
		detail.CareerStats.AvgDeaths = round1(float64(sumD) / float64(g))
		detail.CareerStats.AvgAssists = round1(float64(sumA) / float64(g))
		denom := float64(sumD)
		if denom < 1 {
			denom = 1
		}
		detail.CareerStats.Kda = round2(float64(sumK+sumA) / denom)
		detail.CareerStats.AvgCs = round1(float64(sumCS) / float64(g))
		detail.CareerStats.AvgGold = round1(float64(sumGold) / float64(g))
		detail.CareerStats.AvgDamage = round1(float64(sumDmg) / float64(g))
	}
	detail.CareerStats.UniqueChampions = len(pool)

	for _, ca := range pool {
		denom := float64(ca.d)
		if denom < 1 {
			denom = 1
		}
		detail.ChampionPool = append(detail.ChampionPool, PlayerChampionStat{
			Champion:   ca.ref,
			Games:      ca.games,
			Wins:       ca.wins,
			WinRate:    round1(float64(ca.wins) * 100 / float64(ca.games)),
			AvgKills:   round1(float64(ca.k) / float64(ca.games)),
			AvgDeaths:  round1(float64(ca.d) / float64(ca.games)),
			AvgAssists: round1(float64(ca.a) / float64(ca.games)),
			Kda:        round2(float64(ca.k+ca.a) / denom),
			AvgCs:      round1(float64(ca.cs) / float64(ca.games)),
			AvgDamage:  round1(float64(ca.dmg) / float64(ca.games)),
		})
	}
	sort.Slice(detail.ChampionPool, func(i, j int) bool {
		if detail.ChampionPool[i].Games != detail.ChampionPool[j].Games {
			return detail.ChampionPool[i].Games > detail.ChampionPool[j].Games
		}
		return detail.ChampionPool[i].WinRate > detail.ChampionPool[j].WinRate
	})

	_ = s.writeDiskJSON(cacheKey, &detail)
	return &detail, nil
}

// ServeFileProxy resolves a Fandom/Leaguepedia File:<name> via API imageinfo, caches image bytes, and streams to client.
func (s *Service) ServeFileProxy(w http.ResponseWriter, r *http.Request) {
	rawName := strings.TrimSpace(r.URL.Query().Get("name"))
	if rawName == "" || len(rawName) > 220 || strings.Contains(rawName, "..") || strings.ContainsAny(rawName, "\\/") {
		http.Error(w, "invalid file name", http.StatusBadRequest)
		return
	}
	rawName = strings.TrimPrefix(rawName, "File:")
	rawName = strings.TrimPrefix(rawName, "file:")

	cdnURL, err := s.resolveFandomFileURL(r.Context(), rawName)
	if err != nil || cdnURL == "" {
		http.Error(w, "file not found", http.StatusNotFound)
		return
	}
	s.streamCachedImage(w, r, cdnURL)
}

// ServeImageProxy fetches and caches an image strictly from allowlisted LoL Esports CDNs.
func (s *Service) ServeImageProxy(w http.ResponseWriter, r *http.Request) {
	rawURL := strings.TrimSpace(r.URL.Query().Get("u"))
	if rawURL == "" {
		http.Error(w, "missing u", http.StatusBadRequest)
		return
	}
	if !s.isAllowedImageURL(rawURL) {
		http.Error(w, "disallowed image host", http.StatusForbidden)
		return
	}
	s.streamCachedImage(w, r, rawURL)
}

func (s *Service) isAllowedImageURL(raw string) bool {
	u, err := url.Parse(raw)
	if err != nil {
		return false
	}
	// Allow test server host matching configured API/DataDragon bases too.
	for _, base := range []string{s.cfg.LeaguepediaAPIURL, s.cfg.DataDragonBaseURL} {
		if bu, err := url.Parse(base); err == nil && strings.EqualFold(u.Host, bu.Host) {
			return true
		}
	}
	if u.Scheme != "https" {
		return false
	}
	h := strings.ToLower(u.Hostname())
	allowedSuffixes := []string{
		"static.wikia.nocookie.net",
		"vignette.wikia.nocookie.net",
		"lol.fandom.com",
		"liquipedia.net",
		"ddragon.leagueoflegends.com",
		"static.lolesports.com",
		"am-a.akamaihd.net",
		"lolstatic-a.akamaihd.net",
	}
	for _, sfx := range allowedSuffixes {
		if h == sfx || strings.HasSuffix(h, "."+sfx) {
			return true
		}
	}
	return false
}

func normalizeExternalImageURL(raw string) string {
	u, err := url.Parse(raw)
	if err != nil {
		return raw
	}
	h := strings.ToLower(u.Hostname())
	if strings.Contains(h, "lolesports.com") || strings.Contains(h, "akamaihd.net") {
		u.Scheme = "https"
	}
	if strings.Contains(h, "nocookie.net") || strings.Contains(h, "fandom.com") {
		q := u.Query()
		if q.Get("format") == "" {
			q.Set("format", "original")
			u.RawQuery = q.Encode()
		}
	}
	return u.String()
}

func (s *Service) resolveFandomFileURL(ctx context.Context, fileName string) (string, error) {
	key := strings.ToLower(strings.ReplaceAll(fileName, " ", "_"))
	s.memMu.RLock()
	if entry, ok := s.fileURLCache[key]; ok && time.Since(entry.UpdatedAt) < 30*24*time.Hour && entry.URL != "" {
		s.memMu.RUnlock()
		return entry.URL, nil
	}
	s.memMu.RUnlock()

	res, err := s.doFlight("file:"+key, func() (any, error) {
		params := url.Values{}
		params.Set("action", "query")
		params.Set("titles", "File:"+fileName)
		params.Set("prop", "imageinfo")
		params.Set("iiprop", "url|size")
		params.Set("format", "json")

		body, err := s.leaguepediaGET(ctx, params)
		if err != nil {
			return "", err
		}
		var resp struct {
			Query struct {
				Pages map[string]struct {
					Missing   string `json:"missing"`
					ImageInfo []struct {
						URL string `json:"url"`
					} `json:"imageinfo"`
				} `json:"pages"`
			} `json:"query"`
		}
		if err := json.Unmarshal(body, &resp); err != nil {
			return "", err
		}
		for _, page := range resp.Query.Pages {
			if len(page.ImageInfo) > 0 && page.ImageInfo[0].URL != "" {
				resolved := page.ImageInfo[0].URL
				s.memMu.Lock()
				s.fileURLCache[key] = cachedFileURL{URL: resolved, UpdatedAt: time.Now()}
				s.memMu.Unlock()
				s.saveFileURLDiskCache()
				return resolved, nil
			}
		}
		return "", errors.New("imageinfo missing")
	})
	if err != nil {
		return "", err
	}
	return res.(string), nil
}

func (s *Service) fetchAndCacheImageBytes(ctx context.Context, fetchURL string) ([]byte, string, error) {
	key := hashKey(fetchURL)
	var dataPath, metaPath string
	if s.cfg.CacheDir != "" {
		dataPath = filepath.Join(s.cfg.CacheDir, "images", key+".bin")
		metaPath = filepath.Join(s.cfg.CacheDir, "images", key+".ct")
		if b, err := os.ReadFile(dataPath); err == nil && len(b) > 0 {
			ct := "image/png"
			if ctb, err := os.ReadFile(metaPath); err == nil && len(ctb) > 0 {
				ct = strings.TrimSpace(string(ctb))
			}
			return b, ct, nil
		}
	}

	req, err := http.NewRequestWithContext(ctx, http.MethodGet, fetchURL, nil)
	if err != nil {
		return nil, "", err
	}
	req.Header.Set("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36")
	req.Header.Set("Accept", "image/png,image/jpeg,image/*;q=0.9,*/*;q=0.8")
	if strings.Contains(strings.ToLower(fetchURL), "nocookie.net") || strings.Contains(strings.ToLower(fetchURL), "fandom.com") {
		req.Header.Set("Referer", "https://lol.fandom.com/")
	}
	client := s.cdnClient
	if client == nil {
		client = s.httpClient
	}
	resp, err := client.Do(req)
	if err != nil {
		return nil, "", err
	}
	defer resp.Body.Close()
	if resp.StatusCode != http.StatusOK {
		return nil, "", fmt.Errorf("upstream %d", resp.StatusCode)
	}
	body, err := io.ReadAll(io.LimitReader(resp.Body, 8<<20))
	if err != nil || len(body) == 0 {
		return nil, "", errors.New("empty image")
	}
	ct := resp.Header.Get("Content-Type")
	if !strings.HasPrefix(ct, "image/") {
		ct = http.DetectContentType(body)
	}
	if dataPath != "" {
		_ = os.WriteFile(dataPath, body, 0o644)
		_ = os.WriteFile(metaPath, []byte(ct), 0o644)
	}
	return body, ct, nil
}

func (s *Service) streamCachedImage(w http.ResponseWriter, r *http.Request, targetURL string) {
	fetchURL := normalizeExternalImageURL(targetURL)
	body, ct, err := s.fetchAndCacheImageBytes(r.Context(), fetchURL)
	if err != nil {
		http.Error(w, err.Error(), http.StatusBadGateway)
		return
	}
	w.Header().Set("Content-Type", ct)
	w.Header().Set("Cache-Control", "public, max-age=86400")
	_, _ = w.Write(body)
}

func (s *Service) enrichPlayerSummaries(ctx context.Context, slice []PlayerSummary, existingLogos map[string]string, riotPortraits map[string]string) {
	// Pre-populate from official Riot LoL Esports studio portraits first (latest 2025/2026 cutouts, zero Cloudflare challenge).
	if len(riotPortraits) > 0 {
		for i := range slice {
			if slice[i].PortraitURL == "" {
				if u := riotPortraits[strings.ToLower(slice[i].ID)]; u != "" {
					slice[i].PortraitURL = u
				}
			}
		}
	}

	var need []int
	for i := range slice {
		if slice[i].PortraitURL == "" || slice[i].NativeName == "" || slice[i].Age == "" {
			need = append(need, i)
		}
	}
	if len(need) == 0 {
		return
	}
	// Batch query Players table in chunks of 45.
	for start := 0; start < len(need); start += 45 {
		end := start + 45
		if end > len(need) {
			end = len(need)
		}
		chunk := need[start:end]
		quoted := make([]string, 0, len(chunk))
		for _, idx := range chunk {
			quoted = append(quoted, "'"+escapeCargoStr(slice[idx].ID)+"'")
		}
		rows, err := s.cargoQuery(ctx, cargoQueryParams{
			Tables: "Players",
			Fields: "ID,OverviewPage,NativeName,NameFull,Country,Age,Role,Team,IsRetired,Image",
			Where:  "OverviewPage IN (" + strings.Join(quoted, ",") + ")",
			Limit:  55,
		})
		if err == nil && len(rows) > 0 {
			byID := make(map[string]map[string]string, len(rows))
			var newTeams []string
			for _, r := range rows {
				id := strings.ToLower(strings.TrimSpace(r["OverviewPage"]))
				if id == "" {
					id = strings.ToLower(strings.TrimSpace(r["ID"]))
				}
				byID[id] = r
				if t := strings.TrimSpace(r["Team"]); t != "" && existingLogos == nil {
					newTeams = append(newTeams, t)
				}
			}
			logos := existingLogos
			if logos == nil && len(newTeams) > 0 {
				logos = s.fetchTeamLogos(ctx, newTeams)
			}

			for _, idx := range chunk {
				row, ok := byID[strings.ToLower(slice[idx].ID)]
				if !ok {
					continue
				}
				native := strings.TrimSpace(row["NativeName"])
				full := strings.TrimSpace(row["NameFull"])
				if native != "" {
					slice[idx].NativeName = native
				}
				if full != "" {
					slice[idx].NameFull = full
				}
				slice[idx].NameZh = TranslatePlayerName(slice[idx].ID, native, full)
				if c := strings.TrimSpace(row["Country"]); c != "" {
					slice[idx].Country = c
					slice[idx].CountryZh = TranslateCountry(c)
				}
				if a := strings.TrimSpace(row["Age"]); a != "" {
					slice[idx].Age = a
				}
				slice[idx].IsRetired = strings.EqualFold(strings.TrimSpace(row["IsRetired"]), "Yes") || strings.TrimSpace(row["IsRetired"]) == "1"
				if t := strings.TrimSpace(row["Team"]); t != "" && slice[idx].Team == "" {
					slice[idx].Team = t
					slice[idx].TeamZh = TranslateTeamName(t)
				}
				if slice[idx].TeamLogoURL == "" && logos != nil {
					slice[idx].TeamLogoURL = logos[strings.ToLower(slice[idx].Team)]
				}
				if img := strings.TrimSpace(row["Image"]); img != "" && slice[idx].PortraitURL == "" {
					slice[idx].PortraitURL = BuildFileProxyURL(img)
				}
			}
		}

		// Always query PlayerImages scored by latest year + split + Headshot type so older Players.Image gets upgraded to newest portrait when Riot CDN lacks it.
		var checkImgIDs []string
		for _, idx := range chunk {
			if _, hasRiot := riotPortraits[strings.ToLower(slice[idx].ID)]; !hasRiot {
				checkImgIDs = append(checkImgIDs, "'"+escapeCargoStr(slice[idx].ID)+"'")
			}
		}
		if len(checkImgIDs) > 0 {
			imgRows, imgErr := s.cargoQuery(ctx, cargoQueryParams{
				Tables: "PlayerImages",
				Fields: "FileName,Link,Team,Tournament,ImageType,Caption,SortDate,IsProfileImage",
				Where:  "Link IN (" + strings.Join(checkImgIDs, ",") + ")",
				Limit:  450,
			})
			if imgErr == nil && len(imgRows) > 0 {
				bestURL := make(map[string]string, len(chunk))
				bestScore := make(map[string]int, len(chunk))
				for _, ir := range imgRows {
					lk := strings.ToLower(strings.TrimSpace(ir["Link"]))
					fn := strings.TrimSpace(ir["FileName"])
					if lk == "" || fn == "" {
						continue
					}
					sc := scorePlayerImageRow(ir)
					if cur, ok := bestScore[lk]; !ok || sc > cur {
						bestScore[lk] = sc
						bestURL[lk] = BuildFileProxyURL(fn)
					}
				}
				for _, idx := range chunk {
					lk := strings.ToLower(slice[idx].ID)
					if u, ok := bestURL[lk]; ok && u != "" {
						slice[idx].PortraitURL = u
					}
				}
			}
		}
	}
}

func (s *Service) fetchTeamLogos(ctx context.Context, teams []string) map[string]string {
	out := make(map[string]string)
	if len(teams) == 0 {
		return out
	}
	for start := 0; start < len(teams); start += 40 {
		end := start + 40
		if end > len(teams) {
			end = len(teams)
		}
		quoted := make([]string, 0, end-start)
		for _, t := range teams[start:end] {
			quoted = append(quoted, "'"+escapeCargoStr(t)+"'")
		}
		inList := strings.Join(quoted, ",")
		rows, err := s.cargoQuery(ctx, cargoQueryParams{
			Tables: "Teams",
			Fields: "Name,OverviewPage,Short,Image",
			Where:  fmt.Sprintf("Name IN (%s) OR OverviewPage IN (%s)", inList, inList),
			Limit:  80,
		})
		if err != nil {
			continue
		}
		for _, r := range rows {
			img := strings.TrimSpace(r["Image"])
			if img == "" {
				continue
			}
			urlProxy := BuildFileProxyURL(img)
			if n := strings.TrimSpace(r["Name"]); n != "" {
				out[strings.ToLower(n)] = urlProxy
			}
			if ov := strings.TrimSpace(r["OverviewPage"]); ov != "" {
				out[strings.ToLower(ov)] = urlProxy
			}
		}
	}
	return out
}

func (s *Service) ensureChampions(ctx context.Context) map[string]ChampionRef {
	s.memMu.RLock()
	if len(s.champMap) > 0 && time.Since(s.champAt) < 24*time.Hour {
		out := s.champMap
		s.memMu.RUnlock()
		return out
	}
	s.memMu.RUnlock()

	var disk struct {
		Version string                 `json:"version"`
		Map     map[string]ChampionRef `json:"map"`
	}
	if s.readDiskJSON("ddragon_champions.json", 24*time.Hour, &disk) && len(disk.Map) > 0 {
		s.memMu.Lock()
		s.champMap = disk.Map
		s.ddVer = disk.Version
		s.champAt = time.Now()
		s.memMu.Unlock()
		return disk.Map
	}

	res, err := s.doFlight("ddragon", func() (any, error) {
		verURL := strings.TrimRight(s.cfg.DataDragonBaseURL, "/") + "/api/versions.json"
		vb, err := s.simpleGET(ctx, verURL)
		if err != nil {
			return nil, err
		}
		var vers []string
		if err := json.Unmarshal(vb, &vers); err != nil || len(vers) == 0 {
			return nil, errors.New("invalid versions.json")
		}
		ver := vers[0]
		zhURL := fmt.Sprintf("%s/cdn/%s/data/zh_CN/champion.json", strings.TrimRight(s.cfg.DataDragonBaseURL, "/"), ver)
		zb, err := s.simpleGET(ctx, zhURL)
		if err != nil {
			return nil, err
		}
		enURL := fmt.Sprintf("%s/cdn/%s/data/en_US/champion.json", strings.TrimRight(s.cfg.DataDragonBaseURL, "/"), ver)
		eb, _ := s.simpleGET(ctx, enURL)

		type ddPayload struct {
			Data map[string]struct {
				ID    string `json:"id"`
				Name  string `json:"name"`
				Title string `json:"title"`
			} `json:"data"`
		}
		var zhData, enData ddPayload
		if err := json.Unmarshal(zb, &zhData); err != nil {
			return nil, err
		}
		_ = json.Unmarshal(eb, &enData)

		m := make(map[string]ChampionRef, len(zhData.Data)*2)
		for key, item := range zhData.Data {
			enName := key
			if en, ok := enData.Data[key]; ok && en.Name != "" {
				enName = en.Name
			}
			icon := fmt.Sprintf("%s/cdn/%s/img/champion/%s.png", strings.TrimRight(s.cfg.DataDragonBaseURL, "/"), ver, item.ID)
			ref := ChampionRef{
				Key:     item.ID,
				NameEn:  enName,
				NameZh:  item.Title,
				TitleZh: item.Name,
				IconURL: BuildImgProxyURL(icon),
			}
			m[normalizeChampKey(key)] = ref
			m[normalizeChampKey(enName)] = ref
			m[normalizeChampKey(item.Title)] = ref
		}
		// Alias Leaguepedia edge spellings.
		if wu, ok := m["monkeyking"]; ok {
			m["wukong"] = wu
		}
		if nu, ok := m["nunu"]; ok {
			m["nunuwillump"] = nu
		}
		if ren, ok := m["renata"]; ok {
			m["renataglasc"] = ren
		}

		s.memMu.Lock()
		s.champMap = m
		s.ddVer = ver
		s.champAt = time.Now()
		s.memMu.Unlock()
		_ = s.writeDiskJSON("ddragon_champions.json", map[string]any{"version": ver, "map": m})
		return m, nil
	})
	if err != nil {
		return map[string]ChampionRef{}
	}
	return res.(map[string]ChampionRef)
}

func (s *Service) resolveChampionRef(m map[string]ChampionRef, raw string) ChampionRef {
	clean := strings.TrimSpace(raw)
	if clean == "" {
		return ChampionRef{}
	}
	if ref, ok := m[normalizeChampKey(clean)]; ok {
		return ref
	}
	return ChampionRef{Key: clean, NameEn: clean, NameZh: clean}
}

type cargoQueryParams struct {
	Tables  string
	JoinOn  string
	Fields  string
	Where   string
	OrderBy string
	Limit   int
	Offset  int
}

func (s *Service) cargoQueryAll(ctx context.Context, p cargoQueryParams) ([]map[string]string, error) {
	if p.Limit <= 0 || p.Limit > 500 {
		p.Limit = 500
	}
	var all []map[string]string
	offset := p.Offset
	for page := 0; page < 25; page++ {
		p.Offset = offset
		rows, err := s.cargoQuery(ctx, p)
		if err != nil {
			if len(all) > 0 {
				return all, nil
			}
			return nil, err
		}
		all = append(all, rows...)
		if len(rows) < p.Limit {
			break
		}
		offset += p.Limit
	}
	return all, nil
}

type cargoRetryKind int

const (
	cargoRetryNone cargoRetryKind = iota
	cargoRetryRateLimit
	cargoRetryReauth
)

func (s *Service) throttleCargoLocked(ctx context.Context) error {
	if strings.Contains(s.cfg.LeaguepediaAPIURL, "127.0.0.1") || strings.Contains(s.cfg.LeaguepediaAPIURL, "localhost") {
		return nil
	}
	const minGap = 180 * time.Millisecond
	if !s.lastCargoAt.IsZero() {
		if wait := minGap - time.Since(s.lastCargoAt); wait > 0 {
			select {
			case <-ctx.Done():
				return ctx.Err()
			case <-time.After(wait):
			}
		}
	}
	s.lastCargoAt = time.Now()
	return nil
}

func (s *Service) cargoQuery(ctx context.Context, p cargoQueryParams) ([]map[string]string, error) {
	s.cargoMu.Lock()
	defer s.cargoMu.Unlock()

	if err := s.ensureBotLoginLocked(ctx); err != nil {
		return nil, err
	}

	var rows []map[string]string
	var err error
	for attempt := 0; attempt < 4; attempt++ {
		if tErr := s.throttleCargoLocked(ctx); tErr != nil {
			return nil, tErr
		}
		var retryKind cargoRetryKind
		rows, retryKind, err = s.execCargoOnceLocked(ctx, p)
		switch retryKind {
		case cargoRetryRateLimit:
			backoff := time.Duration(attempt+1) * 2 * time.Second
			if strings.Contains(s.cfg.LeaguepediaAPIURL, "127.0.0.1") || strings.Contains(s.cfg.LeaguepediaAPIURL, "localhost") {
				backoff = 20 * time.Millisecond
			}
			select {
			case <-ctx.Done():
				return nil, ctx.Err()
			case <-time.After(backoff):
			}
			continue
		case cargoRetryReauth:
			if s.cfg.Username != "" && s.cfg.Password != "" {
				s.loggedIn = false
				if jar, jErr := cookiejar.New(nil); jErr == nil {
					s.httpClient.Jar = jar
				}
				if errLogin := s.ensureBotLoginLocked(ctx); errLogin == nil {
					continue
				}
			}
		}
		return rows, err
	}
	return rows, err
}

func (s *Service) execCargoOnceLocked(ctx context.Context, p cargoQueryParams) ([]map[string]string, cargoRetryKind, error) {
	lim := p.Limit
	if lim <= 0 {
		lim = 500
	}
	vals := url.Values{}
	vals.Set("action", "cargoquery")
	vals.Set("tables", p.Tables)
	if p.JoinOn != "" {
		vals.Set("join_on", p.JoinOn)
	}
	vals.Set("fields", p.Fields)
	if p.Where != "" {
		vals.Set("where", p.Where)
	}
	if p.OrderBy != "" {
		vals.Set("order_by", p.OrderBy)
	}
	vals.Set("limit", strconv.Itoa(lim))
	vals.Set("offset", strconv.Itoa(p.Offset))
	vals.Set("format", "json")

	body, err := s.leaguepediaGET(ctx, vals)
	if err != nil {
		return nil, cargoRetryNone, err
	}
	var resp struct {
		Error *struct {
			Code string `json:"code"`
			Info string `json:"info"`
		} `json:"error"`
		CargoQuery []struct {
			Title map[string]string `json:"title"`
		} `json:"cargoquery"`
	}
	if err := json.Unmarshal(body, &resp); err != nil {
		return nil, cargoRetryNone, fmt.Errorf("decode cargojson: %w", err)
	}
	if resp.Error != nil {
		codeLow := strings.ToLower(resp.Error.Code)
		kind := cargoRetryNone
		if strings.Contains(codeLow, "ratelimit") || strings.Contains(codeLow, "maxlag") {
			kind = cargoRetryRateLimit
		} else if strings.Contains(codeLow, "permission") || strings.Contains(codeLow, "readapidenied") {
			kind = cargoRetryReauth
		}
		return nil, kind, fmt.Errorf("cargo error %s: %s", resp.Error.Code, resp.Error.Info)
	}
	out := make([]map[string]string, 0, len(resp.CargoQuery))
	for _, item := range resp.CargoQuery {
		for k, v := range item.Title {
			item.Title[k] = html.UnescapeString(v)
		}
		out = append(out, item.Title)
	}
	return out, cargoRetryNone, nil
}

func (s *Service) ensureBotLoginLocked(ctx context.Context) error {
	if s.loggedIn || s.cfg.Username == "" || s.cfg.Password == "" {
		return nil
	}
	tokParams := url.Values{}
	tokParams.Set("action", "query")
	tokParams.Set("meta", "tokens")
	tokParams.Set("type", "login")
	tokParams.Set("format", "json")

	body, err := s.leaguepediaGET(ctx, tokParams)
	if err != nil {
		return fmt.Errorf("fetch login token: %w", err)
	}
	var tokResp struct {
		Query struct {
			Tokens struct {
				LoginToken string `json:"logintoken"`
			} `json:"tokens"`
		} `json:"query"`
	}
	if err := json.Unmarshal(body, &tokResp); err != nil || tokResp.Query.Tokens.LoginToken == "" {
		return fmt.Errorf("missing leaguepedia login token")
	}

	form := url.Values{}
	form.Set("action", "login")
	form.Set("lgname", s.cfg.Username)
	form.Set("lgpassword", s.cfg.Password)
	form.Set("lgtoken", tokResp.Query.Tokens.LoginToken)
	form.Set("format", "json")

	req, err := http.NewRequestWithContext(ctx, http.MethodPost, s.cfg.LeaguepediaAPIURL, strings.NewReader(form.Encode()))
	if err != nil {
		return err
	}
	req.Header.Set("Content-Type", "application/x-www-form-urlencoded")
	req.Header.Set("User-Agent", "RuneterraVault/1.0.0 (LoL Esports Explorer)")
	resp, err := s.httpClient.Do(req)
	if err != nil {
		return fmt.Errorf("bot login request: %w", err)
	}
	defer resp.Body.Close()
	lb, _ := io.ReadAll(resp.Body)
	var loginRes struct {
		Login struct {
			Result string `json:"result"`
			Reason string `json:"reason"`
		} `json:"login"`
	}
	if err := json.Unmarshal(lb, &loginRes); err != nil {
		return fmt.Errorf("decode login response: %w", err)
	}
	if loginRes.Login.Result != "Success" {
		if strings.EqualFold(loginRes.Login.Result, "Aborted") &&
			(strings.Contains(loginRes.Login.Reason, "BotPasswordSessionProvider") ||
				strings.Contains(strings.ToLower(loginRes.Login.Reason), "already")) {
			s.loggedIn = true
			return nil
		}
		return fmt.Errorf("leaguepedia login failed: %s (%s)", loginRes.Login.Result, loginRes.Login.Reason)
	}
	s.loggedIn = true
	return nil
}

func (s *Service) leaguepediaGET(ctx context.Context, vals url.Values) ([]byte, error) {
	u := s.cfg.LeaguepediaAPIURL + "?" + vals.Encode()
	return s.simpleGET(ctx, u)
}

func (s *Service) simpleGET(ctx context.Context, rawURL string) ([]byte, error) {
	req, err := http.NewRequestWithContext(ctx, http.MethodGet, rawURL, nil)
	if err != nil {
		return nil, err
	}
	req.Header.Set("User-Agent", "RuneterraVault/1.0.0 (LoL Esports Explorer)")
	resp, err := s.httpClient.Do(req)
	if err != nil {
		return nil, err
	}
	defer resp.Body.Close()
	if resp.StatusCode != http.StatusOK {
		return nil, fmt.Errorf("http %d from %s", resp.StatusCode, req.URL.Host)
	}
	return io.ReadAll(io.LimitReader(resp.Body, 24<<20))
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

	defer func() {
		s.flightMu.Lock()
		delete(s.flights, key)
		s.flightMu.Unlock()
		c.wg.Done()
	}()
	c.val, c.err = fn()
	return c.val, c.err
}

func (s *Service) readDiskJSON(rel string, maxAge time.Duration, dst any) bool {
	if s.cfg.CacheDir == "" {
		return false
	}
	p := filepath.Join(s.cfg.CacheDir, rel)
	st, err := os.Stat(p)
	if err != nil || time.Since(st.ModTime()) > maxAge {
		return false
	}
	b, err := os.ReadFile(p)
	if err != nil {
		return false
	}
	return json.Unmarshal(b, dst) == nil
}

func (s *Service) writeDiskJSON(rel string, val any) error {
	if s.cfg.CacheDir == "" {
		return nil
	}
	p := filepath.Join(s.cfg.CacheDir, rel)
	_ = os.MkdirAll(filepath.Dir(p), 0o755)
	b, err := json.Marshal(val)
	if err != nil {
		return err
	}
	tmp := p + ".tmp"
	if err := os.WriteFile(tmp, b, 0o644); err != nil {
		return err
	}
	return os.Rename(tmp, p)
}

func (s *Service) loadFileURLDiskCache() {
	var disk map[string]cachedFileURL
	if s.readDiskJSON("files.json", 30*24*time.Hour, &disk) && len(disk) > 0 {
		s.memMu.Lock()
		s.fileURLCache = disk
		s.memMu.Unlock()
	}
}

func (s *Service) saveFileURLDiskCache() {
	s.memMu.RLock()
	snap := make(map[string]cachedFileURL, len(s.fileURLCache))
	for k, v := range s.fileURLCache {
		snap[k] = v
	}
	s.memMu.RUnlock()
	_ = s.writeDiskJSON("files.json", snap)
}

// BuildFileProxyURL builds a server-relative proxy path for a Fandom file name.
func BuildFileProxyURL(fileName string) string {
	clean := strings.TrimPrefix(strings.TrimPrefix(strings.TrimSpace(fileName), "File:"), "file:")
	return "/api/v1/esports/file?name=" + url.QueryEscape(clean)
}

// BuildImgProxyURL builds a server-relative proxy path for an allowlisted external image URL.
func BuildImgProxyURL(rawURL string) string {
	return "/api/v1/esports/img?u=" + url.QueryEscape(rawURL)
}

func normalizeChampKey(s string) string {
	var b strings.Builder
	for _, r := range strings.ToLower(strings.TrimSpace(s)) {
		if (r >= 'a' && r <= 'z') || (r >= '0' && r <= '9') {
			b.WriteRune(r)
		} else if r >= 0x4e00 && r <= 0x9fff {
			b.WriteRune(r)
		}
	}
	return b.String()
}

func escapeCargoStr(s string) string {
	s = strings.ReplaceAll(s, `\`, `\\`)
	return strings.ReplaceAll(s, `'`, `\'`)
}

func pickDateTime(row map[string]string) string {
	if v := strings.TrimSpace(row["DateTime UTC"]); v != "" {
		return v
	}
	return strings.TrimSpace(row["DateTime_UTC"])
}

func parsePlaceNum(numRaw, placeRaw string) int {
	for _, s := range []string{numRaw, placeRaw} {
		t := strings.TrimSpace(s)
		if t == "" {
			continue
		}
		if idx := strings.IndexAny(t, "-– "); idx > 0 {
			t = t[:idx]
		}
		if n, err := strconv.Atoi(t); err == nil && n > 0 {
			return n
		}
	}
	return 0
}

func atoiZero(s string) int {
	n, _ := strconv.Atoi(strings.TrimSpace(s))
	return n
}

func round1(v float64) float64 {
	return math.Round(v*10) / 10
}

func round2(v float64) float64 {
	return math.Round(v*100) / 100
}

func hashKey(s string) string {
	sum := sha256.Sum256([]byte(s))
	return hex.EncodeToString(sum[:16])
}

func mapKeys(m map[string]bool) []string {
	out := make([]string, 0, len(m))
	for k := range m {
		if k != "" {
			out = append(out, k)
		}
	}
	return out
}

var fourDigitYearRe = regexp.MustCompile(`\b(20[1-3][0-9])\b`)
var riotTimestampRe = regexp.MustCompile(`/([0-9]{12,14})_`)

func (s *Service) fetchRiotEsportsAssets(ctx context.Context) *riotAssetsCache {
	fallback := &riotAssetsCache{
		WorldsLogoURL:   BuildImgProxyURL(defaultWorldsLogoHTTPS),
		MsiLogoURL:      BuildImgProxyURL(defaultMsiLogoHTTPS),
		PlayerPortraits: map[string]string{},
		TeamLogos:       map[string]string{},
	}
	if strings.Contains(s.cfg.LeaguepediaAPIURL, "127.0.0.1") || strings.Contains(s.cfg.LeaguepediaAPIURL, "localhost") {
		return fallback
	}

	s.memMu.RLock()
	if s.riotCache != nil && time.Since(s.riotAt) < overviewSnapshotTTL {
		out := s.riotCache
		s.memMu.RUnlock()
		return out
	}
	s.memMu.RUnlock()

	var disk riotAssetsCache
	if s.readDiskJSON("riot_assets.json", overviewSnapshotTTL, &disk) && disk.WorldsLogoURL != "" {
		s.memMu.Lock()
		s.riotCache = &disk
		s.riotAt = time.Now()
		s.memMu.Unlock()
		return &disk
	}

	out := &riotAssetsCache{
		WorldsLogoURL:   fallback.WorldsLogoURL,
		MsiLogoURL:      fallback.MsiLogoURL,
		PlayerPortraits: make(map[string]string),
		TeamLogos:       make(map[string]string),
	}

	doRiotGET := func(endpoint string) ([]byte, error) {
		rCtx, cancel := context.WithTimeout(ctx, 18*time.Second)
		defer cancel()
		req, err := http.NewRequestWithContext(rCtx, http.MethodGet, "https://esports-api.lolesports.com/persisted/gw/"+endpoint, nil)
		if err != nil {
			return nil, err
		}
		req.Header.Set("x-api-key", riotOfficialAPIKey)
		req.Header.Set("User-Agent", "RuneterraVault/1.0.0 (LoL Esports Explorer)")
		client := s.cdnClient
		if client == nil {
			client = s.httpClient
		}
		resp, err := client.Do(req)
		if err != nil {
			return nil, err
		}
		defer resp.Body.Close()
		if resp.StatusCode != http.StatusOK {
			return nil, fmt.Errorf("riot esports api status %d", resp.StatusCode)
		}
		return io.ReadAll(io.LimitReader(resp.Body, 16<<20))
	}

	if b, err := doRiotGET("getLeagues?hl=en-US"); err == nil {
		var payload struct {
			Data struct {
				Leagues []struct {
					Slug  string `json:"slug"`
					Image string `json:"image"`
				} `json:"leagues"`
			} `json:"data"`
		}
		if json.Unmarshal(b, &payload) == nil {
			for _, l := range payload.Data.Leagues {
				if l.Image == "" {
					continue
				}
				u := BuildImgProxyURL(normalizeExternalImageURL(l.Image))
				switch strings.ToLower(l.Slug) {
				case "worlds":
					out.WorldsLogoURL = u
				case "msi":
					out.MsiLogoURL = u
				}
			}
		}
	}

	if b, err := doRiotGET("getTeams?hl=en-US"); err == nil {
		var payload struct {
			Data struct {
				Teams []struct {
					Name    string `json:"name"`
					Code    string `json:"code"`
					Image   string `json:"image"`
					Players []struct {
						SummonerName string `json:"summonerName"`
						Image        string `json:"image"`
					} `json:"players"`
				} `json:"teams"`
			} `json:"data"`
		}
		if json.Unmarshal(b, &payload) == nil {
			bestByPlayer := make(map[string]riotPortraitEntry)
			for _, t := range payload.Data.Teams {
				tl := strings.ToLower(t.Name)
				isAcademy := strings.Contains(tl, "academy") || strings.Contains(tl, "challengers") || strings.Contains(tl, "rookies") || strings.Contains(tl, "youth")
				if t.Image != "" && !strings.Contains(strings.ToLower(t.Image), "placeholder") && !isAcademy {
					logoProxy := BuildImgProxyURL(normalizeExternalImageURL(t.Image))
					if t.Name != "" {
						out.TeamLogos[strings.ToLower(t.Name)] = logoProxy
					}
					if t.Code != "" {
						if _, exists := out.TeamLogos[strings.ToLower(t.Code)]; !exists {
							out.TeamLogos[strings.ToLower(t.Code)] = logoProxy
						}
					}
				}
				for _, p := range t.Players {
					ign := strings.TrimSpace(p.SummonerName)
					img := strings.TrimSpace(p.Image)
					if ign == "" || img == "" {
						continue
					}
					imgLower := strings.ToLower(img)
					if strings.Contains(imgLower, "silhouette") || strings.Contains(imgLower, "default-headshot") || strings.HasSuffix(imgLower, "/download.png") {
						continue
					}
					var ts int64
					if m := riotTimestampRe.FindStringSubmatch(img); len(m) == 2 {
						ts, _ = strconv.ParseInt(m[1], 10, 64)
					}
					lk := strings.ToLower(ign)
					cur, exists := bestByPlayer[lk]
					// Prefer non-academy main team & highest numeric timestamp in official CDN filename.
					better := !exists ||
						(cur.IsAcademy && !isAcademy) ||
						(cur.IsAcademy == isAcademy && ts > cur.Timestamp)
					if better {
						bestByPlayer[lk] = riotPortraitEntry{
							URL:       BuildImgProxyURL(normalizeExternalImageURL(img)),
							Timestamp: ts,
							IsAcademy: isAcademy,
						}
					}
				}
			}
			for lk, ent := range bestByPlayer {
				out.PlayerPortraits[lk] = ent.URL
			}
		}
	}

	if len(out.PlayerPortraits) > 0 {
		s.memMu.Lock()
		s.riotCache = out
		s.riotAt = time.Now()
		s.memMu.Unlock()
		_ = s.writeDiskJSON("riot_assets.json", out)
	}
	return out
}

func scorePlayerImageRow(ir map[string]string) int {
	fn := strings.TrimSpace(ir["FileName"])
	tour := strings.TrimSpace(ir["Tournament"])
	capStr := strings.TrimSpace(ir["Caption"])
	sd := strings.TrimSpace(ir["SortDate"])
	imgType := strings.ToLower(strings.TrimSpace(ir["ImageType"]))
	isProf := strings.TrimSpace(ir["IsProfileImage"])

	year := 0
	for _, src := range []string{sd, tour, capStr, fn} {
		if m := fourDigitYearRe.FindStringSubmatch(src); len(m) == 2 {
			y := atoiZero(m[1])
			if y > year {
				year = y
			}
		}
	}
	if year == 0 {
		year = 2012
	}

	combo := strings.ToLower(tour + " " + fn + " " + capStr)
	split := 0
	switch {
	case strings.Contains(combo, "world") || strings.Contains(combo, " wc"):
		split = 80
	case strings.Contains(combo, "summer") || strings.Contains(combo, "split 2") || strings.Contains(combo, "split 3"):
		split = 60
	case strings.Contains(combo, "msi"):
		split = 50
	case strings.Contains(combo, "spring") || strings.Contains(combo, "split 1"):
		split = 40
	case strings.Contains(combo, "cup"):
		split = 30
	case strings.Contains(combo, "winter"):
		split = 20
	}

	typeBonus := 0
	if imgType == "headshot" || imgType == "" {
		typeBonus = 2000
	} else if imgType == "jersey" {
		typeBonus = 1500
	}
	profileBonus := 0
	if isProf == "1" {
		profileBonus = 500
	}
	return year*10000 + split*10 + typeBonus + profileBonus
}

func pickFirstField(row map[string]string, keys ...string) string {
	for _, k := range keys {
		if v := strings.TrimSpace(row[k]); v != "" {
			return v
		}
	}
	return ""
}

func firstNonEmpty(vals ...string) string {
	for _, v := range vals {
		if s := strings.TrimSpace(v); s != "" {
			return s
		}
	}
	return ""
}

func edCodeOrYear(yr int, evType string) string {
	if yr > 0 {
		return fmt.Sprintf("%d %s", yr, evType)
	}
	return evType
}

func appendUniqueStr(dst []string, v string) []string {
	for _, existing := range dst {
		if existing == v {
			return dst
		}
	}
	return append(dst, v)
}
