package media

import "net/http"

// Config configures the Media channel & resolver service.
type Config struct {
	CacheDir string
}

// SourceDescriptor describes an official or custom video feed source.
type SourceDescriptor struct {
	ID         string `json:"id"`
	Name       string `json:"name"`
	Platform   string `json:"platform"` // youtube | bilibili | custom
	Game       string `json:"game"`     // lol | tft | all
	ChannelID  string `json:"channel_id,omitempty"`
	UID        string `json:"uid,omitempty"`
	Keyword    string `json:"keyword,omitempty"`
	FeedURL    string `json:"feed_url"`
	IsOfficial bool   `json:"is_official"`
}

// SourcesResponse is returned by GET /api/v1/media/sources.
type SourcesResponse struct {
	UpdatedAt string             `json:"updated_at"`
	Items     []SourceDescriptor `json:"items"`
}

// VideoEntry represents one video item fetched from YouTube/Bilibili/custom feeds.
type VideoEntry struct {
	ID           string `json:"id"`
	Title        string `json:"title"`
	Description  string `json:"description,omitempty"`
	Platform     string `json:"platform"`
	SourceID     string `json:"source_id"`
	SourceName   string `json:"source_name"`
	Author       string `json:"author"`
	PublishedAt  string `json:"published_at"`
	DurationText string `json:"duration_text,omitempty"`
	ViewCount    string `json:"view_count,omitempty"`
	ThumbnailURL string `json:"thumbnail_url"`
	WatchURL     string `json:"watch_url"`
	EmbedURL     string `json:"embed_url,omitempty"`
}

// FeedResponse is returned by GET /api/v1/media/feed.
type FeedResponse struct {
	Source               SourceDescriptor `json:"source"`
	UpdatedAt            string           `json:"updated_at"`
	DataSource           string           `json:"data_source"`
	RequiresClientEngine bool             `json:"requires_client_engine"`
	Notice               string           `json:"notice,omitempty"`
	Items                []VideoEntry     `json:"items"`
}

// MediaHTTP defines proxy interface helpers.
type MediaHTTP interface {
	ServeImageProxy(w http.ResponseWriter, r *http.Request)
}
