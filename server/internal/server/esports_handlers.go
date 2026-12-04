package server

import (
	"net/http"
	"strconv"
)

func (s *Server) handleEsportsOverview(w http.ResponseWriter, r *http.Request) {
	refresh := r.URL.Query().Get("refresh") == "1" || r.URL.Query().Get("refresh") == "true"
	data, err := s.Esports.GetOverview(r.Context(), refresh)
	if err != nil {
		failJSON(w, http.StatusBadGateway, "获取赛事总览失败: "+err.Error())
		return
	}
	writeJSON(w, http.StatusOK, data)
}

func (s *Server) handleEsportsTournament(w http.ResponseWriter, r *http.Request) {
	page := r.URL.Query().Get("page")
	if page == "" {
		failJSON(w, http.StatusBadRequest, "缺少赛事标识参数 page")
		return
	}
	data, err := s.Esports.GetTournamentDetail(r.Context(), page)
	if err != nil {
		failJSON(w, http.StatusBadGateway, "获取赛事详情失败: "+err.Error())
		return
	}
	writeJSON(w, http.StatusOK, data)
}

func (s *Server) handleEsportsPlayers(w http.ResponseWriter, r *http.Request) {
	q := r.URL.Query()
	limit, _ := strconv.Atoi(q.Get("limit"))
	offset, _ := strconv.Atoi(q.Get("offset"))
	champOnly := q.Get("champion_only") == "1" || q.Get("champion_only") == "true"
	activeOnly := q.Get("active_only") == "1" || q.Get("active_only") == "true"

	data, err := s.Esports.SearchPlayers(
		r.Context(),
		q.Get("q"),
		q.Get("event"),
		q.Get("region"),
		q.Get("role"),
		champOnly,
		activeOnly,
		limit,
		offset,
	)
	if err != nil {
		failJSON(w, http.StatusBadGateway, "查询职业选手失败: "+err.Error())
		return
	}
	writeJSON(w, http.StatusOK, data)
}

func (s *Server) handleEsportsPlayer(w http.ResponseWriter, r *http.Request) {
	id := r.URL.Query().Get("id")
	if id == "" {
		failJSON(w, http.StatusBadRequest, "缺少选手标识 id")
		return
	}
	data, err := s.Esports.GetPlayerDetail(r.Context(), id)
	if err != nil {
		failJSON(w, http.StatusBadGateway, "获取选手详细资料失败: "+err.Error())
		return
	}
	writeJSON(w, http.StatusOK, data)
}

func (s *Server) handleEsportsTeams(w http.ResponseWriter, r *http.Request) {
	refresh := r.URL.Query().Get("refresh") == "1" || r.URL.Query().Get("refresh") == "true"
	data, err := s.Esports.GetTeams(r.Context(), refresh)
	if err != nil {
		failJSON(w, http.StatusBadGateway, "获取战队俱乐部目录失败: "+err.Error())
		return
	}
	writeJSON(w, http.StatusOK, data)
}

func (s *Server) handleEsportsTeamDetail(w http.ResponseWriter, r *http.Request) {
	id := r.URL.Query().Get("id")
	if id == "" {
		failJSON(w, http.StatusBadRequest, "缺少战队俱乐部参数 id")
		return
	}
	data, err := s.Esports.GetTeamDetail(r.Context(), id)
	if err != nil {
		failJSON(w, http.StatusBadGateway, "获取战队详情失败: "+err.Error())
		return
	}
	writeJSON(w, http.StatusOK, data)
}

func (s *Server) handleEsportsTftOverview(w http.ResponseWriter, r *http.Request) {
	refresh := r.URL.Query().Get("refresh") == "1" || r.URL.Query().Get("refresh") == "true"
	data, err := s.Esports.GetTftOverview(r.Context(), refresh)
	if err != nil {
		failJSON(w, http.StatusBadGateway, "获取云顶之弈国际赛事失败: "+err.Error())
		return
	}
	writeJSON(w, http.StatusOK, data)
}

func (s *Server) handleEsportsTftTournament(w http.ResponseWriter, r *http.Request) {
	page := r.URL.Query().Get("page")
	if page == "" {
		failJSON(w, http.StatusBadRequest, "缺少赛事页面参数 page")
		return
	}
	data, err := s.Esports.GetTftTournamentDetail(r.Context(), page)
	if err != nil {
		failJSON(w, http.StatusBadGateway, "获取云顶之弈赛事详情失败: "+err.Error())
		return
	}
	writeJSON(w, http.StatusOK, data)
}
