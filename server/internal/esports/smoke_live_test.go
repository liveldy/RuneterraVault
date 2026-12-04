package esports

import (
	"context"
	"os"
	"testing"
)

func TestLiveLeaguepediaSmoke(t *testing.T) {
	if os.Getenv("RV_LIVE_SMOKE") != "1" {
		t.Skip("set RV_LIVE_SMOKE=1 to run live Leaguepedia smoke test")
	}
	svc, err := New(Config{
		Username: os.Getenv("LEAGUEPEDIA_USER"),
		Password: os.Getenv("LEAGUEPEDIA_PASS"),
		CacheDir: t.TempDir(),
	})
	if err != nil {
		t.Fatalf("New: %v", err)
	}
	ctx := context.Background()
	ov, err := svc.GetOverview(ctx, true)
	if err != nil {
		t.Fatalf("GetOverview: %v", err)
	}
	t.Logf("Overview: Worlds=%d MSI=%d Players=%d ChampsZh=%d", len(ov.Worlds), len(ov.Msi), ov.TotalPlayers, ov.ChampionsZh)
	for i := 0; i < 3 && i < len(ov.Worlds); i++ {
		t.Logf("Worlds[%d]: %+v", i, ov.Worlds[i])
	}
	for i := 0; i < 3 && i < len(ov.Msi); i++ {
		t.Logf("MSI[%d]: %+v", i, ov.Msi[i])
	}
	for i := 0; i < 6 && i < len(ov.HotPlayers); i++ {
		p := ov.HotPlayers[i]
		t.Logf("Hot[%d]: ID=%s NameZh=%s Team=%s Region=%s Honors=%d Best=%s Img=%s",
			i, p.ID, p.NameZh, p.TeamZh, p.RegionZh, len(p.Honors), p.BestHonorLabel, p.PortraitURL)
	}
	td, err := svc.GetTournamentDetail(ctx, "2024 Season World Championship")
	if err != nil {
		t.Fatalf("GetTournamentDetail: %v", err)
	}
	t.Logf("S14: Standings=%d Matches=%d Games=%d ChampStats=%d",
		len(td.Standings), len(td.Matches), len(td.Games), len(td.ChampionStats))
	if len(td.ChampionStats) > 0 {
		t.Logf("TopPB: %+v", td.ChampionStats[0])
	}
	pd, err := svc.GetPlayerDetail(ctx, "Faker")
	if err != nil {
		t.Fatalf("GetPlayerDetail: %v", err)
	}
	t.Logf("Faker: Stats=%+v Pool=%d Appearances=%d Images=%d Honors=%d",
		pd.CareerStats, len(pd.ChampionPool), len(pd.Appearances), len(pd.Images), len(pd.Honors))
}
