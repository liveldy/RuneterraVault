package media

import (
	"os"
	"path/filepath"
	"testing"
	"time"
)

func TestIsPureLolCGTitle_StrictFiltering(t *testing.T) {
	pass := []string{
		"Salvation (ft. Forts) | For Demacia 2026 Season 1 Cinematic - League of Legends",
		"Welcome to Noxus - Bite Marks (ft. TEYA) | 2025 Season 1 Cinematic - League of Legends",
		"Tales of Runeterra: Demacia | “Before Glory” - League of Legends",
		"K/DA - MORE ft. Madison Beer, (G)I-DLE (Official Music Video)",
		"ANNIE: Origins | League of Legends",
	}
	for _, title := range pass {
		if !IsPureLolCGTitle(title, 180) {
			t.Fatalf("expected CG title to pass filter: %s", title)
		}
	}

	reject := []string{
		"Season 1 2027 | Dev Update - League of Legends",
		"Locke Champion Spotlight | Gameplay - League of Legends",
		"Locke, the Ashen Exorcist | Champion Theme - League of Legends",
		"Vi, the Piltover Enforcer | Login Screen - League of Legends",
		"Eternal Aspects Diana & Leona | Official Skins Trailer - League of Legends",
		"K/DA - FIRESTARTER - Official Choreography Video | League of Legends",
		"Worlds 2026 Final Opening Ceremony ft. K/DA",
		"Three-peat, 1 Dynasty: T1 Worlds 2025 Skins | Behind the Scenes",
		"Heart of the Forest | Enchanted Wilds Set Cinematic - Teamfight Tactics",
	}
	for _, title := range reject {
		if IsPureLolCGTitle(title, 180) {
			t.Fatalf("expected non-CG/gameplay/theme/live title to be rejected: %s", title)
		}
	}
}

func TestReapExpiredVideos_DeletesAfter5MinutesKeepsCover(t *testing.T) {
	tmp := t.TempDir()
	svc, err := New(Config{CacheDir: tmp})
	if err != nil {
		t.Fatalf("New failed: %v", err)
	}

	vid := "e3D7Fj1PsWk"
	coverPath := filepath.Join(tmp, "covers", vid+".jpg")
	videoPath := filepath.Join(tmp, "videos", vid+".mp4")
	if err := os.WriteFile(coverPath, []byte("resident-cover-bytes"), 0o644); err != nil {
		t.Fatal(err)
	}
	if err := os.WriteFile(videoPath, make([]byte, 8192), 0o644); err != nil {
		t.Fatal(err)
	}

	st := svc.getOrCreateState(vid)
	t0 := time.Now()
	st.mu.Lock()
	st.Status = "ready"
	st.Progress = 100
	st.Viewers["c1"] = t0
	st.mu.Unlock()

	// Closing session starts 5-minute countdown
	svc.CloseSession(vid, "c1")
	if n := svc.ReapExpiredVideos(t0.Add(4 * time.Minute)); n != 0 {
		t.Fatalf("expected 0 deletions at 4m, got %d", n)
	}
	if _, err := os.Stat(videoPath); err != nil {
		t.Fatalf("video must stay cached before 5m: %v", err)
	}

	// Past 5m: MP4 removed, cover permanently retained
	if n := svc.ReapExpiredVideos(t0.Add(6 * time.Minute)); n != 1 {
		t.Fatalf("expected 1 deletion after 5m, got %d", n)
	}
	if _, err := os.Stat(videoPath); !os.IsNotExist(err) {
		t.Fatalf("expected video to be deleted after >5m")
	}
	if _, err := os.Stat(coverPath); err != nil {
		t.Fatalf("cover thumbnail must stay permanently on server: %v", err)
	}
}
