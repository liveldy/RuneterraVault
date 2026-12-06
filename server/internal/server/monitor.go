package server

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"log/slog"
	"net/http"
	"strings"
	"time"

	"runeterravault/internal/storage"
)

var errInvalidConnect = errors.New("Holos connect response incomplete")

func (s *Server) holosPanels() []any {
	return []any{
		map[string]any{
			"id":          "vault_ops",
			"title":       "符文藏馆 RuneterraVault · 服务控制",
			"description": "端口 4015 后端管控、哈希表镜像与维护公告",
			"actions": []any{
				map[string]any{"id": "refresh_hashes", "label": "同步哈希表镜像", "style": "primary", "scope": "panel"},
				map[string]any{"id": "flush_cache", "label": "清理哈希缓存", "style": "outline", "scope": "panel", "confirm": "确定清空服务器端已缓存的哈希表吗？"},
				map[string]any{"id": "maintenance_on", "label": "发布维护公告", "style": "outline", "scope": "panel", "input_prompt": "维护公告正文"},
				map[string]any{"id": "maintenance_off", "label": "撤回维护公告", "style": "outline", "scope": "panel"},
				map[string]any{"id": "logs", "label": "检索审计日志", "style": "outline", "scope": "panel", "input_prompt": "关键词（留空查看最近记录）"},
				map[string]any{"id": "export_logs", "label": "导出审计日志", "style": "outline", "scope": "panel"},
				map[string]any{"id": "restart", "label": "平滑重启", "style": "danger", "scope": "panel", "confirm": "确认平滑重启 RuneterraVault 服务？"},
			},
		},
	}
}

func (s *Server) metrics() map[string]any {
	s.mu.Lock()
	now := time.Now()
	active := 0
	for id, t := range s.sessions {
		if now.Sub(t) <= 5*time.Minute {
			active++
		} else {
			delete(s.sessions, id)
		}
	}
	s.mu.Unlock()

	presets, transcripts, pubCount := s.Store.Counts()
	cachedHashes, hashBytes := s.Hashes.AvailableSummary()
	return map[string]any{
		"在线活跃会话":     active,
		"提取预设数量":     presets,
		"语音转文字记录":    transcripts,
		"公开共享台词":     pubCount,
		"联盟语录条数":     s.Store.CountQuotes(),
		"已缓存哈希文件":    cachedHashes,
		"哈希缓存占用":     fmt.Sprintf("%.1f MB", float64(hashBytes)/(1024*1024)),
		"维护公告":       s.maintenance.Load(),
		"holos_panels": s.holosPanels(),
	}
}

func (s *Server) Monitor(ctx context.Context) {
	if s.Esports != nil {
		s.Esports.StartSnapshotDaemon(ctx)
	}
	if s.Meta != nil {
		s.Meta.StartSnapshotDaemon(ctx)
	}
	if s.Media != nil {
		s.Media.StartDaemon(ctx)
	}
	if s.Config.Holos.ClientID == "" || s.Config.Holos.Secret == "" {
		slog.Info("Holos monitoring waiting for client credentials")
		return
	}
	tick := time.NewTicker(15 * time.Second)
	defer tick.Stop()
	for {
		if err := s.report(ctx); err != nil {
			slog.Warn("Holos sync retry scheduled", "error", err.Error())
		}
		select {
		case <-ctx.Done():
			return
		case <-tick.C:
		}
	}
}

func (s *Server) report(ctx context.Context) error {
	s.connectionMu.RLock()
	conn := s.connection
	s.connectionMu.RUnlock()

	if conn.SyncToken == "" {
		var out struct {
			OK         bool       `json:"ok"`
			Connection Connection `json:"connection"`
		}
		err := s.Config.Holos.PostJSON(ctx, "/api/v1/program/connect", map[string]any{
			"client_id":     s.Config.Holos.ClientID,
			"client_secret": s.Config.Holos.Secret,
			"service_host":  "127.0.0.1",
			"service_port":  s.Config.Port,
			"health_path":   "/api/health",
			"version":       AppVersion,
			"callback_url":  s.Config.CallbackURL,
			"redirect_uris": []string{"http://127.0.0.1/callback", "runeterravault://oauth/callback", "https://runeterravault.lmliheng.work/oauth/callback"},
			"data":          s.metrics(),
		}, "", &out)
		if err != nil {
			return err
		}
		if !out.OK || out.Connection.SyncToken == "" || out.Connection.CallbackToken == "" {
			return errInvalidConnect
		}
		if err = s.Store.WriteSetting("holos", out.Connection); err != nil {
			return err
		}
		conn = out.Connection
		s.connectionMu.Lock()
		s.connection = conn
		s.connectionMu.Unlock()
	}

	return s.Config.Holos.PostJSON(ctx, "/api/v1/program/sync", map[string]any{
		"service_port": s.Config.Port,
		"version":      AppVersion,
		"status":       "online",
		"callback_url": s.Config.CallbackURL,
		"data":         s.metrics(),
	}, conn.SyncToken, &map[string]any{})
}

