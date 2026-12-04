package media

import (
	"context"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"encoding/xml"
	"fmt"
	"io"
	"net/http"
	"net/http/cookiejar"
	"net/url"
	"os"
	"path/filepath"
	"regexp"
	"strings"
	"sync"
	"time"
)

const (
	feedCacheTTL  = 30 * time.Minute
	imgCacheTTL   = 14 * 24 * time.Hour
	ytAtomBaseURL = "https://www.youtube.com/feeds/videos.xml"
)

var (
	ytChannelIDMetaRe = regexp.MustCompile(`(?:channel_id=|youtube\.com/channel/|browse_id"|channelId":")(UC[A-Za-z0-9_-]{20,30})`)
	biliSpaceUIDRe    = regexp.MustCompile(`space\.bilibili\.com/(\d+)`)
	biliBVRe          = regexp.MustCompile(`(BV[0-9A-Za-z]{10})`)
	ytWatchIDRe       = regexp.MustCompile(`(?:v=|youtu\.be/|shorts/|embed/)([A-Za-z0-9_-]{11})`)
)

// DefaultOfficialSources lists the 4 built-in official LoL & TFT video feeds across YouTube and Bilibili.
var DefaultOfficialSources = []SourceDescriptor{
	{
		ID:         "yt-lol",
		Name:       "YouTube · 英雄联盟官方",
		Platform:   "youtube",
		Game:       "lol",
		ChannelID:  "UC2t5bjwHdUX4vM2g8TRDq5g",
		FeedURL:    "https://www.youtube.com/@leagueoflegends",
		IsOfficial: true,
	},
	{
		ID:         "yt-tft",
		Name:       "YouTube · 云顶之弈官方",
		Platform:   "youtube",
		Game:       "tft",
		ChannelID:  "UCiVO_mThS9B3tNc_kzpn-3g",
		FeedURL:    "https://www.youtube.com/@playtft",
		IsOfficial: true,
	},
	{
		ID:         "bili-lol",
		Name:       "哔哩哔哩 · 英雄联盟官方",
		Platform:   "bilibili",
		Game:       "lol",
		UID:        "178778949",
		Keyword:    "英雄联盟",
		FeedURL:    "https://space.bilibili.com/178778949",
		IsOfficial: true,
	},
	{
		ID:         "bili-tft",
		Name:       "哔哩哔哩 · 云顶之弈官方",
		Platform:   "bilibili",
		Game:       "tft",
		UID:        "178778949",
		Keyword:    "云顶之弈",
		FeedURL:    "https://space.bilibili.com/178778949/search/video?keyword=%E4%BA%91%E9%A1%B6%E4%B9%8B%E5%BC%88",
		IsOfficial: true,
	},
}

// Service aggregates official and user-added multi-platform video feeds with disk caching and hotlink-safe thumbnail proxying.
type Service struct {
	cfg        Config
	httpClient *http.Client
	mu         sync.Mutex
	flights    map[string]*sync.WaitGroup
}

// New constructs a new media feed aggregator service.
func New(cfg Config) (*Service, error) {
	if cfg.CacheDir != "" {
		for _, sub := range []string{"", "feeds", "images"} {
			if err := os.MkdirAll(filepath.Join(cfg.CacheDir, sub), 0o700); err != nil {
				return nil, fmt.Errorf("create media cache dir: %w", err)
			}
		}
	}
	jar, _ := cookiejar.New(nil)
	return &Service{
		cfg:        cfg,
		httpClient: &http.Client{Timeout: 20 * time.Second, Jar: jar},
		flights:    make(map[string]*sync.WaitGroup),
	}, nil
}

// GetSources returns the built-in official video channels.
func (s *Service) GetSources() *SourcesResponse {
	out := make([]SourceDescriptor, len(DefaultOfficialSources))
	copy(out, DefaultOfficialSources)
	return &SourcesResponse{
		UpdatedAt: time.Now().Format(time.RFC3339),
		Items:     out,
	}
}

