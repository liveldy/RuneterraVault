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
					{"FileName": "T1 Faker 2024 Worlds.png", "Link": "Faker", "Team": "T1", "Tournament": "Worlds 2024", "ImageType": "Jersey", "SortDate": "2024-10-01"},
				}
			case tables == "MatchSchedule":
				rows = []map[string]string{
					{"OverviewPage": "2024 Season World Championship", "Tab": "Knockouts", "MatchId": "Finals", "Round": "Finals", "BestOf": "5", "Team1": "Bilibili Gaming", "Team2": "T1", "Team1Score": "2", "Team2Score": "3", "Winner": "2", "DateTime UTC": "2024-11-02 14:00:00"},
				}
			case tables == "ScoreboardGames":
				rows = []map[string]string{
					{"OverviewPage": "2024 Season World Championship", "GameId": "Finals_G5", "Team1": "Bilibili Gaming", "Team2": "T1", "Winner": "2", "Gamelength": "32:14", "Patch": "14.18", "DateTime UTC": "2024-11-02 18:00:00", "Team1Bans": "Ahri,Annie", "Team2Bans": "K'Sante", "Team1Picks": "Ahri", "Team2Picks": "Galio"},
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
	if len(ov.Worlds) != 1 || ov.Worlds[0].Code != "S14" || ov.Worlds[0].Champion != "T1" {
		t.Fatalf("unexpected Worlds overview (must exclude LPL Regional Finals): %+v", ov.Worlds)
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

	// Player full dossier
	pd, err := svc.GetPlayerDetail(ctx, "Faker")
	if err != nil {
		t.Fatalf("GetPlayerDetail: %v", err)
	}
	if pd.CareerStats.Games != 1 || pd.CareerStats.Wins != 1 || len(pd.ChampionPool) != 1 || len(pd.Images) != 1 {
		t.Fatalf("unexpected player detail: stats=%+v pool=%d imgs=%d", pd.CareerStats, len(pd.ChampionPool), len(pd.Images))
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
