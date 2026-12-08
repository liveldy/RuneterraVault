package server

import (
	"crypto/sha256"
	"crypto/subtle"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"log/slog"
	"net"
	"net/http"
	"os"
	"path/filepath"
	"regexp"
	"strconv"
	"strings"
	"sync"
	"sync/atomic"
	"time"

	"runeterravault/internal/esports"
	"runeterravault/internal/hashes"
	"runeterravault/internal/holos"
	"runeterravault/internal/media"
	"runeterravault/internal/meta"
	"runeterravault/internal/storage"
	"runeterravault/internal/tools"
)

const AppVersion = "1.0.1"

var validID = regexp.MustCompile(`^[a-zA-Z0-9._-]{1,120}$`)

type Config struct {
	Listen          string
	Port            int
	DataDir         string
	ReleaseDir      string
	HashDir         string
	CallbackURL     string
	Holos           holos.Client
	HolosAdminSubs  string
	HolosAdminUsers string
	EsportsUser     string
	EsportsPass     string
	EsportsAPIURL   string
	DataDragonURL   string
	OpggAPIBase     string
	OpggMCPURL      string
	DeepSeekKey     string
	YtdlpPath       string
}

type Connection struct {
	SyncToken     string `json:"sync_token"`
	CallbackToken string `json:"callback_token"`
}

type Release struct {
	Version        string `json:"version"`
	Notes          string `json:"notes"`
	Windows        string `json:"windows"`
	WindowsSHA256  string `json:"windowsSha256"`
	Portable       string `json:"portable,omitempty"`
	PortableSHA256 string `json:"portableSha256,omitempty"`
	Android        string `json:"android,omitempty"`
	AndroidSHA256  string `json:"androidSha256,omitempty"`
	Source         string `json:"source,omitempty"`
	SourceSHA256   string `json:"sourceSha256,omitempty"`
	Web            string `json:"web,omitempty"`
	ClientID       string `json:"clientId"`
	HolosOrigin    string `json:"holosOrigin"`
	Maintenance    string `json:"maintenance"`
	PublishedAt    string `json:"publishedAt,omitempty"`
}

type ModuleDescriptor struct {
	ID          string `json:"id"`
	Name        string `json:"name"`
	EnglishName string `json:"englishName"`
	Version     string `json:"version"`
	Status      string `json:"status"`
	Description string `json:"description"`
}

type rateLimit struct {
	window time.Time
	count  int
}

type Server struct {
	Config          Config
	Store           *storage.Store
	Hashes          *hashes.Mirror
	Esports         *esports.Service
	Meta            *meta.Service
	Media           *media.Service
	Tools           *tools.Service
	Handler         http.Handler
	Restart         chan struct{}
	StartedAt       time.Time
	holosAdminSubs  []string
	holosAdminUsers []string
	maintenance     atomic.Value
	connectionMu    sync.RWMutex
	connection      Connection
	mu              sync.Mutex
	limits          map[string]*rateLimit
	sessions        map[string]time.Time
}

