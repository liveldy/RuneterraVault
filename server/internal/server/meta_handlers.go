package server

import "net/http"

func (s *Server) handleMetaBootstrap(w http.ResponseWriter, r *http.Request) {
	refresh := r.URL.Query().Get("refresh") == "1" || r.URL.Query().Get("refresh") == "true"
	data, err := s.Meta.GetBootstrap(r.Context(), refresh)
	if err != nil {
		failJSON(w, http.StatusBadGateway, "获取全服英雄基础数据库失败: "+err.Error())
		return
	}
	writeJSON(w, http.StatusOK, data)
}

func (s *Server) handleMetaTierList(w http.ResponseWriter, r *http.Request) {
	q := r.URL.Query()
	refresh := q.Get("refresh") == "1" || q.Get("refresh") == "true"
	data, err := s.Meta.GetTierList(r.Context(), q.Get("region"), q.Get("mode"), q.Get("tier"), q.Get("position"), refresh)
	if err != nil {
		failJSON(w, http.StatusBadGateway, "获取服务器梯度榜单失败: "+err.Error())
		return
	}
	writeJSON(w, http.StatusOK, data)
}

func (s *Server) handleMetaChampion(w http.ResponseWriter, r *http.Request) {
	q := r.URL.Query()
	id := q.Get("id")
	if id == "" {
		failJSON(w, http.StatusBadRequest, "缺少英雄参数 id")
		return
	}
	data, err := s.Meta.GetChampionDetail(r.Context(), id, q.Get("region"), q.Get("mode"), q.Get("tier"), q.Get("position"))
	if err != nil {
		failJSON(w, http.StatusBadGateway, "获取英雄深度数据失败: "+err.Error())
		return
	}
	writeJSON(w, http.StatusOK, data)
}

func (s *Server) handleMetaLeaderboard(w http.ResponseWriter, r *http.Request) {
	q := r.URL.Query()
	champ := q.Get("champion")
	if champ == "" {
		failJSON(w, http.StatusBadRequest, "缺少英雄参数 champion")
		return
	}
	data, err := s.Meta.GetChampionLeaderboard(r.Context(), q.Get("region"), champ)
	if err != nil {
		failJSON(w, http.StatusBadGateway, "获取绝活榜单失败: "+err.Error())
		return
	}
	writeJSON(w, http.StatusOK, map[string]any{"ok": true, "items": data})
}

func (s *Server) handleMetaSummoner(w http.ResponseWriter, r *http.Request) {
	q := r.URL.Query()
	riotID := q.Get("riot_id")
	if riotID == "" {
		failJSON(w, http.StatusBadRequest, "缺少召唤师参数 riot_id（格式：Name#Tag）")
		return
	}
	data, err := s.Meta.GetSummonerProfile(r.Context(), q.Get("region"), riotID)
	if err != nil {
		failJSON(w, http.StatusBadGateway, err.Error())
		return
	}
	writeJSON(w, http.StatusOK, data)
}

func (s *Server) handleMetaMatchDetail(w http.ResponseWriter, r *http.Request) {
	q := r.URL.Query()
	gid := q.Get("game_id")
	if gid == "" {
		failJSON(w, http.StatusBadRequest, "缺少对局参数 game_id")
		return
	}
	data, err := s.Meta.GetSummonerMatchDetail(r.Context(), q.Get("region"), gid, q.Get("created_at"), q.Get("riot_id"))
	if err != nil {
		failJSON(w, http.StatusBadGateway, "获取对局详细数据失败: "+err.Error())
		return
	}
	writeJSON(w, http.StatusOK, data)
}

func (s *Server) handleMetaAugments(w http.ResponseWriter, r *http.Request) {
	refresh := r.URL.Query().Get("refresh") == "1" || r.URL.Query().Get("refresh") == "true"
	data, err := s.Meta.GetMayhemAugmentsCatalog(r.Context(), refresh)
	if err != nil {
		failJSON(w, http.StatusBadGateway, "获取海克斯大乱斗强化图鉴失败: "+err.Error())
		return
	}
	writeJSON(w, http.StatusOK, data)
}

func (s *Server) handleMetaProAccounts(w http.ResponseWriter, r *http.Request) {
	q := r.URL.Query().Get("q")
	data, err := s.Meta.GetProAccounts(r.Context(), q)
	if err != nil {
		failJSON(w, http.StatusBadGateway, "获取职业选手账号列表失败: "+err.Error())
		return
	}
	writeJSON(w, http.StatusOK, data)
}

func (s *Server) handleMetaTFTBootstrap(w http.ResponseWriter, r *http.Request) {
	refresh := r.URL.Query().Get("refresh") == "1" || r.URL.Query().Get("refresh") == "true"
	data, err := s.Meta.GetTFTBootstrap(r.Context(), refresh)
	if err != nil {
		failJSON(w, http.StatusBadGateway, "获取云顶之弈版本大数据失败: "+err.Error())
		return
	}
	writeJSON(w, http.StatusOK, data)
}
