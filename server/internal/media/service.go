package media

import (
	"bufio"
	"bytes"
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"log/slog"
	"net/http"
	"os"
	"os/exec"
	"path/filepath"
	"regexp"
	"strings"
	"sync"
	"time"
)

const (
	dailyRefreshInterval = 24 * time.Hour
	videoCloseTTL        = 5 * time.Minute
	viewerLeaseTTL       = 90 * time.Second
	reaperTickInterval   = 30 * time.Second
	youtubeChannelVideos = "https://www.youtube.com/@leagueoflegends/videos"
)

var validVideoID = regexp.MustCompile(`^[A-Za-z0-9_-]{6,20}$`)
var progressPctRe = regexp.MustCompile(`(\d{1,3}(?:\.\d+)?)\s*%`)

type Config struct {
	CacheDir    string
	YtdlpPath   string
	DeepSeekKey string
}

type videoDownloadState struct {
	mu           sync.Mutex
	Status       string // idle | downloading | muxing | ready | error
	Progress     float64
	Quality      string
	FileSize     int64
	ErrorMessage string
	Downloading  bool
	ClosedAt     time.Time
	Viewers      map[string]time.Time
}

type Service struct {
	cfg      Config
	http     *http.Client
	coverDir string
	videoDir string
	catPath  string

	mu      sync.RWMutex
	catalog CatalogResponse

	statesMu sync.Mutex
	states   map[string]*videoDownloadState
}

func New(cfg Config) (*Service, error) {
	if strings.TrimSpace(cfg.CacheDir) == "" {
		cfg.CacheDir = "./data/media_cache"
	}
	if strings.TrimSpace(cfg.YtdlpPath) == "" {
		cfg.YtdlpPath = "yt-dlp"
	}
	coverDir := filepath.Join(cfg.CacheDir, "covers")
	videoDir := filepath.Join(cfg.CacheDir, "videos")
	if err := os.MkdirAll(coverDir, 0o755); err != nil {
		return nil, err
	}
	if err := os.MkdirAll(videoDir, 0o755); err != nil {
		return nil, err
	}

	s := &Service{
		cfg:      cfg,
		http:     &http.Client{Timeout: 25 * time.Second},
		coverDir: coverDir,
		videoDir: videoDir,
		catPath:  filepath.Join(cfg.CacheDir, "catalog.json"),
		states:   map[string]*videoDownloadState{},
	}
	s.loadOrInitCatalog()
	return s, nil
}

// StartDaemon starts the daily catalog/cover sync job and the 5-minute video reaper.
func (s *Service) StartDaemon(ctx context.Context) {
	go func() {
		// Check immediately on startup if catalog is empty, from old date, or missing resident covers
		s.ensureDailySync(ctx)
		ticker := time.NewTicker(dailyRefreshInterval)
		defer ticker.Stop()
		for {
			select {
			case <-ctx.Done():
				return
			case <-ticker.C:
				s.RefreshDaily(ctx)
			}
		}
	}()

	go func() {
		ticker := time.NewTicker(reaperTickInterval)
		defer ticker.Stop()
		for {
			select {
			case <-ctx.Done():
				return
			case <-ticker.C:
				s.ReapExpiredVideos(time.Now())
			}
		}
	}()
}

func (s *Service) loadOrInitCatalog() {
	if raw, err := os.ReadFile(s.catPath); err == nil && len(raw) > 0 {
		var cat CatalogResponse
		if json.Unmarshal(raw, &cat) == nil && len(cat.Items) > 0 {
			s.mu.Lock()
			s.catalog = cat
			s.mu.Unlock()
			s.hydrateCachedFileStates()
			return
		}
	}

	items := make([]VideoEntry, 0, len(curatedSeeds))
	for _, sd := range curatedSeeds {
		items = append(items, VideoEntry{
			ID:          sd.ID,
			YouTubeURL:  "https://www.youtube.com/watch?v=" + sd.ID,
			TitleEn:     sd.TitleEn,
			TitleZh:     sd.TitleZh,
			Category:    sd.Category,
			CategoryZh:  CategoryLabelZh(sd.Category),
			DurationSec: sd.DurationSec,
			PublishedAt: sd.PublishedAt,
			CoverURL:    "/api/v1/media/cover/" + sd.ID,
			RemoteThumb: "https://i.ytimg.com/vi/" + sd.ID + "/maxresdefault.jpg",
			Status:      "idle",
		})
	}
	now := time.Now()
	cat := CatalogResponse{
		UpdatedAt:  now.Format(time.RFC3339),
		NextSyncAt: now.Add(dailyRefreshInterval).Format(time.RFC3339),
		Total:      len(items),
		Items:      items,
	}
	s.mu.Lock()
	s.catalog = cat
	s.mu.Unlock()
	s.persistCatalog()
	s.hydrateCachedFileStates()
}