func New(c Config) (*Server, error) {
	if c.Port <= 0 {
		c.Port = 4015
	}
	if c.Listen == "" {
		c.Listen = fmt.Sprintf("0.0.0.0:%d", c.Port)
	}
	st, err := storage.Open(c.DataDir)
	if err != nil {
		return nil, err
	}
	hashDir := c.HashDir
	if hashDir == "" {
		hashDir = filepath.Join(c.DataDir, "hashes")
	}
	mirror, err := hashes.NewMirror(hashDir)
	if err != nil {
		_ = st.Close()
		return nil, err
	}
	esportsSvc, err := esports.New(esports.Config{
		LeaguepediaAPIURL: c.EsportsAPIURL,
		DataDragonBaseURL: c.DataDragonURL,
		Username:          c.EsportsUser,
		Password:          c.EsportsPass,
		CacheDir:          filepath.Join(c.DataDir, "esports_cache"),
	})
	if err != nil {
		_ = st.Close()
		return nil, err
	}
	metaSvc, err := meta.New(meta.Config{
		DataDragonBaseURL: c.DataDragonURL,
		OpggAPIBaseURL:    c.OpggAPIBase,
		OpggMCPURL:        c.OpggMCPURL,
		CacheDir:          filepath.Join(c.DataDir, "meta_cache"),
	})
	if err != nil {
		_ = st.Close()
		return nil, err
	}
	mediaSvc, err := media.New(media.Config{
		CacheDir:    filepath.Join(c.DataDir, "media_cache"),
		YtdlpPath:   c.YtdlpPath,
		DeepSeekKey: c.DeepSeekKey,
	})
	if err != nil {
		_ = st.Close()
		return nil, err
	}
	toolsSvc, err := tools.New(tools.Config{
		CacheDir: filepath.Join(c.DataDir, "tools_cache"),
	})
	if err != nil {
		_ = st.Close()
		return nil, err
	}

	s := &Server{
		Config:          c,
		Store:           st,
		Hashes:          mirror,
		Esports:         esportsSvc,
		Meta:            metaSvc,
		Media:           mediaSvc,
		Tools:           toolsSvc,
		Restart:         make(chan struct{}, 1),
		StartedAt:       time.Now(),
		holosAdminSubs:  splitCSV(c.HolosAdminSubs),
		holosAdminUsers: splitCSV(c.HolosAdminUsers),
		limits:          map[string]*rateLimit{},
		sessions:        map[string]time.Time{},
	}

	_ = st.SeedDefaultQuotesIfNeeded(toolsSvc.DefaultChampionQuotes())
	var notice string
	_ = st.ReadSetting("maintenance", &notice)
	s.maintenance.Store(notice)
	_ = st.ReadSetting("holos", &s.connection)

	mux := http.NewServeMux()
	// Core health, version, modules, and release distribution
	mux.HandleFunc("GET /api/health", s.handleHealth)
	mux.HandleFunc("GET /api/v1/version", s.handleVersion)
	mux.HandleFunc("GET /api/v1/modules", s.handleModules)
	mux.HandleFunc("GET /api/v1/releases/{file}", s.handleDownload)
	mux.HandleFunc("GET /releases/{file}", s.handleDownload)

	// CommunityDragon hash mirror
	mux.HandleFunc("GET /api/v1/lol/hashes/manifest", s.handleHashManifest)
	mux.HandleFunc("GET /api/v1/lol/hashes/{name}", s.handleHashFile)

	// Public & authenticated transcripts and extraction presets
	mux.HandleFunc("GET /api/v1/transcripts/public", s.handlePublicTranscripts)
	mux.HandleFunc("GET /api/v1/transcripts", s.auth(s.handleListTranscripts))
	mux.HandleFunc("PUT /api/v1/transcripts/{id}", s.auth(s.handlePutTranscript))
	mux.HandleFunc("DELETE /api/v1/transcripts/{id}", s.auth(s.handleDeleteTranscript))

	// Authenticated per-account voice notes
	mux.HandleFunc("GET /api/v1/lol/notes", s.auth(s.handleListVoiceNotes))
	mux.HandleFunc("PUT /api/v1/lol/notes", s.auth(s.handlePutVoiceNotes))
	mux.HandleFunc("DELETE /api/v1/lol/notes/{id}", s.auth(s.handleDeleteVoiceNote))

	mux.HandleFunc("GET /api/v1/presets", s.auth(s.handleListPresets))
	mux.HandleFunc("PUT /api/v1/presets/{id}", s.auth(s.handlePutPreset))
	mux.HandleFunc("DELETE /api/v1/presets/{id}", s.auth(s.handleDeletePreset))

	// League of Legends Meta Analytics (Multi-region win/pick/ban, builds, runes, skills, matchups & summoner lookup)
	mux.HandleFunc("GET /api/v1/meta/bootstrap", s.handleMetaBootstrap)
	mux.HandleFunc("GET /api/v1/meta/tierlist", s.handleMetaTierList)
	mux.HandleFunc("GET /api/v1/meta/champion", s.handleMetaChampion)
	mux.HandleFunc("GET /api/v1/meta/leaderboard", s.handleMetaLeaderboard)
	mux.HandleFunc("GET /api/v1/meta/summoner", s.handleMetaSummoner)
	mux.HandleFunc("GET /api/v1/meta/match", s.handleMetaMatchDetail)
	mux.HandleFunc("GET /api/v1/meta/augments", s.handleMetaAugments)
	mux.HandleFunc("GET /api/v1/meta/pro-accounts", s.handleMetaProAccounts)
	mux.HandleFunc("GET /api/v1/meta/tft/bootstrap", s.handleMetaTFTBootstrap)
	mux.HandleFunc("GET /api/v1/meta/img", s.Meta.ServeImageProxy)

	// League of Legends & TFT Esports (Worlds, MSI, Clubs, Pro Players & TFT International)
	mux.HandleFunc("GET /api/v1/esports/overview", s.handleEsportsOverview)
	mux.HandleFunc("GET /api/v1/esports/tournament", s.handleEsportsTournament)
	mux.HandleFunc("GET /api/v1/esports/players", s.handleEsportsPlayers)
	mux.HandleFunc("GET /api/v1/esports/player", s.handleEsportsPlayer)
	mux.HandleFunc("GET /api/v1/esports/teams", s.handleEsportsTeams)
	mux.HandleFunc("GET /api/v1/esports/team", s.handleEsportsTeamDetail)
	mux.HandleFunc("GET /api/v1/esports/tft/overview", s.handleEsportsTftOverview)
	mux.HandleFunc("GET /api/v1/esports/tft/tournament", s.handleEsportsTftTournament)

	// Esports static assets & proxy
	mux.HandleFunc("GET /api/v1/esports/file", s.Esports.ServeFileProxy)
	mux.HandleFunc("GET /api/v1/esports/img", s.Esports.ServeImageProxy)

	// Official LoL CG Theater (Daily catalog/cover cache + Highest-quality streaming & 5m reaper)
	mux.HandleFunc("GET /api/v1/media/videos", s.handleMediaVideos)
	mux.HandleFunc("GET /api/v1/media/cover/{id}", s.handleMediaCover)
	mux.HandleFunc("POST /api/v1/media/videos/{id}/prepare", s.handleMediaPrepare)
	mux.HandleFunc("GET /api/v1/media/videos/{id}/status", s.handleMediaStatus)
	mux.HandleFunc("GET /api/v1/media/videos/{id}/stream", s.handleMediaStream)
	mux.HandleFunc("POST /api/v1/media/videos/{id}/heartbeat", s.handleMediaHeartbeat)
	mux.HandleFunc("POST /api/v1/media/videos/{id}/close", s.handleMediaClose)

	// Vault Tools (S19 Mixer, Match Scout, Champion Quotes + Holos Admin Edit, Khada Pets)
	mux.HandleFunc("GET /api/v1/auth/me", s.auth(s.handleAuthMe))
	mux.HandleFunc("GET /api/v1/tools/list", s.handleToolsList)
	mux.HandleFunc("GET /api/v1/tools/mixer/catalog", s.handleToolsMixerCatalog)
	mux.HandleFunc("GET /api/v1/tools/mixer/stem", s.Tools.ServeStemAudio)
	mux.HandleFunc("GET /api/v1/tools/img", s.Tools.ServeImageProxy)
	mux.HandleFunc("GET /api/v1/tools/scouting/rules", s.handleToolsScoutingRules)
	mux.HandleFunc("GET /api/v1/tools/quotes", s.handleToolsQuotesList)
	mux.HandleFunc("POST /api/v1/tools/quotes", s.authAdmin(s.handleToolsQuotesCreate))
	mux.HandleFunc("PUT /api/v1/tools/quotes/{id}", s.authAdmin(s.handleToolsQuotesUpdate))
	mux.HandleFunc("DELETE /api/v1/tools/quotes/{id}", s.authAdmin(s.handleToolsQuotesDelete))
	mux.HandleFunc("GET /api/v1/tools/quotes/audio", s.Tools.ServeQuoteAudio)
	mux.HandleFunc("GET /api/v1/tools/pets/catalog", s.handleToolsPetsCatalog)
	mux.HandleFunc("GET /api/v1/tools/pets/icon/{id}", s.Tools.ServePetIcon)
	mux.HandleFunc("GET /api/v1/tools/pets/model/{alias}/{id}", s.Tools.ServePetModel)

	// Holos monitoring reverse actions
	mux.HandleFunc("POST /api/holos/actions", s.handleHolosActions)

	// Return JSON 404 for unknown /api routes instead of falling through to portal static files
	mux.HandleFunc("/api/", func(w http.ResponseWriter, r *http.Request) {
		failJSON(w, http.StatusNotFound, "接口不存在")
	})

	// Portal site mounted on / and /portal
	portalHandler := newPortalHandler(s)
	mux.Handle("/", portalHandler)

	s.Handler = s.middleware(mux)
	return s, nil
}

