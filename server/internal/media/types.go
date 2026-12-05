package media

// VideoCategory defines curated CG film classifications.
const (
	CatSeasonCG = "season"
	CatHeroCG   = "hero"
	CatLoreCG   = "lore"
	CatMusicCG  = "music"
	CatArcaneCG = "arcane"
)

// CategoryLabelZh returns the localized Chinese display label for a video category.
func CategoryLabelZh(cat string) string {
	switch cat {
	case CatHeroCG:
		return "英雄 CG"
	case CatLoreCG:
		return "符文之地"
	case CatMusicCG:
		return "音乐动画"
	case CatArcaneCG:
		return "双城之战"
	default:
		return "赛季 CG"
	}
}

// VideoEntry represents one curated pure-CG official League of Legends video.
type VideoEntry struct {
	ID            string  `json:"id"`
	YouTubeURL    string  `json:"youtube_url"`
	TitleEn       string  `json:"title_en"`
	TitleZh       string  `json:"title_zh"`
	Category      string  `json:"category"`
	CategoryZh    string  `json:"category_zh"`
	DurationSec   int     `json:"duration_sec"`
	PublishedAt   string  `json:"published_at"`
	CoverURL      string  `json:"cover_url"`
	RemoteThumb   string  `json:"remote_thumb,omitempty"`
	MaxQuality    string  `json:"max_quality,omitempty"`
	Status        string  `json:"status,omitempty"`         // idle | downloading | muxing | ready | error
	Progress      float64 `json:"progress,omitempty"`       // 0..100
	ErrorMessage  string  `json:"error_message,omitempty"`
	FileSize      int64   `json:"file_size,omitempty"`
	ActiveViewers int     `json:"active_viewers,omitempty"`
}

// CatalogResponse is returned by GET /api/v1/media/videos.
type CatalogResponse struct {
	UpdatedAt  string       `json:"updated_at"`
	NextSyncAt string       `json:"next_sync_at"`
	Total      int          `json:"total"`
	Items      []VideoEntry `json:"items"`
}

// PrepareResponse is returned by POST /api/v1/media/videos/{id}/prepare and GET .../status.
type PrepareResponse struct {
	ID            string  `json:"id"`
	Status        string  `json:"status"`
	Progress      float64 `json:"progress"`
	Quality       string  `json:"quality,omitempty"`
	StreamURL     string  `json:"stream_url,omitempty"`
	FileSize      int64   `json:"file_size,omitempty"`
	ActiveViewers int     `json:"active_viewers"`
	Message       string  `json:"message,omitempty"`
}

// SessionActionRequest holds viewer client session identifier for heartbeat/close calls.
type SessionActionRequest struct {
	ClientID string `json:"client_id"`
}