func (s *Service) hydrateCachedFileStates() {
	entries, err := os.ReadDir(s.videoDir)
	if err != nil {
		return
	}
	for _, e := range entries {
		name := e.Name()
		if e.IsDir() || !strings.HasSuffix(name, ".mp4") || strings.Contains(name, ".part") {
			continue
		}
		vid := strings.TrimSuffix(name, ".mp4")
		if !validVideoID.MatchString(vid) {
			continue
		}
		info, err := e.Info()
		if err != nil || info.Size() <= 1024 {
			continue
		}
		st := s.getOrCreateState(vid)
		st.mu.Lock()
		st.Status = "ready"
		st.Progress = 100
		st.FileSize = info.Size()
		if st.ClosedAt.IsZero() && len(st.Viewers) == 0 {
			st.ClosedAt = info.ModTime()
		}
		st.mu.Unlock()
	}
}

func (s *Service) ensureDailySync(ctx context.Context) {
	s.mu.RLock()
	updStr := s.catalog.UpdatedAt
	count := len(s.catalog.Items)
	s.mu.RUnlock()

	needsRefresh := count == 0
	if !needsRefresh {
		if t, err := time.Parse(time.RFC3339, updStr); err != nil || time.Since(t) >= dailyRefreshInterval {
			needsRefresh = true
		}
	}
	if needsRefresh {
		s.RefreshDaily(ctx)
	} else {
		// Still ensure all covers exist permanently on server disk
		s.syncAllCovers(ctx)
	}
}

// RefreshDaily updates pure-CG catalog from @leagueoflegends once daily and ensures all covers are cached permanently on server.
func (s *Service) RefreshDaily(ctx context.Context) {
	s.mu.RLock()
	existing := make(map[string]VideoEntry, len(s.catalog.Items))
	ordered := make([]VideoEntry, len(s.catalog.Items))
	copy(ordered, s.catalog.Items)
	for _, item := range ordered {
		existing[item.ID] = item
	}
	s.mu.RUnlock()

	// Seed any curated entries not yet present
	seedOrder := make([]VideoEntry, 0, len(curatedSeeds)+16)
	seen := make(map[string]bool)

	// Query latest 60 channel uploads via yt-dlp to catch newly released CGs daily
	cmdCtx, cancel := context.WithTimeout(ctx, 45*time.Second)
	defer cancel()
	cmd := exec.CommandContext(cmdCtx, s.cfg.YtdlpPath,
		"--no-cache-dir", "--flat-playlist", "-J", "--playlist-end", "60", youtubeChannelVideos)
	cmd.Env = append(os.Environ(),
		"HOME="+s.videoDir,
		"XDG_CACHE_HOME="+s.videoDir,
		"PATH=/usr/local/bin:/usr/bin:/bin",
	)
	if out, err := cmd.Output(); err == nil {
		var pl struct {
			Entries []struct {
				ID       string  `json:"id"`
				Title    string  `json:"title"`
				Duration float64 `json:"duration"`
			} `json:"entries"`
		}
		if json.Unmarshal(out, &pl) == nil {
			for _, ent := range pl.Entries {
				if !validVideoID.MatchString(ent.ID) {
					continue
				}
				if _, isSeed := existing[ent.ID]; isSeed || isCuratedSeedID(ent.ID) {
					continue
				}
				dur := int(ent.Duration)
				if !IsPureLolCGTitle(ent.Title, dur) {
					continue
				}
				zhTitle := s.translateCGTitle(ctx, ent.Title)
				catKey, catZh := classifyCGCategory(ent.Title)
				seen[ent.ID] = true
				seedOrder = append(seedOrder, VideoEntry{
					ID:          ent.ID,
					YouTubeURL:  "https://www.youtube.com/watch?v=" + ent.ID,
					TitleEn:     ent.Title,
					TitleZh:     zhTitle,
					Category:    catKey,
					CategoryZh:  catZh,
					DurationSec: dur,
					PublishedAt: time.Now().Format("2006-01"),
					CoverURL:    "/api/v1/media/cover/" + ent.ID,
					RemoteThumb: "https://i.ytimg.com/vi/" + ent.ID + "/maxresdefault.jpg",
					Status:      "idle",
				})
			}
		}
	} else {
		slog.Warn("media daily yt-dlp scan skipped", "error", err)
	}

	for _, sd := range curatedSeeds {
		if seen[sd.ID] {
			continue
		}
		seen[sd.ID] = true
		entry := VideoEntry{
			ID:          sd.ID,
			YouTubeURL:  "https://www.youtube.com/watch?v=" + sd.ID,
			TitleEn:     sd.TitleEn,
			TitleZh:     sd.TitleZh,
			Category:    sd.Category,
			CategoryZh:  CategoryLabelZh(sd.Category),
			DurationSec: sd.DurationSec,
			PublishedAt: sd.PublishedAt,
			CoverURL:    "/api/v1/media/cover/" + sd.ID,
			RemoteThumb: "https://i.ytimg.com/vi/" + sd.ID + "/maxresdefault.jpg",
			Status:      "idle",
		}
		if prev, ok := existing[sd.ID]; ok && prev.MaxQuality != "" {
			entry.MaxQuality = prev.MaxQuality
		}
		seedOrder = append(seedOrder, entry)
	}

	// Preserve any previously discovered new entries that remain valid
	for _, old := range ordered {
		if !seen[old.ID] && IsPureLolCGTitle(old.TitleEn, old.DurationSec) {
			seen[old.ID] = true
			seedOrder = append(seedOrder, old)
		}
	}

	now := time.Now()
	s.mu.Lock()
	s.catalog = CatalogResponse{
		UpdatedAt:  now.Format(time.RFC3339),
		NextSyncAt: now.Add(dailyRefreshInterval).Format(time.RFC3339),
		Total:      len(seedOrder),
		Items:      seedOrder,
	}
	s.mu.Unlock()
	s.persistCatalog()
	s.syncAllCovers(ctx)
}