func (s *Server) Close() error {
	return s.Store.Close()
}

func writeJSON(w http.ResponseWriter, status int, v any) {
	w.Header().Set("Content-Type", "application/json; charset=utf-8")
	w.WriteHeader(status)
	_ = json.NewEncoder(w).Encode(v)
}

func failJSON(w http.ResponseWriter, status int, msg string) {
	writeJSON(w, status, map[string]any{"ok": false, "message": msg})
}

func (s *Server) middleware(next http.Handler) http.Handler {
	return http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		w.Header().Set("X-Content-Type-Options", "nosniff")
		w.Header().Set("X-Frame-Options", "SAMEORIGIN")
		w.Header().Set("Referrer-Policy", "strict-origin-when-cross-origin")
		w.Header().Set("Access-Control-Allow-Origin", "*")
		w.Header().Set("Access-Control-Allow-Methods", "GET, POST, PUT, PATCH, DELETE, OPTIONS")
		w.Header().Set("Access-Control-Allow-Headers", "Authorization, Content-Type, Accept")
		if r.Method == http.MethodOptions {
			w.WriteHeader(http.StatusNoContent)
			return
		}
		if strings.HasPrefix(r.URL.Path, "/api/") {
			w.Header().Set("Cache-Control", "no-store")
		}

		defer func() {
			if v := recover(); v != nil {
				slog.Error("panic recovered", "path", r.URL.Path, "panic", v)
				failJSON(w, http.StatusInternalServerError, "服务暂时不可用")
			}
		}()

		ip := clientIP(r)
		if !s.allowIP(ip, r.URL.Path, r.Method) {
			w.Header().Set("Retry-After", "60")
			failJSON(w, http.StatusTooManyRequests, "请求过于频繁，请稍后重试")
			return
		}

		maxBody := int64(2 << 20)
		if strings.HasPrefix(r.URL.Path, "/api/v1/transcripts") || strings.HasPrefix(r.URL.Path, "/api/v1/lol/notes") {
			maxBody = 8 << 20
		}
		r.Body = http.MaxBytesReader(w, r.Body, maxBody)
		next.ServeHTTP(w, r)
	})
}

