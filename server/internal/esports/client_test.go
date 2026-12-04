package esports

import (
	"context"
	"encoding/json"
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"
)

func TestEsportsServiceFullFlowAndSecurity(t *testing.T) {
	pngStub := []byte{0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A}

	var srvURL string
	mux := http.NewServeMux()
	mux.HandleFunc("/api.php", func(w http.ResponseWriter, r *http.Request) {
		q := r.URL.Query()
		if r.Method == http.MethodPost {
			_ = r.ParseForm()
			if r.FormValue("action") == "login" {
				_ = json.NewEncoder(w).Encode(map[string]any{
					"login": map[string]string{"result": "Success"},
				})
				return
			}
		}
		if q.Get("action") == "query" && q.Get("meta") == "tokens" {
			_ = json.NewEncoder(w).Encode(map[string]any{
				"query": map[string]any{
					"tokens": map[string]string{"logintoken": "tok123"},
				},
			})
			return
		}
		if q.Get("action") == "query" && q.Get("prop") == "imageinfo" {
			_ = json.NewEncoder(w).Encode(map[string]any{
				"query": map[string]any{
					"pages": map[string]any{
						"1": map[string]any{
							"imageinfo": []map[string]string{
								{"url": srvURL + "/cdn/fake-portrait.png"},
							},
						},
					},
				},
			})
			return
		}
		if q.Get("action") == "cargoquery" {
			tables := q.Get("tables")
			var rows []map[string]string
			switch {
			case tables == "Tournaments":
				rows = []map[string]string{
					{
						"OverviewPage": "2024 Season World Championship",
						"Name":         "Worlds 2024",
						"DateStart":    "2024-09-25",
						"Date":         "2024-11-02",
						"League":       "World Championship",
						"Region":       "International",
						"Country":      "United Kingdom",
						"Prizepool":    "$2,225,000 USD",
						"Year":         "2024",
					},
					{
						"OverviewPage": "2024 Mid-Season Invitational",
						"Name":         "MSI 2024",
						"DateStart":    "2024-05-01",
						"Date":         "2024-05-19",
						"League":       "Mid-Season Invitational",
						"Region":       "International",
						"Country":      "China",
						"Prizepool":    "$250,000 USD",
						"Year":         "2024",
					},
					// Regional qualifier masquerading as League='World Championship' — MUST be filtered out!
					{
						"OverviewPage": "LPL/2026 Season/Regional Finals",
						"Name":         "LPL Regional Finals",
						"DateStart":    "2026-09-01",
						"League":       "World Championship",
						"Region":       "China",
						"Year":         "2026",
					},
				}
			case tables == "TournamentResults=TR,Tournaments=T" || tables == "TournamentResults":
				rows = []map[string]string{
					{"OverviewPage": "2024 Season World Championship", "Place": "1", "Place_Number": "1", "Team": "T1", "Prize_USD": "445000", "League": "World Championship", "Region": "International"},
					{"OverviewPage": "2024 Season World Championship", "Place": "2", "Place_Number": "2", "Team": "Bilibili Gaming", "Prize_USD": "356000", "League": "World Championship", "Region": "International"},
					{"OverviewPage": "2024 Mid-Season Invitational", "Place": "1", "Place_Number": "1", "Team": "Gen.G", "Prize_USD": "50000", "League": "Mid-Season Invitational", "Region": "International"},
					{"OverviewPage": "2024 Mid-Season Invitational", "Place": "2", "Place_Number": "2", "Team": "Bilibili Gaming", "Prize_USD": "40000", "League": "Mid-Season Invitational", "Region": "International"},
					{"OverviewPage": "LPL/2026 Season/Regional Finals", "Place": "1", "Place_Number": "1", "Team": "Bilibili Gaming", "League": "World Championship", "Region": "China"},
				}
			case tables == "TournamentRosters=TR,Tournaments=T" || tables == "TournamentRosters":
				rows = []map[string]string{
					{
						"OverviewPage": "2024 Season World Championship",
						"Team":         "T1",
						"Region":       "Korea",
						"TRegion":      "International",
						"League":       "World Championship",
						"RosterLinks":  "Zeus;;Oner;;Faker;;Gumayusi;;Keria",
						"Roles":        "Top;;Jungle;;Mid;;Bot;;Support",
						"Flags":        "South Korea;;South Korea;;South Korea;;South Korea;;South Korea",
						"Short":        "T1",
					},
					{
						"OverviewPage": "2024 Season World Championship",
						"Team":         "Bilibili Gaming",
						"Region":       "China",
						"TRegion":      "International",
						"League":       "World Championship",
						"RosterLinks":  "Bin;;Xun;;knight;;Elk;;ON",
						"Roles":        "Top;;Jungle;;Mid;;Bot;;Support",
						"Flags":        "China;;China;;China;;China;;China",
						"Short":        "BLG",
					},
					{
						"OverviewPage": "2024 Mid-Season Invitational",
						"Team":         "Gen.G",
						"Region":       "Korea",
						"TRegion":      "International",
						"League":       "Mid-Season Invitational",
						"RosterLinks":  "Kiin;;Canyon;;Chovy;;Peyz;;Lehends",
						"Roles":        "Top;;Jungle;;Mid;;Bot;;Support",
						"Flags":        "South Korea;;South Korea;;South Korea;;South Korea;;South Korea",
						"Short":        "GEN",
					},
				}
			case tables == "Teams":
				rows = []map[string]string{
					{"Name": "T1", "OverviewPage": "T1", "Short": "T1", "Image": "T1logo square.png"},
					{"Name": "Bilibili Gaming", "OverviewPage": "Bilibili Gaming", "Short": "BLG", "Image": "BLGlogo square.png"},
					{"Name": "Gen.G", "OverviewPage": "Gen.G", "Short": "GEN", "Image": "GENlogo square.png"},
				}
			case tables == "Players":
				rows = []map[string]string{
					{"ID": "Faker", "OverviewPage": "Faker", "NativeName": "이상혁", "NameFull": "Lee Sang-hyeok", "Country": "South Korea", "Age": "28", "Role": "Mid", "Team": "T1", "Image": "T1 Faker 2024 Worlds.png"},
					{"ID": "Bin", "OverviewPage": "Bin", "NativeName": "陈泽彬", "NameFull": "Chen Ze-Bin", "Country": "China", "Age": "22", "Role": "Top", "Team": "Bilibili Gaming", "Image": "BLG Bin 2024 Worlds.png"},
				}
			case tables == "PlayerImages":
				rows = []map[string]string{
					{"FileName": "SKT Faker 2016.png", "Link": "Faker", "Team": "SK Telecom T1", "Tournament": "LCK/2016 Season/Summer", "ImageType": "Headshot", "SortDate": "", "IsProfileImage": "1"},
					{"FileName": "T1 Faker 2025 Split 1.png", "Link": "Faker", "Team": "T1", "Tournament": "LCK/2025 Season/Cup", "ImageType": "Headshot", "SortDate": "", "IsProfileImage": "1"},
				}
			case tables == "MatchSchedule":
				rows = []map[string]string{
					{"OverviewPage": "2024 Season World Championship", "Tab": "Finals", "MatchId": "Finals_1", "N_MatchInTab": "1", "N_TabInPage": "8", "Round": "Finals", "BestOf": "5", "Team1": "Bilibili Gaming", "Team2": "T1", "Team1Score": "2", "Team2Score": "3", "Winner": "2", "DateTime UTC": "2024-11-02 14:00:00", "VodHighlights": "https://youtu.be/test-hi"},
				}
			case tables == "ScoreboardGames":
				rows = []map[string]string{
					{"OverviewPage": "2024 Season World Championship", "GameId": "Finals_G5", "Team1": "Bilibili Gaming", "Team2": "T1", "Winner": "2", "Gamelength": "32:14", "Patch": "14.18", "DateTime UTC": "2024-11-02 18:00:00", "Team1Bans": "Ahri,Annie", "Team2Bans": "K'Sante", "Team1Picks": "Ahri", "Team2Picks": "Galio"},
				}
			case tables == "MatchScheduleGame":
				rows = []map[string]string{
					{"OverviewPage": "2024 Season World Championship", "GameId": "Finals_G5", "MatchId": "Finals_1", "N_GameInMatch": "5", "VodGameStart": "https://youtu.be/test-g5"},
				}
			case strings.HasPrefix(tables, "ScoreboardPlayers"):
				rows = []map[string]string{
					{"OverviewPage": "2024 Season World Championship", "Link": "Faker", "Team": "T1", "Champion": "Ahri", "Kills": "6", "Deaths": "1", "Assists": "8", "CS": "290", "Gold": "14500", "DamageToChampions": "24000", "Role": "Mid", "PlayerWin": "Yes", "League": "World Championship", "Region": "International", "Team1": "Bilibili Gaming", "Team2": "T1", "DateTime UTC": "2024-11-02 18:00:00", "Gamelength": "32:14"},
				}
			}
			wrapped := make([]map[string]any, 0, len(rows))
			for _, r := range rows {
				wrapped = append(wrapped, map[string]any{"title": r})
			}
			_ = json.NewEncoder(w).Encode(map[string]any{"cargoquery": wrapped})
			return
		}
		http.NotFound(w, r)
	})
	mux.HandleFunc("/api/versions.json", func(w http.ResponseWriter, r *http.Request) {
		_ = json.NewEncoder(w).Encode([]string{"14.23.1"})
	})
	mux.HandleFunc("/cdn/14.23.1/data/zh_CN/champion.json", func(w http.ResponseWriter, r *http.Request) {
		_ = json.NewEncoder(w).Encode(map[string]any{
			"data": map[string]any{
				"Ahri":   map[string]string{"id": "Ahri", "name": "九尾妖狐", "title": "阿狸"},
				"Annie":  map[string]string{"id": "Annie", "name": "黑暗之女", "title": "安妮"},
				"KSante": map[string]string{"id": "KSante", "name": "纳祖芒荣耀", "title": "奎桑提"},
			},
		})
	})
	mux.HandleFunc("/cdn/14.23.1/data/en_US/champion.json", func(w http.ResponseWriter, r *http.Request) {
		_ = json.NewEncoder(w).Encode(map[string]any{
			"data": map[string]any{
				"Ahri":   map[string]string{"id": "Ahri", "name": "Ahri", "title": "the Nine-Tailed Fox"},
				"Annie":  map[string]string{"id": "Annie", "name": "Annie", "title": "the Dark Child"},
				"KSante": map[string]string{"id": "KSante", "name": "K'Sante", "title": "the Pride of Nazumah"},
			},
		})
	})
	mux.HandleFunc("/cdn/fake-portrait.png", func(w http.ResponseWriter, r *http.Request) {
		w.Header().Set("Content-Type", "image/png")
		_, _ = w.Write(pngStub)
	})

	ts := httptest.NewServer(mux)
	defer ts.Close()
	srvURL = ts.URL

	svc, err := New(Config{
		LeaguepediaAPIURL: ts.URL + "/api.php",
		DataDragonBaseURL: ts.URL,
		Username:          "test-user",
		Password:          "test-pass",
		CacheDir:          t.TempDir(),
	})
	if err != nil {
		t.Fatalf("esports.New: %v", err)
	}

	ctx := context.Background()
	ov, err := svc.GetOverview(ctx, true)
	if err != nil {
		t.Fatalf("GetOverview: %v", err)
	}
	if len(ov.Worlds) != 1 || ov.Worlds[0].Code != "S14" || ov.Worlds[0].Champion != "T1" || ov.Worlds[0].LeagueLogoURL == "" {
		t.Fatalf("unexpected Worlds overview (must exclude LPL Regional Finals & include league logo): %+v", ov.Worlds)
	}
	if TranslateTeamName("Bilibili Gaming") != "BLG" || TranslateTeamName("SK Telecom T1") != "SKT T1" || TranslateTeamName("Invictus Gaming") != "IG" {
		t.Fatalf("expected short English team names without Chinese suffix")
	}
	if FormatPlacementLabel(1, "1") != "冠军" || FormatPlacementLabel(2, "2") != "亚军" || FormatPlacementLabel(3, "3-4") != "四强" || FormatPlacementLabel(5, "5-8") != "八强" {
		t.Fatalf("unexpected Chinese tier placement formatting")
	}
	if len(ov.Msi) != 1 || ov.Msi[0].Champion != "Gen.G" {
		t.Fatalf("unexpected MSI overview: %+v", ov.Msi)
	}
	if ov.TotalPlayers != 15 {
		t.Fatalf("expected 15 Worlds/MSI roster players, got %d", ov.TotalPlayers)
	}

	// Verify Bin got Chinese NativeName extracted & strictly Worlds/MSI honors (excluding LPL Regional Finals).
	foundFaker := false
	for _, p := range ov.HotPlayers {
		if p.ID == "Faker" {
			foundFaker = true
			if !strings.Contains(p.NameZh, "李相赫") || p.WorldsChampionships != 1 || len(p.Honors) < 1 {
				t.Fatalf("Faker honor/localization mismatch: %+v", p)
			}
			for _, h := range p.Honors {
				if h.EventType != "Worlds" && h.EventType != "MSI" {
					t.Fatalf("non Worlds/MSI honor leaked: %+v", h)
				}
			}
		}
	}
	if !foundFaker {
		t.Fatalf("Faker missing from HotPlayers")
	}

	// Search MSI-only players cleanly
	sr, err := svc.SearchPlayers(ctx, "", "MSI", "", "", false, false, 20, 0)
	if err != nil || sr.Total != 5 {
		t.Fatalf("MSI player filter unexpected: err=%v total=%d", err, sr.Total)
	}

	// Tournament detail with localized Champion stats & Rosters
	td, err := svc.GetTournamentDetail(ctx, "2024 Season World Championship")
	if err != nil {
		t.Fatalf("GetTournamentDetail: %v", err)
	}
	if len(td.Standings) != 2 || len(td.Standings[0].Roster) != 5 || len(td.Matches) != 1 || len(td.ChampionStats) == 0 {
		t.Fatalf("unexpected tournament detail: standings=%d matches=%d champs=%d", len(td.Standings), len(td.Matches), len(td.ChampionStats))
	}
	if td.Games[0].Team1Picks[0].NameZh != "阿狸" {
		t.Fatalf("expected localized champion 阿狸, got %+v", td.Games[0].Team1Picks[0])
	}
	if td.Standings[0].PlaceLabel != "冠军" || td.Standings[0].Roster[2].PortraitURL == "" {
		t.Fatalf("expected 冠军 place label and roster portrait URL, got %+v", td.Standings[0])
	}
	if td.Games[0].VodURL != "https://youtu.be/test-g5" || !strings.Contains(td.Games[0].BilibiliURL, "search.bilibili.com") {
		t.Fatalf("expected game VOD + bilibili fallback links, got vod=%q bili=%q", td.Games[0].VodURL, td.Games[0].BilibiliURL)
	}

	// Player full dossier
	pd, err := svc.GetPlayerDetail(ctx, "Faker")
	if err != nil {
		t.Fatalf("GetPlayerDetail: %v", err)
	}
	if pd.CareerStats.Games != 1 || pd.CareerStats.Wins != 1 || len(pd.ChampionPool) != 1 || len(pd.Images) != 2 {
		t.Fatalf("unexpected player detail: stats=%+v pool=%d imgs=%d", pd.CareerStats, len(pd.ChampionPool), len(pd.Images))
	}
	if pd.Images[0].FileName != "T1 Faker 2025 Split 1.png" || !strings.Contains(pd.Summary.PortraitURL, "2025") {
		t.Fatalf("expected newest 2025 portrait chosen first, got img0=%q summary=%q", pd.Images[0].FileName, pd.Summary.PortraitURL)
	}

	// File proxy works + Img proxy rejects arbitrary untrusted hosts (SSRF protection)
	recFile := httptest.NewRecorder()
	svc.ServeFileProxy(recFile, httptest.NewRequest(http.MethodGet, "/api/v1/esports/file?name=T1+Faker+2024+Worlds.png", nil))
	if recFile.Code != http.StatusOK || len(recFile.Body.Bytes()) != len(pngStub) {
		t.Fatalf("ServeFileProxy failed: %d", recFile.Code)
	}

	recEvil := httptest.NewRecorder()
	svc.ServeImageProxy(recEvil, httptest.NewRequest(http.MethodGet, "/api/v1/esports/img?u=https://evil.example.org/x.png", nil))
	if recEvil.Code != http.StatusForbidden {
		t.Fatalf("expected 403 for disallowed host, got %d", recEvil.Code)
	}

	// Verify wikitext cleaner + soloqueue parser + Fandom format=original normalizer
	ids := ParseSoloqueueIDs(`""KR:"" Hide on bush#KR1<br>""EUW:"" Hide on bush#61151`)
	if len(ids) != 2 || ids[0] != "KR: Hide on bush#KR1" || ids[1] != "EUW: Hide on bush#61151" {
		t.Fatalf("unexpected soloqueue parse: %+v", ids)
	}
	norm := normalizeExternalImageURL("https://static.wikia.nocookie.net/lolesports_gamepedia_en/images/7/78/T1logo_profile.png/revision/latest?cb=2022")
	if !strings.Contains(norm, "format=original") {
		t.Fatalf("expected format=original in %s", norm)
	}
}

