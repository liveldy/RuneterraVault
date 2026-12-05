package server

import "net/http"

func (s *Server) handleToolsList(w http.ResponseWriter, r *http.Request) {
	writeJSON(w, http.StatusOK, s.Tools.ListTools())
}

func (s *Server) handleToolsMixerCatalog(w http.ResponseWriter, r *http.Request) {
	res, err := s.Tools.GetMixerCatalog(r.Context())
	if err != nil {
		failJSON(w, http.StatusBadGateway, "获取 S19 混音器音轨目录失败: "+err.Error())
		return
	}
	writeJSON(w, http.StatusOK, res)
}

func (s *Server) handleToolsScoutingRules(w http.ResponseWriter, r *http.Request) {
	writeJSON(w, http.StatusOK, s.Tools.GetScoutingRules())
}