func clientIP(r *http.Request) string {
	host, _, err := net.SplitHostPort(r.RemoteAddr)
	if err != nil {
		host = r.RemoteAddr
	}
	if peer := net.ParseIP(host); peer != nil && peer.IsLoopback() {
		if realIP := net.ParseIP(strings.TrimSpace(r.Header.Get("X-Real-IP"))); realIP != nil {
			return realIP.String()
		}
	}
	return host
}

func (s *Server) allowIP(ip, urlPath, method string) bool {
	bucketPrefix := "write:"
	maxPerMin := 150
	if method == http.MethodGet || method == http.MethodHead {
		if urlPath == "/api/v1/meta/img" ||
			urlPath == "/api/v1/esports/img" ||
			urlPath == "/api/v1/tools/img" ||
			urlPath == "/api/v1/tools/mixer/stem" ||
			urlPath == "/api/v1/tools/quotes/audio" ||
			strings.HasPrefix(urlPath, "/api/v1/tools/pets/") ||
			strings.HasPrefix(urlPath, "/api/v1/media/") ||
			strings.HasPrefix(urlPath, "/api/v1/releases/") ||
			strings.HasPrefix(urlPath, "/portal") {
			bucketPrefix = "img:"
			maxPerMin = 4500
		} else {
			bucketPrefix = "read:"
			maxPerMin = 900
		}
	}
	key := bucketPrefix + ip

	s.mu.Lock()
	defer s.mu.Unlock()
	now := time.Now()
	if len(s.limits) > 10000 {
		for k, v := range s.limits {
			if now.Sub(v.window) > time.Minute {
				delete(s.limits, k)
			}
		}
	}
	entry := s.limits[key]
	if entry == nil || now.Sub(entry.window) >= time.Minute {
		entry = &rateLimit{window: now}
		s.limits[key] = entry
	}
	entry.count++
	return entry.count <= maxPerMin
}

type authedHandler func(http.ResponseWriter, *http.Request, holos.Identity)

func (s *Server) optionalIdentity(r *http.Request) (holos.Identity, bool) {
	h := r.Header.Get("Authorization")
	if !strings.HasPrefix(h, "Bearer ") || len(h) > 8192 {
		return holos.Identity{}, false
	}
	token := strings.TrimSpace(strings.TrimPrefix(h, "Bearer "))
	if token == "" {
		return holos.Identity{}, false
	}
	id, err := s.Config.Holos.Introspect(r.Context(), token)
	if err != nil {
		return holos.Identity{}, false
	}
	return id, true
}

