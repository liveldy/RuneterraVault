package media

import (
	"context"
	"testing"
)

func TestDefaultSourcesAndDirectUrlExtraction(t *testing.T) {
	svc, err := New(Config{CacheDir: t.TempDir()})
	if err != nil {
		t.Fatalf("media.New: %v", err)
	}
	srcs := svc.GetSources()
	if len(srcs.Items) != 4 {
		t.Fatalf("expected 4 official media sources, got %d", len(srcs.Items))
	}
	ctx := context.Background()

	// Verify direct YouTube URL handling
	ytFeed, err := svc.GetFeed(ctx, "", "https://www.youtube.com/watch?v=dQw4w9WgXcQ", "youtube", "Official Trailer")
	if err != nil || len(ytFeed.Items) != 1 || ytFeed.Items[0].ID != "dQw4w9WgXcQ" {
		t.Fatalf("unexpected direct YouTube feed: %+v err=%v", ytFeed, err)
	}

	// Verify direct Bilibili BV extraction
	biliFeed, err := svc.GetFeed(ctx, "", "https://www.bilibili.com/video/BV1GJ411x7h7", "bilibili", "LoL S15")
	if err != nil || len(biliFeed.Items) != 1 || biliFeed.Items[0].ID != "BV1GJ411x7h7" {
		t.Fatalf("unexpected direct Bilibili feed: %+v err=%v", biliFeed, err)
	}
}
