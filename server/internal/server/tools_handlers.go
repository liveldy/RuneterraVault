package server

import (
	"crypto/rand"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"net/http"
	"net/url"
	"strings"

	"runeterravault/internal/holos"
	"runeterravault/internal/storage"
)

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

func (s *Server) handleToolsQuotesList(w http.ResponseWriter, r *http.Request) {
	q := r.URL.Query()
	items, err := s.Store.ListQuotes(q.Get("category"), q.Get("champion"), q.Get("q"))
	if err != nil {
		failJSON(w, http.StatusInternalServerError, "读取语录列表失败")
		return
	}
	canEdit := false
	if id, ok := s.optionalIdentity(r); ok {
		canEdit = id.HasAdminRole(s.holosAdminSubs, s.holosAdminUsers)
	}
	champs := s.Tools.GetQuoteChampions(r.Context())
	writeJSON(w, http.StatusOK, map[string]any{
		"ok":        true,
		"canEdit":   canEdit,
		"items":     items,
		"champions": champs,
	})
}

func (s *Server) parseQuoteRequest(w http.ResponseWriter, r *http.Request, forcedID string) (storage.ChampionQuoteRecord, bool) {
	var item storage.ChampionQuoteRecord
	if err := json.NewDecoder(r.Body).Decode(&item); err != nil {
		failJSON(w, http.StatusBadRequest, "语录参数格式不正确")
		return item, false
	}
	if forcedID != "" {
		item.ID = forcedID
	}
	item.ID = strings.TrimSpace(item.ID)
	if item.ID == "" {
		buf := make([]byte, 6)
		_, _ = rand.Read(buf)
		item.ID = "q-" + hex.EncodeToString(buf)
	} else if !validID.MatchString(item.ID) {
		failJSON(w, http.StatusBadRequest, "无效的语录标识")
		return item, false
	}
	item.ChampionID = strings.TrimSpace(item.ChampionID)
	item.ChampionAlias = strings.TrimSpace(item.ChampionAlias)
	item.ChampionName = strings.TrimSpace(item.ChampionName)
	item.Category = strings.TrimSpace(item.Category)
	item.Text = strings.TrimSpace(item.Text)
	item.AudioKind = strings.ToLower(strings.TrimSpace(item.AudioKind))
	if item.ChampionName == "" || item.Text == "" {
		failJSON(w, http.StatusBadRequest, "英雄名称与台词文本不能为空")
		return item, false
	}
	if item.AudioKind != "ban" {
		item.AudioKind = "choose"
	}
	if item.IconUrl == "" && item.ChampionAlias != "" {
		item.IconUrl = "/api/v1/tools/img?u=" + url.QueryEscape("https://ddragon.leagueoflegends.com/cdn/16.23.1/img/champion/"+item.ChampionAlias+".png")
	}
	if item.ChampionID != "" && (item.AudioPath == "" || strings.HasPrefix(item.AudioPath, "/api/v1/tools/quotes/audio")) {
		item.AudioPath = fmt.Sprintf("/api/v1/tools/quotes/audio?kind=%s&id=%s", item.AudioKind, item.ChampionID)
	}
	return item, true
}

func (s *Server) handleToolsQuotesCreate(w http.ResponseWriter, r *http.Request, id holos.Identity) {
	item, ok := s.parseQuoteRequest(w, r, "")
	if !ok {
		return
	}
	item.UpdatedBy = id.Username
	saved, err := s.Store.PutQuote(item)
	if err != nil {
		failJSON(w, http.StatusInternalServerError, "保存语录失败")
		return
	}
	s.Store.AppendAudit(storage.AuditLog{
		Level:     "info",
		Category:  "quotes",
		UserID:    id.Sub,
		UserLabel: id.Username,
		Action:    "create_quote",
		Summary:   fmt.Sprintf("新增语录 [%s] %s", saved.ChampionName, saved.ID),
		RemoteIP:  clientIP(r),
	})
	writeJSON(w, http.StatusOK, map[string]any{"ok": true, "item": saved})
}

func (s *Server) handleToolsQuotesUpdate(w http.ResponseWriter, r *http.Request, id holos.Identity) {
	recID := strings.TrimSpace(r.PathValue("id"))
	if !validID.MatchString(recID) {
		failJSON(w, http.StatusBadRequest, "无效的语录标识")
		return
	}
	item, ok := s.parseQuoteRequest(w, r, recID)
	if !ok {
		return
	}
	item.UpdatedBy = id.Username
	saved, err := s.Store.PutQuote(item)
	if err != nil {
		failJSON(w, http.StatusInternalServerError, "保存语录失败")
		return
	}
	s.Store.AppendAudit(storage.AuditLog{
		Level:     "info",
		Category:  "quotes",
		UserID:    id.Sub,
		UserLabel: id.Username,
		Action:    "update_quote",
		Summary:   fmt.Sprintf("编辑语录 [%s] %s", saved.ChampionName, saved.ID),
		RemoteIP:  clientIP(r),
	})
	writeJSON(w, http.StatusOK, map[string]any{"ok": true, "item": saved})
}

func (s *Server) handleToolsQuotesDelete(w http.ResponseWriter, r *http.Request, id holos.Identity) {
	recID := strings.TrimSpace(r.PathValue("id"))
	if !validID.MatchString(recID) {
		failJSON(w, http.StatusBadRequest, "无效的语录标识")
		return
	}
	if err := s.Store.DeleteQuote(recID); err != nil {
		if errors.Is(err, storage.ErrNotFound) {
			failJSON(w, http.StatusNotFound, "语录不存在")
			return
		}
		failJSON(w, http.StatusInternalServerError, "删除语录失败")
		return
	}
	s.Store.AppendAudit(storage.AuditLog{
		Level:     "warn",
		Category:  "quotes",
		UserID:    id.Sub,
		UserLabel: id.Username,
		Action:    "delete_quote",
		Summary:   fmt.Sprintf("删除语录 %s", recID),
		RemoteIP:  clientIP(r),
	})
	writeJSON(w, http.StatusOK, map[string]any{"ok": true})
}

func (s *Server) handleToolsPetsCatalog(w http.ResponseWriter, r *http.Request) {
	writeJSON(w, http.StatusOK, map[string]any{
		"ok":   true,
		"pets": s.Tools.ListPets(),
	})
}