func (s *Server) authAdmin(next authedHandler) http.HandlerFunc {
	return s.auth(func(w http.ResponseWriter, r *http.Request, id holos.Identity) {
		if !id.HasAdminRole(s.holosAdminSubs, s.holosAdminUsers) {
			failJSON(w, http.StatusForbidden, "仅 Holos 管理员可执行此操作")
			return
		}
		next(w, r, id)
	})
}

func (s *Server) handleAuthMe(w http.ResponseWriter, r *http.Request, id holos.Identity) {
	writeJSON(w, http.StatusOK, map[string]any{
		"ok":       true,
		"sub":      id.Sub,
		"username": id.Username,
		"isAdmin":  id.HasAdminRole(s.holosAdminSubs, s.holosAdminUsers),
		"role":     id.Role,
	})
}

func splitCSV(raw string) []string {
	if strings.TrimSpace(raw) == "" {
		return nil
	}
	parts := strings.Split(raw, ",")
	out := make([]string, 0, len(parts))
	for _, p := range parts {
		if t := strings.TrimSpace(p); t != "" {
			out = append(out, t)
		}
	}
	return out
}

func (s *Server) auth(next authedHandler) http.HandlerFunc {
	return func(w http.ResponseWriter, r *http.Request) {
		h := r.Header.Get("Authorization")
		if !strings.HasPrefix(h, "Bearer ") || len(h) > 8192 {
			failJSON(w, http.StatusUnauthorized, "请先通过 Holos 登录")
			return
		}
		token := strings.TrimSpace(strings.TrimPrefix(h, "Bearer "))
		id, err := s.Config.Holos.Introspect(r.Context(), token)
		if err != nil {
			failJSON(w, http.StatusUnauthorized, err.Error())
			return
		}
		s.mu.Lock()
		s.sessions[id.Sub] = time.Now()
		s.mu.Unlock()
		next(w, r, id)
	}
}

func (s *Server) currentModules() []ModuleDescriptor {
	return []ModuleDescriptor{
		{
			ID:          "data-meta",
			Name:        "数据",
			EnglishName: "LoL Meta Analytics",
			Version:     AppVersion,
			Status:      "active",
			Description: "全球16大区全模式（单双排位/大乱斗/斗魂竞技场/无限火力）英雄梯度胜率榜、出装符文加点、克制组合、版本/时长曲线、技能背景与召唤师战绩查询",
		},
		{
			ID:          "lol-extractor",
			Name:        "资源",
			EnglishName: "LoL Resources",
			Version:     AppVersion,
			Status:      "active",
			Description: "WAD/BIN 与 LeagueClient 插件解析、纹理转 PNG、3D 模型与骨骼动画预览/导出、Wwise 语音事件映射与 Whisper 转文字备注协同",
		},
		{
			ID:          "esports",
			Name:        "赛事",
			EnglishName: "LoL Esports",
			Version:     AppVersion,
			Status:      "active",
			Description: "英雄联盟全球总决赛 (Worlds)、季中冠军赛 (MSI) 赛果战绩、树状赛程图、全战队选手头像阵容、职业选手百科、战队俱乐部与云顶国际赛档案",
		},
		{
			ID:          "media",
			Name:        "影片",
			EnglishName: "LoL CG Theater",
			Version:     AppVersion,
			Status:      "active",
			Description: "英雄联盟官方纯粹 CG 动画映像库：每日自动同步目录与封面，观看时云端按需拉取最高清片源并流式播放",
		},
		{
			ID:          "tools",
			Name:        "工具",
			EnglishName: "Vault Tools",
			Version:     AppVersion,
			Status:      "active",
			Description: "云顶之弈 S19 棱彩音乐盛典多轨调音器与官方只读 LCU/SGP 实时对局 ELO 辅助分析",
		},
	}
}