func isCuratedSeedID(id string) bool {
	for _, s := range curatedSeeds {
		if s.ID == id {
			return true
		}
	}
	return false
}

// IsPureLolCGTitle verifies candidate titles strictly match pure LoL CG videos
// with zero real actors, zero in-game gameplay/spotlights, and zero static theme/login loops.
func IsPureLolCGTitle(title string, durSec int) bool {
	if durSec > 0 && (durSec < 25 || durSec > 900) {
		return false
	}
	tl := strings.ToLower(strings.TrimSpace(title))
	if tl == "" {
		return false
	}
	reject := []string{
		"login screen", "champion theme", "orchestral theme", "skin theme", "official theme",
		"spotlight", "gameplay", "abilities", "ability", "dev update", "/dev", "dev doodles",
		"behind the scenes", "behind the music", "making of", "bloopers", "aftershow",
		"show open", "opening ceremony", "choreography", "official audio", "visualizer",
		"lyric video", "acoustic", "remix", "sessions:", "audio drama", "comic",
		"skins trailer", "skin trailer", "exalted skin", "vlog", "reaction", "live ",
		"esports", "mic check", "teamfight tactics", "wild rift", "2xko", "legends of runeterra",
		"hall of legends", "council archives", "bridging the rift", "patch ", "rundown",
		"looking back", "how well do you", "ft. jackson", "lil nas x", "doublelift", "gordon hayward",
	}
	for _, bad := range reject {
		if strings.Contains(tl, bad) {
			return false
		}
	}
	accept := []string{
		"cinematic", "tales of runeterra", "animated", "origins", "official music video",
		"worlds ", "season ", "cg", "动画",
	}
	for _, good := range accept {
		if strings.Contains(tl, good) {
			return true
		}
	}
	return false
}

func classifyCGCategory(title string) (string, string) {
	tl := strings.ToLower(title)
	switch {
	case strings.Contains(tl, "arcane") || strings.Contains(tl, "双城"):
		return CatArcaneCG, "双城之战"
	case strings.Contains(tl, "music video") || strings.Contains(tl, "anthem") || strings.Contains(tl, "k/da") || strings.Contains(tl, "pentakill") || strings.Contains(tl, "heartsteel") || strings.Contains(tl, "true damage"):
		return CatMusicCG, "音乐动画"
	case strings.Contains(tl, "tales of runeterra"):
		return CatLoreCG, "符文之地"
	case strings.Contains(tl, "champion"):
		return CatHeroCG, "英雄 CG"
	default:
		return CatSeasonCG, "赛季 CG"
	}
}

