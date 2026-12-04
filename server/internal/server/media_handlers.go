package server

import "net/http"

func (s *Server) handleMediaSources(w http.ResponseWriter, r *http.Request) {
	writeJSON(w, http.StatusOK, s.Media.GetSources())
}

func (s *Server) handleMediaFeed(w http.ResponseWriter, r *http.Request) {
	q := r.URL.Query()
	data, err := s.Media.GetFeed(r.Context(), q.Get("source_id"), q.Get("url"), q.Get("platform"), q.Get("keyword"))
	if err != nil {
		failJSON(w, http.StatusBadGateway, "获取影片源失败: "+err.Error())
		return
	}
	writeJSON(w, http.StatusOK, data)
}
