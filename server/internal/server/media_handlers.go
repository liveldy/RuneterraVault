package server

import (
	"encoding/json"
	"net/http"

	"runeterravault/internal/media"
)

func (s *Server) handleMediaVideos(w http.ResponseWriter, r *http.Request) {
	if r.URL.Query().Get("refresh") == "1" {
		s.Media.RefreshDaily(r.Context())
	}
	writeJSON(w, http.StatusOK, s.Media.GetCatalog())
}

func (s *Server) handleMediaCover(w http.ResponseWriter, r *http.Request) {
	id := r.PathValue("id")
	s.Media.ServeCover(w, r, id)
}

func (s *Server) handleMediaPrepare(w http.ResponseWriter, r *http.Request) {
	id := r.PathValue("id")
	var req media.SessionActionRequest
	_ = json.NewDecoder(r.Body).Decode(&req)
	resp, err := s.Media.PrepareVideo(id, req.ClientID)
	if err != nil {
		failJSON(w, http.StatusBadRequest, err.Error())
		return
	}
	writeJSON(w, http.StatusOK, resp)
}

func (s *Server) handleMediaStatus(w http.ResponseWriter, r *http.Request) {
	id := r.PathValue("id")
	resp, err := s.Media.GetPrepareStatus(id)
	if err != nil {
		failJSON(w, http.StatusBadRequest, err.Error())
		return
	}
	writeJSON(w, http.StatusOK, resp)
}

func (s *Server) handleMediaStream(w http.ResponseWriter, r *http.Request) {
	id := r.PathValue("id")
	s.Media.StreamVideo(w, r, id)
}

func (s *Server) handleMediaHeartbeat(w http.ResponseWriter, r *http.Request) {
	id := r.PathValue("id")
	var req media.SessionActionRequest
	_ = json.NewDecoder(r.Body).Decode(&req)
	s.Media.TouchSession(id, req.ClientID)
	writeJSON(w, http.StatusOK, map[string]any{"ok": true})
}

func (s *Server) handleMediaClose(w http.ResponseWriter, r *http.Request) {
	id := r.PathValue("id")
	var req media.SessionActionRequest
	_ = json.NewDecoder(r.Body).Decode(&req)
	s.Media.CloseSession(id, req.ClientID)
	writeJSON(w, http.StatusOK, map[string]any{"ok": true})
}
