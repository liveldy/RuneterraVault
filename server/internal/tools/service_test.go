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
	if !cat.Ok || len(cat.Tracks) < 4 || len(cat.Presets) < 2 {
		t.Fatalf("unexpected catalog: %+v", cat)
	}
	if cat.Tracks[0].ChampionName != "迦娜" || cat.Tracks[0].BandKey != "Guofeng" {
		t.Fatalf("expected Janna Guofeng track first, got %+v", cat.Tracks[0])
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
}