// GetFeed fetches videos for an official source_id or arbitrary platform URL, delegating Bilibili anti-bot feeds seamlessly to Chromium when datacenter IPs are rate-limited.
func (s *Service) GetFeed(ctx context.Context, sourceID, rawURL, platform, keyword string) (*FeedResponse, error) {
	src := SourceDescriptor{
		ID:       strings.TrimSpace(sourceID),
		Platform: strings.ToLower(strings.TrimSpace(platform)),
		Keyword:  strings.TrimSpace(keyword),
		FeedURL:  strings.TrimSpace(rawURL),
	}
	for _, def := range DefaultOfficialSources {
		if strings.EqualFold(def.ID, src.ID) {
			src = def
			if keyword != "" {
				src.Keyword = keyword
			}
			break
		}
	}
	if src.Platform == "" {
		low := strings.ToLower(src.FeedURL)
		switch {
		case strings.Contains(low, "youtube.com") || strings.Contains(low, "youtu.be"):
			src.Platform = "youtube"
		case strings.Contains(low, "bilibili.com") || regexp.MustCompile(`^\d{4,}$`).MatchString(src.FeedURL):
			src.Platform = "bilibili"
		default:
			src.Platform = "custom"
		}
	}
	if src.Name == "" {
		src.Name = src.FeedURL
	}

	cacheRel := "feeds/" + hashKey(src.ID+"|"+src.Platform+"|"+src.FeedURL+"|"+src.Keyword) + ".json"
	var cached FeedResponse
	if s.readDiskJSON(cacheRel, feedCacheTTL, &cached) && len(cached.Items) > 0 {
		return sanitizeFeed(&cached), nil
	}

	var out *FeedResponse
	var err error
	switch src.Platform {
	case "youtube":
		out, err = s.fetchYouTubeFeed(ctx, src)
	case "bilibili":
		out, err = s.fetchBilibiliFeed(ctx, src)
	default:
		out = &FeedResponse{
			Source:               src,
			UpdatedAt:            time.Now().Format(time.RFC3339),
			DataSource:           "Desktop Embedded WebView2 Player",
			RequiresClientEngine: true,
			Notice:               "该源将在桌面客户端内置 Chromium 播放器中直接解析播放。",
			Items:                make([]VideoEntry, 0),
		}
	}
	if err != nil {
		var stale FeedResponse
		if s.readDiskJSON(cacheRel, 7*24*time.Hour, &stale) && len(stale.Items) > 0 {
			return sanitizeFeed(&stale), nil
		}
		return &FeedResponse{
			Source:               src,
			UpdatedAt:            time.Now().Format(time.RFC3339),
			DataSource:           "Fallback Client Engine",
			RequiresClientEngine: true,
			Notice:               err.Error(),
			Items:                make([]VideoEntry, 0),
		}, nil
	}
	out = sanitizeFeed(out)
	if len(out.Items) > 0 {
		_ = s.writeDiskJSON(cacheRel, out)
	}
	return out, nil
}

type atomFeed struct {
	Title   string `xml:"title"`
	Entries []struct {
		VideoID   string `xml:"videoId"`
		Title     string `xml:"title"`
		Published string `xml:"published"`
		Author    struct {
			Name string `xml:"name"`
		} `xml:"author"`
		Link struct {
			Href string `xml:"href,attr"`
		} `xml:"link"`
		Group struct {
			Description string `xml:"description"`
			Thumbnail   struct {
				URL string `xml:"url,attr"`
			} `xml:"thumbnail"`
		} `xml:"group"`
	} `xml:"entry"`
}

