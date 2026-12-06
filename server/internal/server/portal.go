package server

import (
	"bytes"
	"embed"
	"io/fs"
	"net/http"
	"path"
	"strings"
	"time"
)

//go:embed all:portalweb
var portalFS embed.FS

//go:embed all:webapp
var webAppFS embed.FS

func serveSPA(sub fs.FS, fileSrv http.Handler, rel string, w http.ResponseWriter, r *http.Request) {
	if r.Method != http.MethodGet && r.Method != http.MethodHead {
		http.Error(w, "method not allowed", http.StatusMethodNotAllowed)
		return
	}
	rel = strings.TrimPrefix(path.Clean("/"+rel), "/")
	if rel == "" {
		rel = "index.html"
	}
	if _, err := fs.Stat(sub, rel); err != nil {
		rel = "index.html"
	}
	if rel == "index.html" {
		data, err := fs.ReadFile(sub, "index.html")
		if err != nil {
			http.Error(w, "index unavailable", http.StatusInternalServerError)
			return
		}
		w.Header().Set("Content-Type", "text/html; charset=utf-8")
		w.Header().Set("Cache-Control", "no-cache")
		http.ServeContent(w, r, "index.html", time.Time{}, bytes.NewReader(data))
		return
	}
	if strings.HasPrefix(rel, "assets/") || strings.HasPrefix(rel, "shots/") || strings.HasPrefix(rel, "fonts/") || strings.HasPrefix(rel, "tool-icons/") {
		w.Header().Set("Cache-Control", "public, max-age=86400")
	}
	r2 := r.Clone(r.Context())
	u := *r.URL
	u.Path = "/" + rel
	r2.URL = &u
	fileSrv.ServeHTTP(w, r2)
}

func newPortalHandler(s *Server) http.Handler {
	portalSub, err := fs.Sub(portalFS, "portalweb")
	if err != nil {
		panic(err)
	}
	webSub, err := fs.Sub(webAppFS, "webapp")
	if err != nil {
		panic(err)
	}
	portalSrv := http.FileServer(http.FS(portalSub))
	webSrv := http.FileServer(http.FS(webSub))

	mux := http.NewServeMux()
	mux.HandleFunc("/portal", func(w http.ResponseWriter, r *http.Request) {
		http.Redirect(w, r, "/portal/", http.StatusFound)
	})
	mux.HandleFunc("/portal/", func(w http.ResponseWriter, r *http.Request) {
		serveSPA(portalSub, portalSrv, strings.TrimPrefix(r.URL.Path, "/portal/"), w, r)
	})
	mux.HandleFunc("/", func(w http.ResponseWriter, r *http.Request) {
		serveSPA(webSub, webSrv, r.URL.Path, w, r)
	})
	return mux
}