func (s *Server) handleHealth(w http.ResponseWriter, r *http.Request) {
	presets, transcripts, pubCount := s.Store.Counts()
	cachedHashes, hashBytes := s.Hashes.AvailableSummary()
	writeJSON(w, http.StatusOK, map[string]any{
		"ok":            true,
		"name":          "RuneterraVault",
		"displayName":   "符文藏馆RuneterraVault",
		"version":       AppVersion,
		"port":          s.Config.Port,
		"uptimeSeconds": int64(time.Since(s.StartedAt).Seconds()),
		"maintenance":   s.maintenance.Load().(string),
		"modules":       s.currentModules(),
		"stats": map[string]any{
			"presets":           presets,
			"transcripts":       transcripts,
			"publicTranscripts": pubCount,
			"cachedHashFiles":   cachedHashes,
			"cachedHashBytes":   hashBytes,
		},
	})
}

func (s *Server) currentRelease() Release {
	rel := Release{
		Version:     AppVersion,
		Notes:       "符文藏馆RuneterraVault 1.0.1：默认管理员权限单次启动、最新海克斯大乱斗梯度与强化数据、对局辅助局内同步海克斯选择，以及小小英雄桌面宠物视角与自主漫步升级。",
		Windows:     "/api/v1/releases/RuneterraVault-Setup-1.0.1.exe",
		Portable:    "/api/v1/releases/RuneterraVault-win-x64-1.0.1.zip",
		Android:     "/api/v1/releases/RuneterraVault-1.0.1.apk",
		Web:         "/",
		ClientID:    s.Config.Holos.ClientID,
		HolosOrigin: s.Config.Holos.Origin,
		Maintenance: s.maintenance.Load().(string),
	}
	if s.Config.ReleaseDir != "" {
		if data, err := os.ReadFile(filepath.Join(s.Config.ReleaseDir, "manifest.json")); err == nil {
			_ = json.Unmarshal(data, &rel)
			rel.ClientID = s.Config.Holos.ClientID
			rel.HolosOrigin = s.Config.Holos.Origin
			rel.Maintenance = s.maintenance.Load().(string)
			if rel.Web == "" {
				rel.Web = "/"
			}
		}
	}
	return rel
}

func (s *Server) handleVersion(w http.ResponseWriter, r *http.Request) {
	writeJSON(w, http.StatusOK, s.currentRelease())
}

func (s *Server) handleModules(w http.ResponseWriter, r *http.Request) {
	writeJSON(w, http.StatusOK, map[string]any{
		"ok":      true,
		"version": AppVersion,
		"modules": s.currentModules(),
	})
}

func (s *Server) handleDownload(w http.ResponseWriter, r *http.Request) {
	file := filepath.Base(r.PathValue("file"))
	if !validID.MatchString(file) || strings.HasPrefix(file, ".") || s.Config.ReleaseDir == "" {
		failJSON(w, http.StatusNotFound, "构建产物不存在")
		return
	}
	target := filepath.Join(s.Config.ReleaseDir, file)
	f, err := os.Open(target)
	if err != nil {
		failJSON(w, http.StatusNotFound, "构建产物暂未就绪")
		return
	}
	defer f.Close()
	info, err := f.Stat()
	if err != nil || info.IsDir() {
		failJSON(w, http.StatusNotFound, "构建产物不可读取")
		return
	}
	if sum, err := fileSHA256(target); err == nil {
		w.Header().Set("X-Artifact-SHA256", sum)
	}
	w.Header().Set("Content-Disposition", fmt.Sprintf(`attachment; filename="%s"`, file))
	http.ServeContent(w, r, file, info.ModTime(), f)
}

func fileSHA256(path string) (string, error) {
	if data, err := os.ReadFile(path + ".sha256"); err == nil {
		return strings.Fields(string(data))[0], nil
	}
	f, err := os.Open(path)
	if err != nil {
		return "", err
	}
	defer f.Close()
	h := sha256.New()
	if _, err := io.Copy(h, f); err != nil {
		return "", err
	}
	return hex.EncodeToString(h.Sum(nil)), nil
}

func (s *Server) handleHashManifest(w http.ResponseWriter, r *http.Request) {
	writeJSON(w, http.StatusOK, map[string]any{
		"ok":    true,
		"files": s.Hashes.Manifest(),
	})
}