func (s *Service) translateCGTitle(ctx context.Context, enTitle string) string {
	key := strings.TrimSpace(s.cfg.DeepSeekKey)
	if key == "" {
		return enTitle
	}
	reqBody, _ := json.Marshal(map[string]any{
		"model": "deepseek-chat",
		"messages": []map[string]string{
			{"role": "system", "content": "将英雄联盟官方 YouTube 视频英文标题准确翻译为官方风格简体中文标题，只输出翻译后的中文标题，不要加引号或多余说明。"},
			{"role": "user", "content": enTitle},
		},
		"temperature": 0.1,
	})
	c, cancel := context.WithTimeout(ctx, 12*time.Second)
	defer cancel()
	req, err := http.NewRequestWithContext(c, http.MethodPost, "https://api.deepseek.com/chat/completions", bytes.NewReader(reqBody))
	if err != nil {
		return enTitle
	}
	req.Header.Set("Authorization", "Bearer "+key)
	req.Header.Set("Content-Type", "application/json")
	resp, err := s.http.Do(req)
	if err != nil {
		return enTitle
	}
	defer resp.Body.Close()
	if resp.StatusCode != 200 {
		return enTitle
	}
	var out struct {
		Choices []struct {
			Message struct {
				Content string `json:"content"`
			} `json:"message"`
		} `json:"choices"`
	}
	if json.NewDecoder(resp.Body).Decode(&out) == nil && len(out.Choices) > 0 {
		if s := strings.TrimSpace(out.Choices[0].Message.Content); s != "" {
			return s
		}
	}
	return enTitle
}

func (s *Service) persistCatalog() {
	s.mu.RLock()
	raw, err := json.MarshalIndent(s.catalog, "", "  ")
	s.mu.RUnlock()
	if err != nil {
		return
	}
	tmp := s.catPath + ".tmp"
	if os.WriteFile(tmp, raw, 0o644) == nil {
		_ = os.Rename(tmp, s.catPath)
	}
}

func (s *Service) syncAllCovers(ctx context.Context) {
	s.mu.RLock()
	items := append([]VideoEntry(nil), s.catalog.Items...)
	s.mu.RUnlock()

	sem := make(chan struct{}, 6)
	var wg sync.WaitGroup
	for _, it := range items {
		if ctx.Err() != nil {
			break
		}
		dst := s.coverFilePath(it.ID)
		if info, err := os.Stat(dst); err == nil && info.Size() > 1024 {
			continue
		}
		wg.Add(1)
		sem <- struct{}{}
		go func(id string) {
			defer wg.Done()
			defer func() { <-sem }()
			_ = s.EnsureCoverCached(ctx, id)
		}(it.ID)
	}
	wg.Wait()
}

func (s *Service) coverFilePath(id string) string {
	return filepath.Join(s.coverDir, id+".jpg")
}

func (s *Service) videoFilePath(id string) string {
	return filepath.Join(s.videoDir, id+".mp4")
}

// EnsureCoverCached downloads and permanently persists a video's cover thumbnail on server disk.
func (s *Service) EnsureCoverCached(ctx context.Context, id string) error {
	if !validVideoID.MatchString(id) {
		return errors.New("invalid id")
	}
	dst := s.coverFilePath(id)
	if info, err := os.Stat(dst); err == nil && info.Size() > 1024 {
		return nil
	}
	candidates := []string{
		fmt.Sprintf("https://i.ytimg.com/vi/%s/maxresdefault.jpg", id),
		fmt.Sprintf("https://i.ytimg.com/vi/%s/sddefault.jpg", id),
		fmt.Sprintf("https://i.ytimg.com/vi/%s/hqdefault.jpg", id),
	}
	for _, u := range candidates {
		req, err := http.NewRequestWithContext(ctx, http.MethodGet, u, nil)
		if err != nil {
			continue
		}
		resp, err := s.http.Do(req)
		if err != nil {
			continue
		}
		if resp.StatusCode != 200 {
			_ = resp.Body.Close()
			continue
		}
		data, err := io.ReadAll(io.LimitReader(resp.Body, 8<<20))
		_ = resp.Body.Close()
		if err != nil || len(data) < 2048 {
			continue
		}
		tmp := dst + ".tmp"
		if os.WriteFile(tmp, data, 0o644) == nil && os.Rename(tmp, dst) == nil {
			return nil
		}
	}
	return errors.New("cover unavailable")
}