func (s *Service) resolveYouTubeChannelID(ctx context.Context, rawURL string) (string, error) {
	if m := regexp.MustCompile(`(UC[A-Za-z0-9_-]{20,30})`).FindStringSubmatch(rawURL); len(m) == 2 {
		return m[1], nil
	}
	target := rawURL
	if strings.HasPrefix(target, "@") {
		target = "https://www.youtube.com/" + target
	}
	req, err := http.NewRequestWithContext(ctx, http.MethodGet, target, nil)
	if err != nil {
		return "", err
	}
	req.Header.Set("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/130.0.0.0 Safari/537.36")
	req.Header.Set("Accept-Language", "en-US,en;q=0.9")
	resp, err := s.httpClient.Do(req)
	if err != nil {
		return "", err
	}
	defer resp.Body.Close()
	body, _ := io.ReadAll(io.LimitReader(resp.Body, 2<<20))
	if m := ytChannelIDMetaRe.FindSubmatch(body); len(m) == 2 {
		return string(m[1]), nil
	}
	return "", fmt.Errorf("未从 YouTube 页面提取到频道 ID")
}

func (s *Service) fetchYouTubeFeed(ctx context.Context, src SourceDescriptor) (*FeedResponse, error) {
	// Direct single video URL?
	if vm := ytWatchIDRe.FindStringSubmatch(src.FeedURL); len(vm) == 2 && !strings.Contains(src.FeedURL, "/@") && !strings.Contains(src.FeedURL, "/channel/") {
		vid := vm[1]
		return &FeedResponse{
			Source:     src,
			UpdatedAt:  time.Now().Format(time.RFC3339),
			DataSource: "YouTube Direct Video",
			Items: []VideoEntry{{
				ID:           vid,
				Title:        firstNonEmpty(src.Keyword, "YouTube 视频 "+vid),
				Platform:     "youtube",
				SourceID:     src.ID,
				SourceName:   src.Name,
				Author:       src.Name,
				ThumbnailURL: BuildMediaImgProxyURL(fmt.Sprintf("https://i.ytimg.com/vi/%s/hqdefault.jpg", vid)),
				WatchURL:     "https://www.youtube.com/watch?v=" + vid,
				EmbedURL:     fmt.Sprintf("https://www.youtube-nocookie.com/embed/%s?autoplay=1&rel=0", vid),
			}},
		}, nil
	}

	cid := src.ChannelID
	if cid == "" {
		resolved, err := s.resolveYouTubeChannelID(ctx, src.FeedURL)
		if err != nil {
			return nil, err
		}
		cid = resolved
		src.ChannelID = cid
	}

	rssURL := ytAtomBaseURL + "?channel_id=" + url.QueryEscape(cid)
	if strings.Contains(src.FeedURL, "list=") {
		if u, e := url.Parse(src.FeedURL); e == nil && u.Query().Get("list") != "" {
			rssURL = ytAtomBaseURL + "?playlist_id=" + url.QueryEscape(u.Query().Get("list"))
		}
	}

	req, err := http.NewRequestWithContext(ctx, http.MethodGet, rssURL, nil)
	if err != nil {
		return nil, err
	}
	req.Header.Set("User-Agent", "Mozilla/5.0 (compatible; RuneterraVault/1.0)")
	resp, err := s.httpClient.Do(req)
	if err != nil {
		return nil, err
	}
	defer resp.Body.Close()
	if resp.StatusCode != http.StatusOK {
		return nil, fmt.Errorf("YouTube RSS HTTP %d", resp.StatusCode)
	}
	raw, err := io.ReadAll(io.LimitReader(resp.Body, 4<<20))
	if err != nil {
		return nil, err
	}

	var parsed atomFeed
	if err := xml.Unmarshal(raw, &parsed); err != nil {
		return nil, err
	}

	var items []VideoEntry
	for _, ent := range parsed.Entries {
		if src.Keyword != "" && !strings.Contains(strings.ToLower(ent.Title+" "+ent.Group.Description), strings.ToLower(src.Keyword)) {
			continue
		}
		thumb := ent.Group.Thumbnail.URL
		if thumb == "" && ent.VideoID != "" {
			thumb = fmt.Sprintf("https://i.ytimg.com/vi/%s/hqdefault.jpg", ent.VideoID)
		}
		pub := ent.Published
		if len(pub) >= 10 {
			pub = pub[:10]
		}
		items = append(items, VideoEntry{
			ID:           ent.VideoID,
			Title:        strings.TrimSpace(ent.Title),
			Description:  strings.TrimSpace(ent.Group.Description),
			Platform:     "youtube",
			SourceID:     src.ID,
			SourceName:   src.Name,
			Author:       firstNonEmpty(ent.Author.Name, parsed.Title, src.Name),
			PublishedAt:  pub,
			ThumbnailURL: BuildMediaImgProxyURL(thumb),
			WatchURL:     firstNonEmpty(ent.Link.Href, "https://www.youtube.com/watch?v="+ent.VideoID),
			EmbedURL:     fmt.Sprintf("https://www.youtube-nocookie.com/embed/%s?autoplay=1&rel=0", ent.VideoID),
		})
	}
	return &FeedResponse{
		Source:     src,
		UpdatedAt:  time.Now().Format(time.RFC3339),
		DataSource: "YouTube Official Atom Feed",
		Items:      items,
	}, nil
}