func TestCargoRateLimitDoesNotTriggerAbortedReloginAndMsiHonorFormat(t *testing.T) {
	if got := FormatHonorTitle("MSI", 2025, "MSI 2025", 1, "1", false); got != "MSI 2025 冠军" {
		t.Fatalf("expected 'MSI 2025 冠军', got %q", got)
	}
	if got := FormatHonorTitle("MSI", 2025, "MSI 2025", 1, "1", true); got != "MSI 2025 决赛 MVP (FMVP)" {
		t.Fatalf("expected 'MSI 2025 决赛 MVP (FMVP)', got %q", got)
	}

	var cargoCalls int
	var loginCalls int
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		q := r.URL.Query()
		if r.Method == http.MethodPost {
			loginCalls++
			if loginCalls == 1 {
				_ = json.NewEncoder(w).Encode(map[string]any{"login": map[string]string{"result": "Success"}})
			} else {
				_ = json.NewEncoder(w).Encode(map[string]any{
					"login": map[string]string{
						"result": "Aborted",
						"reason": `Cannot log in when using MediaWiki\Session\BotPasswordSessionProvider sessions.`,
					},
				})
			}
			return
		}
		if q.Get("action") == "query" && q.Get("meta") == "tokens" {
			_ = json.NewEncoder(w).Encode(map[string]any{
				"query": map[string]any{"tokens": map[string]string{"logintoken": "t1"}},
			})
			return
		}
		if q.Get("action") == "cargoquery" {
			cargoCalls++
			if cargoCalls == 1 {
				_ = json.NewEncoder(w).Encode(map[string]any{
					"error": map[string]string{"code": "ratelimited", "info": "Too many requests"},
				})
				return
			}
			_ = json.NewEncoder(w).Encode(map[string]any{
				"cargoquery": []map[string]any{{"title": map[string]string{"Ok": "1"}}},
			})
		}
	}))
	defer srv.Close()

	svc, err := New(Config{
		LeaguepediaAPIURL: srv.URL + "/api.php",
		Username:          "bot@x",
		Password:          "pw",
		CacheDir:          t.TempDir(),
	})
	if err != nil {
		t.Fatalf("New: %v", err)
	}
	rows, err := svc.cargoQuery(context.Background(), cargoQueryParams{Tables: "Tournaments", Fields: "Ok"})
	if err != nil || len(rows) != 1 || rows[0]["Ok"] != "1" {
		t.Fatalf("expected rate-limited retry to succeed without Aborted login lock, err=%v rows=%+v", err, rows)
	}
	if loginCalls != 1 {
		t.Fatalf("expected rate-limit retry NOT to force relogin, got loginCalls=%d", loginCalls)
	}

	// Simulate BotPasswordSessionProvider Aborted response directly
	svc.loggedIn = false
	if err := svc.ensureBotLoginLocked(context.Background()); err != nil {
		t.Fatalf("expected Aborted BotPasswordSessionProvider to be treated as active session, got %v", err)
	}
	if !svc.loggedIn {
		t.Fatalf("expected loggedIn=true after active BotPasswordSessionProvider response")
	}
}