func (s *Service) ServeCover(w http.ResponseWriter, r *http.Request, id string) {
	if !validVideoID.MatchString(id) {
		http.NotFound(w, r)
		return
	}
	path := s.coverFilePath(id)
	if info, err := os.Stat(path); err != nil || info.Size() <= 1024 {
		if err := s.EnsureCoverCached(r.Context(), id); err != nil {
			http.NotFound(w, r)
			return
		}
	}
	data, err := os.ReadFile(path)
	if err != nil {
		http.NotFound(w, r)
		return
	}
	w.Header().Set("Content-Type", "image/jpeg")
	w.Header().Set("Cache-Control", "public, max-age=604800")
	_, _ = w.Write(data)
}

func (s *Service) GetCatalog() CatalogResponse {
	s.mu.RLock()
	cat := s.catalog
	items := make([]VideoEntry, len(s.catalog.Items))
	copy(items, s.catalog.Items)
	s.mu.RUnlock()

	for i := range items {
		st := s.getExistingState(items[i].ID)
		if st != nil {
			st.mu.Lock()
			items[i].Status = st.Status
			items[i].Progress = st.Progress
			items[i].FileSize = st.FileSize
			if st.Quality != "" {
				items[i].MaxQuality = st.Quality
			}
			items[i].ErrorMessage = st.ErrorMessage
			items[i].ActiveViewers = len(st.Viewers)
			st.mu.Unlock()
		}
	}
	cat.Items = items
	return cat
}

func (s *Service) findEntry(id string) (VideoEntry, bool) {
	s.mu.RLock()
	defer s.mu.RUnlock()
	for _, it := range s.catalog.Items {
		if it.ID == id {
			return it, true
		}
	}
	return VideoEntry{}, false
}

func (s *Service) getOrCreateState(id string) *videoDownloadState {
	s.statesMu.Lock()
	defer s.statesMu.Unlock()
	st := s.states[id]
	if st == nil {
		st = &videoDownloadState{Status: "idle", Viewers: map[string]time.Time{}}
		s.states[id] = st
	}
	return st
}

func (s *Service) getExistingState(id string) *videoDownloadState {
	s.statesMu.Lock()
	defer s.statesMu.Unlock()
	return s.states[id]
}

// PrepareVideo starts highest-quality download onto server if not cached, registers viewer, and clears pending expiry.
func (s *Service) PrepareVideo(id, clientID string) (PrepareResponse, error) {
	if !validVideoID.MatchString(id) {
		return PrepareResponse{}, errors.New("无效视频标识")
	}
	entry, ok := s.findEntry(id)
	if !ok {
		return PrepareResponse{}, errors.New("未在官网纯 CG 目录中检索到该视频")
	}
	if strings.TrimSpace(clientID) == "" {
		clientID = "default-viewer"
	}

	st := s.getOrCreateState(id)
	mp4Path := s.videoFilePath(id)

	st.mu.Lock()
	st.Viewers[clientID] = time.Now()
	st.ClosedAt = time.Time{}

	if info, err := os.Stat(mp4Path); err == nil && info.Size() > 4096 {
		st.Status = "ready"
		st.Progress = 100
		st.FileSize = info.Size()
		st.Downloading = false
		resp := PrepareResponse{
			ID:            id,
			Status:        "ready",
			Progress:      100,
			Quality:       st.Quality,
			StreamURL:     "/api/v1/media/videos/" + id + "/stream",
			FileSize:      st.FileSize,
			ActiveViewers: len(st.Viewers),
		}
		st.mu.Unlock()
		return resp, nil
	}

	if !st.Downloading {
		st.Downloading = true
		st.Status = "downloading"
		st.Progress = 1
		st.ErrorMessage = ""
		go s.downloadHighestQuality(id, entry.YouTubeURL, st)
	}
	resp := PrepareResponse{
		ID:            id,
		Status:        st.Status,
		Progress:      st.Progress,
		Quality:       st.Quality,
		ActiveViewers: len(st.Viewers),
		Message:       st.ErrorMessage,
	}
	st.mu.Unlock()
	return resp, nil
}