func (s *Server) handleHashFile(w http.ResponseWriter, r *http.Request) {
	name := filepath.Base(r.PathValue("name"))
	if !hashes.IsValidName(name) {
		failJSON(w, http.StatusBadRequest, "不支持的哈希表文件名")
		return
	}
	path, err := s.Hashes.ResolveOrFetch(name)
	if err != nil {
		failJSON(w, http.StatusBadGateway, "无法从上游同步哈希表: "+err.Error())
		return
	}
	f, err := os.Open(path)
	if err != nil {
		failJSON(w, http.StatusNotFound, "哈希表文件不可读")
		return
	}
	defer f.Close()
	info, err := f.Stat()
	if err != nil {
		failJSON(w, http.StatusNotFound, "哈希表状态异常")
		return
	}
	if sum, err := os.ReadFile(path + ".sha256"); err == nil {
		w.Header().Set("ETag", `"`+strings.TrimSpace(string(sum))+`"`)
	}
	w.Header().Set("Content-Type", "text/plain; charset=utf-8")
	http.ServeContent(w, r, name, info.ModTime(), f)
}

func (s *Server) handlePublicTranscripts(w http.ResponseWriter, r *http.Request) {
	q := r.URL.Query()
	limit, _ := strconv.Atoi(q.Get("limit"))
	items, err := s.Store.SearchPublicTranscripts(q.Get("champion"), q.Get("locale"), q.Get("q"), limit)
	if err != nil {
		failJSON(w, http.StatusInternalServerError, "检索语音转文字库失败")
		return
	}
	writeJSON(w, http.StatusOK, map[string]any{"ok": true, "items": items})
}

func (s *Server) handleListTranscripts(w http.ResponseWriter, r *http.Request, id holos.Identity) {
	q := r.URL.Query()
	items, err := s.Store.ListTranscripts(id.Sub, q.Get("champion"), q.Get("locale"))
	if err != nil {
		failJSON(w, http.StatusInternalServerError, "读取语音转文字记录失败")
		return
	}
	writeJSON(w, http.StatusOK, map[string]any{"ok": true, "items": items})
}

func (s *Server) handlePutTranscript(w http.ResponseWriter, r *http.Request, id holos.Identity) {
	recID := r.PathValue("id")
	if !validID.MatchString(recID) {
		failJSON(w, http.StatusBadRequest, "无效的记录标识")
		return
	}
	var item storage.TranscriptRecord
	if err := json.NewDecoder(r.Body).Decode(&item); err != nil {
		failJSON(w, http.StatusBadRequest, "请求格式不正确")
		return
	}
	item.ID = recID
	if strings.TrimSpace(item.WemID) == "" || strings.TrimSpace(item.Text) == "" {
		failJSON(w, http.StatusBadRequest, "语音编号与转文字文本不能为空")
		return
	}
	saved, err := s.Store.PutTranscript(id.Sub, id.Username, item)
	if err != nil {
		failJSON(w, http.StatusInternalServerError, "保存语音转文字失败")
		return
	}
	s.Store.AppendAudit(storage.AuditLog{
		Level:     "info",
		Category:  "transcript",
		UserID:    id.Sub,
		UserLabel: id.Username,
		Action:    "put_transcript",
		Summary:   fmt.Sprintf("同步语音转文字 %s (%s/%s)", saved.WemID, saved.Champion, saved.Locale),
		RemoteIP:  clientIP(r),
	})
	writeJSON(w, http.StatusOK, map[string]any{"ok": true, "item": saved})
}

func (s *Server) handleDeleteTranscript(w http.ResponseWriter, r *http.Request, id holos.Identity) {
	recID := r.PathValue("id")
	if !validID.MatchString(recID) {
		failJSON(w, http.StatusBadRequest, "无效的记录标识")
		return
	}
	if err := s.Store.DeleteTranscript(id.Sub, recID); err != nil {
		if errors.Is(err, storage.ErrNotFound) {
			failJSON(w, http.StatusNotFound, "记录不存在")
			return
		}
		failJSON(w, http.StatusInternalServerError, "删除记录失败")
		return
	}
	writeJSON(w, http.StatusOK, map[string]any{"ok": true})
}

func (s *Server) handleListPresets(w http.ResponseWriter, r *http.Request, id holos.Identity) {
	items, err := s.Store.ListPresets(id.Sub)
	if err != nil {
		failJSON(w, http.StatusInternalServerError, "读取提取预设失败")
		return
	}
	writeJSON(w, http.StatusOK, map[string]any{"ok": true, "items": items})
}

