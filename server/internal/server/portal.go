package server

import (
	"embed"
	"io/fs"
	"net/http"
	"path"
	"strings"
)

//go:embed all:portalweb
var portalFS embed.FS

func newPortalHandler(s *Server) http.Handler {
	sub, err := fs.Sub(portalFS, "portalweb")
	if err != nil {
		panic(err)
	}
	fileSrv := http.FileServer(http.FS(sub))
	mux := http.NewServeMux()

	mux.HandleFunc("/portal", func(w http.ResponseWriter, r *http.Request) {
		http.Redirect(w, r, "/", http.StatusFound)
	})
	mux.HandleFunc("/portal/", func(w http.ResponseWriter, r *http.Request) {
		http.Redirect(w, r, "/", http.StatusFound)
	})
	mux.HandleFunc("/", func(w http.ResponseWriter, r *http.Request) {
		if r.Method != http.MethodGet && r.Method != http.MethodHead {
			http.Error(w, "method not allowed", http.StatusMethodNotAllowed)
			return
		}
		clean := path.Clean("/" + r.URL.Path)
		rel := strings.TrimPrefix(clean, "/")
		if rel == "" {
			rel = "index.html"
		}
		if rel == "index.html" {
			w.Header().Set("Cache-Control", "no-cache")
		} else if strings.HasPrefix(rel, "assets/") || strings.HasPrefix(rel, "shots/") {
			w.Header().Set("Cache-Control", "public, max-age=86400")
		}
		fileSrv.ServeHTTP(w, r)
	})
	return mux
}