func (s *Service) GetPrepareStatus(id string) (PrepareResponse, error) {
	if !validVideoID.MatchString(id) {
		return PrepareResponse{}, errors.New("无效视频标识")
	}
	st := s.getOrCreateState(id)
	mp4Path := s.videoFilePath(id)

	st.mu.Lock()
	defer st.mu.Unlock()
	if info, err := os.Stat(mp4Path); err == nil && info.Size() > 4096 && !st.Downloading {
		st.Status = "ready"
		st.Progress = 100
		st.FileSize = info.Size()
	}
	resp := PrepareResponse{
		ID:            id,
		Status:        st.Status,
		Progress:      st.Progress,
		Quality:       st.Quality,
		FileSize:      st.FileSize,
		ActiveViewers: len(st.Viewers),
		Message:       st.ErrorMessage,
	}
	if st.Status == "ready" {
		resp.StreamURL = "/api/v1/media/videos/" + id + "/stream"
	}
	return resp, nil
}

func (s *Service) downloadHighestQuality(id, ytURL string, st *videoDownloadState) {
	finalPath := s.videoFilePath(id)
	outTmpl := filepath.Join(s.videoDir, id+".part.%(ext)s")

	// Clean stale part files before downloading
	if matches, err := filepath.Glob(filepath.Join(s.videoDir, id+".part*")); err == nil {
		for _, m := range matches {
			_ = os.Remove(m)
		}
	}

	ctx, cancel := context.WithTimeout(context.Background(), 12*time.Minute)
	defer cancel()

	// Highest available video+audio merged to browser/WebView2 friendly MP4 (+faststart)
	args := []string{
		"--no-playlist",
		"--no-cache-dir",
		"-f", "bv*+ba/b",
		"--merge-output-format", "mp4",
		"--postprocessor-args", "ffmpeg:-c:v copy -c:a aac -b:a 192k -movflags +faststart",
		"--newline",
		"-o", outTmpl,
		ytURL,
	}
	cmd := exec.CommandContext(ctx, s.cfg.YtdlpPath, args...)
	cmd.Env = append(os.Environ(),
		"HOME="+s.videoDir,
		"XDG_CACHE_HOME="+s.videoDir,
		"PATH=/usr/local/bin:/usr/bin:/bin",
	)
	stdout, _ := cmd.StdoutPipe()
	var errBuf bytes.Buffer
	cmd.Stderr = &errBuf

	if err := cmd.Start(); err != nil {
		st.mu.Lock()
		st.Downloading = false
		st.Status = "error"
		st.ErrorMessage = "启动下载器失败: " + err.Error()
		st.mu.Unlock()
		return
	}

	if stdout != nil {
		sc := bufio.NewScanner(stdout)
		for sc.Scan() {
			line := sc.Text()
			if strings.Contains(line, "[Merger]") || strings.Contains(line, "[Fixup") || strings.Contains(line, "ffmpeg") {
				st.mu.Lock()
				st.Status = "muxing"
				if st.Progress < 96 {
					st.Progress = 96
				}
				st.mu.Unlock()
				continue
			}
			if m := progressPctRe.FindStringSubmatch(line); len(m) == 2 {
				var pct float64
				if _, err := fmt.Sscanf(m[1], "%f", &pct); err == nil {
					if pct > 95 {
						pct = 95
					}
					st.mu.Lock()
					st.Progress = pct
					st.mu.Unlock()
				}
			}
		}
	}

	err := cmd.Wait()
	partMP4 := filepath.Join(s.videoDir, id+".part.mp4")
	info, statErr := os.Stat(partMP4)
	if err != nil || statErr != nil || info.Size() <= 4096 {
		msg := strings.TrimSpace(errBuf.String())
		if len(msg) > 220 {
			msg = msg[len(msg)-220:]
		}
		if msg == "" && err != nil {
			msg = err.Error()
		}
		st.mu.Lock()
		st.Downloading = false
		st.Status = "error"
		st.ErrorMessage = "视频缓存失败: " + msg
		st.mu.Unlock()
		_ = os.Remove(partMP4)
		return
	}

	_ = os.Rename(partMP4, finalPath)
	// Probe actual downloaded height for display badge (e.g. 2160p 4K / 1080p HD)
	quality := probeVideoQuality(finalPath)
	finInfo, _ := os.Stat(finalPath)

	st.mu.Lock()
	st.Downloading = false
	st.Status = "ready"
	st.Progress = 100
	st.Quality = quality
	if finInfo != nil {
		st.FileSize = finInfo.Size()
	}
	if len(st.Viewers) == 0 && st.ClosedAt.IsZero() {
		st.ClosedAt = time.Now()
	}
	st.mu.Unlock()
}