func TestTeamsAndTftEsports(t *testing.T) {
	wikitext := `{{Infobox league|game=tft
|name=Teamfight Tactics Macao Open
|shortname=TFT Macao Open
|sdate=2024-12-13
|edate=2024-12-15
|prizepoolusd=308,500
|city=Cotai
|country=Macau
|patch=14.24
|participants_number=512
}}
{{SoloPrizePool|syncPlayers=1
|{{Slot|usdprize=100000|{{SoloOpponent|Shiquz|flag=cn}}}}
|{{Slot|usdprize=25000|{{SoloOpponent|LiLuo|flag=cn}}}}
|{{Slot|usdprize=15000|{{SoloOpponent|title|flag=jp}}}}
}}`
	sum, standings := parseTftWikitextPage("TFT_Open_Series/TFT_Macao_Open", wikitext)
	if sum.ShortName != "TFT Macao Open" || sum.Year != 2024 || sum.Champion != "Shiquz" || len(standings) != 3 || standings[1].PrizeUsd != "$25,000" {
		t.Fatalf("unexpected parsed TFT tournament: %+v standings=%+v", sum, standings)
	}

	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		q := r.URL.Query()
		if q.Get("action") == "cargoquery" {
			tbl := q.Get("tables")
			switch {
			case strings.Contains(tbl, "Tournaments") && !strings.Contains(tbl, "TournamentResults") && !strings.Contains(tbl, "TournamentRosters") && !strings.Contains(tbl, "MatchSchedule") && !strings.Contains(tbl, "ScoreboardGames"):
				_ = json.NewEncoder(w).Encode(map[string]any{
					"cargoquery": []map[string]any{{"title": map[string]string{
						"OverviewPage": "2024 Season World Championship", "Name": "Worlds 2024", "League": "World Championship", "Region": "International", "DateStart": "2024-09-25", "Year": "2024",
					}}},
				})
			case strings.Contains(tbl, "TournamentResults"):
				_ = json.NewEncoder(w).Encode(map[string]any{
					"cargoquery": []map[string]any{{"title": map[string]string{
						"OverviewPage": "2024 Season World Championship", "League": "World Championship", "Region": "International", "Team": "T1", "Place": "1", "Place Number": "1", "Prize USD": "$450,000", "RosterLinks": "Faker;;Keria",
					}}},
				})
			case strings.Contains(tbl, "TournamentRosters"):
				_ = json.NewEncoder(w).Encode(map[string]any{
					"cargoquery": []map[string]any{{"title": map[string]string{
						"OverviewPage": "2024 Season World Championship", "League": "World Championship", "Region": "International", "Team": "T1", "Short": "T1", "RosterLinks": "Faker", "Roles": "Mid", "Flags": "South Korea",
					}}},
				})
			case strings.Contains(tbl, "MatchSchedule"):
				_ = json.NewEncoder(w).Encode(map[string]any{
					"cargoquery": []map[string]any{{"title": map[string]string{
						"OverviewPage": "2024 Season World Championship", "League": "World Championship", "Region": "International", "MatchId": "w24-fin", "Tab": "Finals", "Round": "Finals", "Team1": "T1", "Team2": "BLG", "Team1Score": "3", "Team2Score": "2", "Winner": "1", "BestOf": "5", "DateTime UTC": "2024-11-02 14:00:00",
					}}},
				})
			case strings.Contains(tbl, "ScoreboardGames"):
				_ = json.NewEncoder(w).Encode(map[string]any{
					"cargoquery": []map[string]any{{"title": map[string]string{
						"Team1": "T1", "Team2": "BLG", "Winner": "1", "Team1Picks": "Ahri", "Team2Picks": "Sylas", "League": "World Championship", "Region": "International",
					}}},
				})
			case tbl == "Teams":
				_ = json.NewEncoder(w).Encode(map[string]any{
					"cargoquery": []map[string]any{{"title": map[string]string{
						"Name": "T1", "OverviewPage": "T1", "Short": "T1", "Region": "Korea", "Location": "Seoul", "HeadCoach": "kkOma",
					}}},
				})
			default:
				_ = json.NewEncoder(w).Encode(map[string]any{"cargoquery": []any{}})
			}
			return
		}
		if strings.Contains(r.URL.Path, "versions.json") {
			_ = json.NewEncoder(w).Encode([]string{"16.23.1"})
			return
		}
		if strings.Contains(r.URL.Path, "championFull.json") {
			_ = json.NewEncoder(w).Encode(map[string]any{"data": map[string]any{"Ahri": map[string]any{"id": "Ahri", "name": "九尾妖狐", "title": "阿狸"}}})
			return
		}
		// Liquipedia TFT MediaWiki mock
		if q.Get("list") == "categorymembers" {
			_ = json.NewEncoder(w).Encode(map[string]any{"query": map[string]any{"categorymembers": []map[string]string{{"title": "TFT_Open_Series/TFT_Macao_Open"}}}})
			return
		}
		if q.Get("list") == "search" {
			_ = json.NewEncoder(w).Encode(map[string]any{"query": map[string]any{"search": []any{}}})
			return
		}
		if q.Get("prop") == "revisions" {
			_ = json.NewEncoder(w).Encode(map[string]any{
				"query": map[string]any{"pages": map[string]any{"1": map[string]any{
					"title": "TFT_Open_Series/TFT_Macao_Open",
					"revisions": []map[string]any{{"slots": map[string]any{"main": map[string]string{"*": wikitext}}}},
				}}},
			})
			return
		}
		_ = json.NewEncoder(w).Encode(map[string]any{"query": map[string]any{}})
	}))
	defer srv.Close()

	svc, err := New(Config{
		LeaguepediaAPIURL:   srv.URL + "/api.php",
		LiquipediaTftAPIURL: srv.URL + "/tft.php",
		DataDragonBaseURL:   srv.URL,
		CacheDir:            t.TempDir(),
	})
	if err != nil {
		t.Fatalf("esports.New: %v", err)
	}
	ctx := context.Background()

	teams, err := svc.GetTeams(ctx, true)
	if err != nil || len(teams.Items) != 1 || teams.Items[0].WorldsTitles != 1 {
		t.Fatalf("unexpected GetTeams: %+v err=%v", teams, err)
	}
	teamDet, err := svc.GetTeamDetail(ctx, "T1")
	if err != nil || teamDet.Coach != "kkOma" || len(teamDet.RecentMatches) != 1 || len(teamDet.ChampionStats) != 1 {
		t.Fatalf("unexpected GetTeamDetail: %+v err=%v", teamDet, err)
	}

	tftOv, err := svc.GetTftOverview(ctx, true)
	if err != nil || len(tftOv.Tournaments) != 1 || tftOv.TopPlayers[0].Player != "Shiquz" || tftOv.TopPlayers[0].Titles != 1 {
		t.Fatalf("unexpected GetTftOverview: %+v err=%v", tftOv, err)
	}
}