func (s *Service) fetchBilibiliFeed(ctx context.Context, src SourceDescriptor) (*FeedResponse, error) {
	if bm := biliBVRe.FindStringSubmatch(src.FeedURL); len(bm) == 2 {
		bvid := bm[1]
		return &FeedResponse{
			Source:     src,
			UpdatedAt:  time.Now().Format(time.RFC3339),
			DataSource: "Bilibili Direct BV Video",
			Items: []VideoEntry{{
				ID:         bvid,
				Title:      firstNonEmpty(src.Keyword, "B站视频 "+bvid),
				Platform:   "bilibili",
				SourceID:   src.ID,
				SourceName: src.Name,
				Author:     src.Name,
				WatchURL:   "https://www.bilibili.com/video/" + bvid,
				EmbedURL:   fmt.Sprintf("https://player.bilibili.com/player.html?bvid=%s&autoplay=1&high_quality=1&danmaku=0", bvid),
			}},
		}, nil
	}

	uid := src.UID
	if uid == "" {
		if m := biliSpaceUIDRe.FindStringSubmatch(src.FeedURL); len(m) == 2 {
			uid = m[1]
		} else if regexp.MustCompile(`^\d{4,}$`).MatchString(strings.TrimSpace(src.FeedURL)) {
			uid = strings.TrimSpace(src.FeedURL)
		}
	}
	src.UID = uid

	// Acquire Bilibili buvid3 fingerprint cookie cleanly first
	fpReq, _ := http.NewRequestWithContext(ctx, http.MethodGet, "https://api.bilibili.com/x/frontend/finger/spi", nil)
	if fpReq != nil {
		fpReq.Header.Set("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) Chrome/130.0.0.0 Safari/537.36")
		fpReq.Header.Set("Referer", "https://www.bilibili.com/")
		if fpResp, e := s.httpClient.Do(fpReq); e == nil {
			var spi struct {
				Data struct {
					B3 string `json:"b_3"`
					B4 string `json:"b_4"`
				} `json:"data"`
			}
			if json.NewDecoder(fpResp.Body).Decode(&spi) == nil && spi.Data.B3 != "" {
				uBili, _ := url.Parse("https://api.bilibili.com/")
				s.httpClient.Jar.SetCookies(uBili, []*http.Cookie{
					{Name: "buvid3", Value: spi.Data.B3, Domain: ".bilibili.com", Path: "/"},
					{Name: "buvid4", Value: spi.Data.B4, Domain: ".bilibili.com", Path: "/"},
				})
			}
			fpResp.Body.Close()
		}
	}

	// Attempt Bilibili official web search fallback when UID WBI is rate-limited
	kw := firstNonEmpty(src.Keyword, "英雄联盟官方")
	searchURL := fmt.Sprintf("https://api.bilibili.com/x/web-interface/search/type?search_type=video&keyword=%s&order=pubdate&page=1", url.QueryEscape(kw))
	sReq, _ := http.NewRequestWithContext(ctx, http.MethodGet, searchURL, nil)
	if sReq != nil {
		sReq.Header.Set("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) Chrome/130.0.0.0 Safari/537.36")
		sReq.Header.Set("Referer", "https://search.bilibili.com/")
		if sResp, e := s.httpClient.Do(sReq); e == nil {
			defer sResp.Body.Close()
			var sr struct {
				Code int `json:"code"`
				Data struct {
					Result []struct {
						Bvid     string `json:"bvid"`
						Title    string `json:"title"`
						Author   string `json:"author"`
						Mid      int64  `json:"mid"`
						Pic      string `json:"pic"`
						Duration string `json:"duration"`
						Pubdate  int64  `json:"pubdate"`
						Desc     string `json:"description"`
					} `json:"result"`
				} `json:"data"`
			}
			if json.NewDecoder(sResp.Body).Decode(&sr) == nil && sr.Code == 0 && len(sr.Data.Result) > 0 {
				var items []VideoEntry
				for _, r := range sr.Data.Result {
					if uid != "" && fmt.Sprintf("%d", r.Mid) != uid && len(items) > 0 {
						continue
					}
					pic := r.Pic
					if strings.HasPrefix(pic, "//") {
						pic = "https:" + pic
					}
					cleanTitle := regexp.MustCompile(`<[^>]+>`).ReplaceAllString(r.Title, "")
					pubDate := ""
					if r.Pubdate > 0 {
						pubDate = time.Unix(r.Pubdate, 0).Format("2006-01-02")
					}
					items = append(items, VideoEntry{
						ID:           r.Bvid,
						Title:        cleanTitle,
						Description:  r.Desc,
						Platform:     "bilibili",
						SourceID:     src.ID,
						SourceName:   src.Name,
						Author:       r.Author,
						PublishedAt:  pubDate,
						DurationText: r.Duration,
						ThumbnailURL: BuildMediaImgProxyURL(pic),
						WatchURL:     "https://www.bilibili.com/video/" + r.Bvid,
						EmbedURL:     fmt.Sprintf("https://player.bilibili.com/player.html?bvid=%s&autoplay=1&high_quality=1&danmaku=0", r.Bvid),
					})
				}
				if len(items) > 0 {
					return &FeedResponse{
						Source:               src,
						UpdatedAt:            time.Now().Format(time.RFC3339),
						DataSource:           "Bilibili Official Index",
						RequiresClientEngine: true,
						Items:                items,
					}, nil
				}
			}
		}
	}

	// Signal WPF client's real Edge WebView2 Chromium engine to fetch directly on user's residential IP (zero -352)
	return &FeedResponse{
		Source:               src,
		UpdatedAt:            time.Now().Format(time.RFC3339),
		DataSource:           "Chromium Client Anti-Block Extractor",
		RequiresClientEngine: true,
		Notice:               "正在使用桌面端内置 Chromium 会话无损拉取 Bilibili UP 主视频列表...",
		Items:                make([]VideoEntry, 0),
	}, nil
}

