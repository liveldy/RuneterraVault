package tools

import (
	"context"
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"
)

func TestMixerCatalogAndStemValidation(t *testing.T) {
	svc, err := New(Config{
		CacheDir:    t.TempDir(),
		StemBaseURL: "http://127.0.0.1:0/",
	})
	if err != nil {
		t.Fatalf("tools.New failed: %v", err)
	}

	cat, err := svc.GetMixerCatalog(context.Background())
	if err != nil {
		t.Fatalf("GetMixerCatalog failed: %v", err)
	}
	if !cat.Ok || len(cat.Bands) < 22 || len(cat.Tracks) < 60 || len(cat.Presets) < 6 {
		t.Fatalf("expected full Set 19 catalog (>=22 bands, >=60 tracks), got bands=%d tracks=%d presets=%d",
			len(cat.Bands), len(cat.Tracks), len(cat.Presets))
	}
	if cat.Tracks[0].ChampionName != "迦娜" || cat.Tracks[0].BandKey != "Guofeng" {
		t.Fatalf("expected Janna Guofeng track first, got %+v", cat.Tracks[0])
	}

	// Verify case-insensitive OceanSong Act2 + DJSona + IonicSpark + Goth + Baron resolution
	has := func(id string) *MixerUnitTrack {
		for i := range cat.Tracks {
			if cat.Tracks[i].ID == id {
				return &cat.Tracks[i]
			}
		}
		return nil
	}
	for _, mustID := range []string{"ionic-top", "goth-top", "illbeats-top", "baron-monster", "djsona-top", "os-top", "mariachi-top", "tango-top", "rnb-top", "rock-top"} {
		tr := has(mustID)
		if tr == nil || len(tr.Stems) == 0 {
			t.Fatalf("missing required Set 19 track or stems for %s", mustID)
		}
	}

	// Verify parseStemFilename normalizes Oceansong Act2 + Combat + _A1 suffix + Base
	st1 := parseStemFilename("A_Music_ME_Set19_Oceansong_Steeldrum_Act2_Prep_Gold_A1.ogg", remoteFactsJSON{})
	if st1.bandLower != "oceansong" || st1.layerLower != "steeldrum" || st1.act != "Act2" || st1.phase != "Prep" || st1.tier != "Gold" {
		t.Fatalf("unexpected parse for Oceansong Steeldrum Act2: %+v", st1)
	}
	st2 := parseStemFilename("A_Music_ME_Set19_Baron_MonsterBand_Act1_Combat_Gold_A.ogg", remoteFactsJSON{})
	if st2.bandLower != "baron" || st2.layerLower != "monsterband" || st2.act != "Act1" || st2.phase != "Battle" || st2.tier != "Gold" {
		t.Fatalf("unexpected parse for Baron MonsterBand Combat: %+v", st2)
	}

	reqBad := httptest.NewRequest(http.MethodGet, "/api/v1/tools/mixer/stem?file=../secret.ogg", nil)
	recBad := httptest.NewRecorder()
	svc.ServeStemAudio(recBad, reqBad)
	if recBad.Code != http.StatusBadRequest {
		t.Fatalf("expected 400 for path traversal stem, got %d", recBad.Code)
	}

	reqBadImg := httptest.NewRequest(http.MethodGet, "/api/v1/tools/img?u=http://169.254.169.254/latest", nil)
	recBadImg := httptest.NewRecorder()
	svc.ServeImageProxy(recBadImg, reqBadImg)
	if recBadImg.Code != http.StatusBadRequest {
		t.Fatalf("expected 400 for SSRF image proxy, got %d", recBadImg.Code)
	}

	rules := svc.GetScoutingRules()
	if !rules.Ok || len(rules.Servers) < 8 || !strings.Contains(rules.FormulaName, "Akari") {
		t.Fatalf("unexpected scouting rules: %+v", rules)
	}

	quotes := svc.DefaultChampionQuotes()
	if len(quotes) < 35 {
		t.Fatalf("expected >=35 seeded champion quotes, got %d", len(quotes))
	}

	reqBadAudio := httptest.NewRequest(http.MethodGet, "/api/v1/tools/quotes/audio?kind=bad&id=103", nil)
	recBadAudio := httptest.NewRecorder()
	svc.ServeQuoteAudio(recBadAudio, reqBadAudio)
	if recBadAudio.Code != http.StatusBadRequest {
		t.Fatalf("expected 400 for invalid quote audio kind, got %d", recBadAudio.Code)
	}

	pets := svc.ListPets()
	if len(pets) != 2 || pets[0].PetID != "68001" || pets[1].PetID != "49001" {
		t.Fatalf("unexpected pets catalog: %+v", pets)
	}
}