func (s *Server) handlePutPreset(w http.ResponseWriter, r *http.Request, id holos.Identity) {
	presetID := r.PathValue("id")
	if !validID.MatchString(presetID) {
		failJSON(w, http.StatusBadRequest, "无效的预设标识")
		return
	}
	var item storage.Preset
	if err := json.NewDecoder(r.Body).Decode(&item); err != nil {
		failJSON(w, http.StatusBadRequest, "请求格式不正确")
		return
	}
	item.ID = presetID
	if strings.TrimSpace(item.Name) == "" {
		failJSON(w, http.StatusBadRequest, "预设名称不能为空")
		return
	}
	if item.Module == "" {
		item.Module = "lol-extractor"
	}
	saved, err := s.Store.PutPreset(id.Sub, item)
	if err != nil {
		if errors.Is(err, storage.ErrConflict) {
			failJSON(w, http.StatusConflict, "预设版本冲突，请先同步最新预设")
			return
		}
		failJSON(w, http.StatusInternalServerError, "保存预设失败")
		return
	}
	s.Store.AppendAudit(storage.AuditLog{
		Level:     "info",
		Category:  "preset",
		UserID:    id.Sub,
		UserLabel: id.Username,
		Action:    "put_preset",
		Summary:   fmt.Sprintf("保存提取预设 %s (rev %d)", saved.Name, saved.Revision),
		RemoteIP:  clientIP(r),
	})
	writeJSON(w, http.StatusOK, map[string]any{"ok": true, "item": saved})
}

func (s *Server) handleDeletePreset(w http.ResponseWriter, r *http.Request, id holos.Identity) {
	presetID := r.PathValue("id")
	if !validID.MatchString(presetID) {
		failJSON(w, http.StatusBadRequest, "无效的预设标识")
		return
	}
	if err := s.Store.DeletePreset(id.Sub, presetID); err != nil {
		if errors.Is(err, storage.ErrNotFound) {
			failJSON(w, http.StatusNotFound, "预设不存在")
			return
		}
		failJSON(w, http.StatusInternalServerError, "删除预设失败")
		return
	}
	writeJSON(w, http.StatusOK, map[string]any{"ok": true})
}

func (s *Server) handleListVoiceNotes(w http.ResponseWriter, r *http.Request, id holos.Identity) {
	q := r.URL.Query()
	items, err := s.Store.ListVoiceNotes(id.Sub, q.Get("champion"), q.Get("locale"))
	if err != nil {
		failJSON(w, http.StatusInternalServerError, "读取音频备注失败")
		return
	}
	writeJSON(w, http.StatusOK, map[string]any{"ok": true, "items": items})
}

func (s *Server) handlePutVoiceNotes(w http.ResponseWriter, r *http.Request, id holos.Identity) {
	body, err := io.ReadAll(r.Body)
	if err != nil {
		failJSON(w, http.StatusBadRequest, "读取请求失败")
		return
	}
	var batch struct {
		Items []storage.VoiceNoteRecord `json:"items"`
	}
	items := []storage.VoiceNoteRecord{}
	if err := json.Unmarshal(body, &batch); err == nil && len(batch.Items) > 0 {
		items = batch.Items
	} else {
		var single storage.VoiceNoteRecord
		if err := json.Unmarshal(body, &single); err != nil {
			failJSON(w, http.StatusBadRequest, "音频备注格式不正确")
			return
		}
		if single.ID != "" || single.WemID != "" {
			items = append(items, single)
		}
	}
	saved, err := s.Store.UpsertVoiceNotes(id.Sub, items)
	if err != nil {
		failJSON(w, http.StatusInternalServerError, "保存音频备注失败")
		return
	}
	writeJSON(w, http.StatusOK, map[string]any{"ok": true, "items": saved})
}

func (s *Server) handleDeleteVoiceNote(w http.ResponseWriter, r *http.Request, id holos.Identity) {
	noteID := r.PathValue("id")
	if !validID.MatchString(noteID) {
		failJSON(w, http.StatusBadRequest, "无效的备注标识")
		return
	}
	if err := s.Store.DeleteVoiceNote(id.Sub, noteID); err != nil {
		if errors.Is(err, storage.ErrNotFound) {
			failJSON(w, http.StatusNotFound, "备注不存在")
			return
		}
		failJSON(w, http.StatusInternalServerError, "删除备注失败")
		return
	}
	writeJSON(w, http.StatusOK, map[string]any{"ok": true})
}

func (s *Server) validCallbackToken(token string) bool {
	s.connectionMu.RLock()
	expected := s.connection.CallbackToken
	s.connectionMu.RUnlock()
	if expected == "" || token == "" {
		return false
	}
	return subtle.ConstantTimeCompare([]byte(expected), []byte(token)) == 1
}