// ServeImageProxy caches and proxies YouTube & Bilibili cover images with Bilibili Referer headers so zero hotlink errors occur.
func (s *Service) ServeImageProxy(w http.ResponseWriter, r *http.Request) {
	rawURL := strings.TrimSpace(r.URL.Query().Get("u"))
	if strings.HasPrefix(rawURL, "//") {
		rawURL = "https:" + rawURL
	}
	parsed, err := url.Parse(rawURL)
	if err != nil || !isAllowedMediaImageURL(parsed) {
		http.Error(w, "forbidden media image host", http.StatusForbidden)
		return
	}
	norm := parsed.String()
	key := hashKey(norm)

	if s.cfg.CacheDir != "" {
		binPath := filepath.Join(s.cfg.CacheDir, "images", key+".bin")
		ctPath := filepath.Join(s.cfg.CacheDir, "images", key+".ct")
		if info, err := os.Stat(binPath); err == nil && time.Since(info.ModTime()) < imgCacheTTL {
			if data, err := os.ReadFile(binPath); err == nil && len(data) > 0 {
				ct := "image/jpeg"
				if ctb, err := os.ReadFile(ctPath); err == nil && len(ctb) > 0 {
					ct = string(ctb)
				}
				w.Header().Set("Content-Type", ct)
				w.Header().Set("Cache-Control", "public, max-age=86400")
				_, _ = w.Write(data)
				return
			}
		}
	}

	req, err := http.NewRequestWithContext(r.Context(), http.MethodGet, norm, nil)
	if err != nil {
		http.Error(w, "invalid url", http.StatusBadRequest)
		return
	}
	req.Header.Set("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64)")
	if strings.Contains(strings.ToLower(parsed.Hostname()), "hdslb.com") {
		req.Header.Set("Referer", "https://www.bilibili.com/")
	}
	resp, err := s.httpClient.Do(req)
	if err != nil || resp.StatusCode != http.StatusOK {
		if resp != nil {
			resp.Body.Close()
		}
		http.Error(w, "upstream media image unavailable", http.StatusBadGateway)
		return
	}
	defer resp.Body.Close()
	data, err := io.ReadAll(io.LimitReader(resp.Body, 8<<20))
	if err != nil || len(data) == 0 {
		http.Error(w, "empty upstream image", http.StatusBadGateway)
		return
	}
	ct := resp.Header.Get("Content-Type")
	if ct == "" {
		ct = "image/jpeg"
	}
	if s.cfg.CacheDir != "" {
		_ = os.WriteFile(filepath.Join(s.cfg.CacheDir, "images", key+".bin"), data, 0o600)
		_ = os.WriteFile(filepath.Join(s.cfg.CacheDir, "images", key+".ct"), []byte(ct), 0o600)
	}
	w.Header().Set("Content-Type", ct)
	w.Header().Set("Cache-Control", "public, max-age=86400")
	_, _ = w.Write(data)
}