func probeVideoQuality(mp4Path string) string {
	out, err := exec.Command("ffprobe", "-v", "error", "-select_streams", "v:0",
		"-show_entries", "stream=height", "-of", "csv=p=0", mp4Path).Output()
	if err != nil {
		return "最高画质"
	}
	var h int
	if _, err := fmt.Sscanf(strings.TrimSpace(string(out)), "%d", &h); err == nil && h > 0 {
		if h >= 2160 {
			return "4K 2160p"
		}
		if h >= 1440 {
			return "2K 1440p"
		}
		return fmt.Sprintf("%dp", h)
	}
	return "最高画质"
}

func (s *Service) StreamVideo(w http.ResponseWriter, r *http.Request, id string) {
	if !validVideoID.MatchString(id) {
		http.NotFound(w, r)
		return
	}
	mp4Path := s.videoFilePath(id)
	f, err := os.Open(mp4Path)
	if err != nil {
		http.NotFound(w, r)
		return
	}
	defer f.Close()

	info, err := f.Stat()
	if err != nil {
		http.NotFound(w, r)
		return
	}
	// Refresh temporary viewer activity while browser/player is streaming range chunks
	s.TouchSession(id, r.URL.Query().Get("client_id"))

	w.Header().Set("Content-Type", "video/mp4")
	w.Header().Set("Access-Control-Allow-Origin", "*")
	w.Header().Set("Cache-Control", "no-store")
	http.ServeContent(w, r, id+".mp4", info.ModTime(), f)
}

func (s *Service) TouchSession(id, clientID string) {
	if !validVideoID.MatchString(id) {
		return
	}
	if strings.TrimSpace(clientID) == "" {
		clientID = "default-viewer"
	}
	st := s.getOrCreateState(id)
	st.mu.Lock()
	st.Viewers[clientID] = time.Now()
	st.ClosedAt = time.Time{}
	st.mu.Unlock()
}

func (s *Service) CloseSession(id, clientID string) {
	if !validVideoID.MatchString(id) {
		return
	}
	if strings.TrimSpace(clientID) == "" {
		clientID = "default-viewer"
	}
	st := s.getExistingState(id)
	if st == nil {
		return
	}
	st.mu.Lock()
	delete(st.Viewers, clientID)
	if len(st.Viewers) == 0 && st.ClosedAt.IsZero() {
		st.ClosedAt = time.Now()
	}
	st.mu.Unlock()
}

// ReapExpiredVideos deletes cached MP4 video files >5 minutes after the user closed the player UI.
// Catalog metadata & covers remain permanently cached on server disk.
func (s *Service) ReapExpiredVideos(now time.Time) int {
	removed := 0
	s.statesMu.Lock()
	ids := make([]string, 0, len(s.states))
	for k := range s.states {
		ids = append(ids, k)
	}
	s.statesMu.Unlock()

	for _, id := range ids {
		st := s.getExistingState(id)
		if st == nil {
			continue
		}
		st.mu.Lock()
		// Expire dead viewer heartbeats cleanly so crashed clients still trigger the 5-minute countdown
		for cid, lastSeen := range st.Viewers {
			if now.Sub(lastSeen) >= viewerLeaseTTL {
				delete(st.Viewers, cid)
				if len(st.Viewers) == 0 && st.ClosedAt.IsZero() {
					st.ClosedAt = lastSeen.Add(viewerLeaseTTL)
				}
			}
		}
		shouldDelete := !st.Downloading && len(st.Viewers) == 0 && !st.ClosedAt.IsZero() && now.Sub(st.ClosedAt) >= videoCloseTTL
		if shouldDelete {
			mp4Path := s.videoFilePath(id)
			if err := os.Remove(mp4Path); err == nil {
				removed++
				slog.Info("reaped expired media cache after 5m idle", "video_id", id)
			}
			st.Status = "idle"
			st.Progress = 0
			st.FileSize = 0
			st.ClosedAt = time.Time{}
		}
		st.mu.Unlock()
	}
	return removed
}