func (s *Server) handleHolosActions(w http.ResponseWriter, r *http.Request) {
	if !s.validCallbackToken(r.Header.Get("X-Holos-Callback-Token")) {
		failJSON(w, http.StatusUnauthorized, "回调密钥校验失败")
		return
	}
	var req struct {
		PanelID    string `json:"panel_id"`
		ActionID   string `json:"action_id"`
		InputValue string `json:"input_value"`
	}
	if err := json.NewDecoder(r.Body).Decode(&req); err != nil {
		failJSON(w, http.StatusBadRequest, "回调参数格式错误")
		return
	}
	actorID := r.Header.Get("X-Holos-Actor-Id")
	actorName := r.Header.Get("X-Holos-Actor-Name")

	switch req.ActionID {
	case "maintenance_on":
		msg := strings.TrimSpace(req.InputValue)
		if msg == "" {
			msg = "符文藏馆服务例行维护中，本地游戏资源提取功能不受影响。"
		}
		s.maintenance.Store(msg)
		_ = s.Store.WriteSetting("maintenance", msg)
		s.Store.AppendAudit(storage.AuditLog{
			Level: "info", Category: "ops", UserID: actorID, UserLabel: actorName,
			Action: "maintenance_on", Summary: "发布维护公告: " + msg,
		})
		writeJSON(w, http.StatusOK, map[string]any{"ok": true, "message": "已发布维护公告"})

	case "maintenance_off":
		s.maintenance.Store("")
		_ = s.Store.WriteSetting("maintenance", "")
		s.Store.AppendAudit(storage.AuditLog{
			Level: "info", Category: "ops", UserID: actorID, UserLabel: actorName,
			Action: "maintenance_off", Summary: "撤回维护公告",
		})
		writeJSON(w, http.StatusOK, map[string]any{"ok": true, "message": "已撤回维护公告"})

	case "refresh_hashes":
		go func() {
			n, err := s.Hashes.RefreshAll()
			summary := fmt.Sprintf("同步哈希表完成：%d 个文件", n)
			if err != nil {
				summary += "（部分报错: " + err.Error() + "）"
			}
			s.Store.AppendAudit(storage.AuditLog{
				Level: "info", Category: "hashes", UserID: actorID, UserLabel: actorName,
				Action: "refresh_hashes", Summary: summary,
			})
		}()
		writeJSON(w, http.StatusOK, map[string]any{"ok": true, "message": "已在后台启动哈希表镜像同步"})

	case "flush_cache":
		if err := s.Hashes.FlushCache(); err != nil {
			failJSON(w, http.StatusInternalServerError, "清理缓存失败: "+err.Error())
			return
		}
		s.Store.AppendAudit(storage.AuditLog{
			Level: "warn", Category: "hashes", UserID: actorID, UserLabel: actorName,
			Action: "flush_cache", Summary: "清空服务端哈希表缓存",
		})
		writeJSON(w, http.StatusOK, map[string]any{"ok": true, "message": "已清空服务端哈希表缓存"})

	case "logs":
		logs := s.Store.QueryAudit(req.InputValue, 120)
		writeJSON(w, http.StatusOK, map[string]any{
			"ok":               true,
			"viewer_title":     "符文藏馆 RuneterraVault 审计日志",
			"total":            len(logs),
			"filter_query":     req.InputValue,
			"filter_action_id": "logs",
			"export_action_id": "export_logs",
			"logs":             logs,
		})

	case "export_logs":
		logs := s.Store.QueryAudit(req.InputValue, 500)
		raw, _ := json.MarshalIndent(logs, "", "  ")
		writeJSON(w, http.StatusOK, map[string]any{
			"ok":                true,
			"download_filename": fmt.Sprintf("runeterravault-audit-%s.json", time.Now().Format("20060102-150405")),
			"download_mime":     "application/json",
			"download_content":  string(raw),
		})

	case "restart":
		s.Store.AppendAudit(storage.AuditLog{
			Level: "warn", Category: "ops", UserID: actorID, UserLabel: actorName,
			Action: "restart", Summary: "管理员通过 Holos 触发平滑重启",
		})
		writeJSON(w, http.StatusOK, map[string]any{"ok": true, "message": "服务正在平滑重启"})
		select {
		case s.Restart <- struct{}{}:
		default:
		}

	default:
		failJSON(w, http.StatusBadRequest, "未知的管理操作")
	}
}