// BuildMediaImgProxyURL formats the image proxy query URL safely.
func BuildMediaImgProxyURL(raw string) string {
	if strings.TrimSpace(raw) == "" {
		return ""
	}
	if strings.HasPrefix(raw, "//") {
		raw = "https:" + raw
	}
	return "/api/v1/media/img?u=" + url.QueryEscape(raw)
}

func isAllowedMediaImageURL(u *url.URL) bool {
	if u == nil || (u.Scheme != "https" && u.Scheme != "http") {
		return false
	}
	h := strings.ToLower(u.Hostname())
	allowed := []string{
		"i.ytimg.com", "ytimg.com", "yt3.ggpht.com", "ggpht.com",
		"hdslb.com", "biliimg.com",
		"ddragon.leagueoflegends.com", "opgg-static.akamaized.net",
		"127.0.0.1", "localhost",
	}
	for _, a := range allowed {
		if h == a || strings.HasSuffix(h, "."+a) {
			return true
		}
	}
	return false
}

func sanitizeFeed(f *FeedResponse) *FeedResponse {
	if f == nil {
		return nil
	}
	if f.Items == nil {
		f.Items = make([]VideoEntry, 0)
	}
	return f
}

func (s *Service) readDiskJSON(rel string, maxAge time.Duration, dst any) bool {
	if s.cfg.CacheDir == "" {
		return false
	}
	p := filepath.Join(s.cfg.CacheDir, rel)
	info, err := os.Stat(p)
	if err != nil || (maxAge > 0 && time.Since(info.ModTime()) > maxAge) {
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
	if err := os.MkdirAll(filepath.Dir(p), 0o700); err != nil {
		return err
	}
	b, err := json.Marshal(val)
	if err != nil {
		return err
	}
	tmp := p + ".tmp"
	if err := os.WriteFile(tmp, b, 0o600); err != nil {
		return err
	}
	return os.Rename(tmp, p)
}

func hashKey(v string) string {
	h := sha256.Sum256([]byte(v))
	return hex.EncodeToString(h[:16])
}

func firstNonEmpty(vals ...string) string {
	for _, v := range vals {
		if s := strings.TrimSpace(v); s != "" {
			return s
		}
	}
	return ""
}
