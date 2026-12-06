package server

import (
	"bytes"
	"encoding/json"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"testing"

	"runeterravault/internal/holos"
)

func newTestServer(t *testing.T) (*Server, string) {
	t.Helper()
	tmp := t.TempDir()
	relDir := filepath.Join(tmp, "releases")
	hashDir := filepath.Join(tmp, "hashes")
	if err := os.MkdirAll(relDir, 0o755); err != nil {
		t.Fatal(err)
	}
	if err := os.MkdirAll(hashDir, 0o755); err != nil {
		t.Fatal(err)
	}
	_ = os.WriteFile(filepath.Join(relDir, "RuneterraVault-Setup-1.0.0.exe"), []byte("MZ-TEST-INSTALLER"), 0o644)
	_ = os.WriteFile(filepath.Join(hashDir, "hashes.game.txt.0"), []byte("1234567890abcdef data/test.bin\n"), 0o644)

	holosMock := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if r.URL.Path == "/oauth2/introspect" {
			var body map[string]string
			_ = json.NewDecoder(r.Body).Decode(&body)
			if body["token"] == "valid-token" {
				_ = json.NewEncoder(w).Encode(holos.Identity{
					Active:   true,
					Sub:      "user-001",
					Username: "tester",
					Status:   "active",
					ClientID: "rv-client",
				})
				return
			}
			if body["token"] == "admin-token" {
				_ = json.NewEncoder(w).Encode(holos.Identity{
					Active:   true,
					Sub:      "admin-001",
					Username: "holos-admin",
					Status:   "active",
					IsAdmin:  true,
					Role:     "top_admin",
					ClientID: "rv-client",
				})
				return
			}
			_ = json.NewEncoder(w).Encode(holos.Identity{Active: false})
			return
		}
		http.NotFound(w, r)
	}))
	t.Cleanup(holosMock.Close)

	srv, err := New(Config{
		Port:       4015,
		DataDir:    filepath.Join(tmp, "data"),
		ReleaseDir: relDir,
		HashDir:    hashDir,
		Holos: holos.Client{
			Origin:   holosMock.URL,
			ClientID: "rv-client",
			Secret:   "rv-secret",
		},
	})
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = srv.Close() })
	return srv, tmp
}

func TestHealthVersionModulesAndPortal(t *testing.T) {
	srv, _ := newTestServer(t)

	for _, tc := range []struct {
		path string
		want int
	}{
		{"/api/health", 200},
		{"/api/v1/version", 200},
		{"/api/v1/modules", 200},
		{"/api/v1/lol/hashes/manifest", 200},
		{"/api/v1/lol/hashes/hashes.game.txt.0", 200},
		{"/api/v1/lol/hashes/invalid_file.txt", 400},
		{"/api/v1/nonexistent", 404},
		{"/api/v1/releases/RuneterraVault-Setup-1.0.0.exe", 200},
		{"/api/v1/releases/missing.exe", 404},
		{"/api/v1/meta/champion", 400},
		{"/api/v1/meta/summoner", 400},
		{"/api/v1/meta/img?u=https://evil.example.org/x.png", 403},
		{"/", 200},
		{"/portal", 302},
		{"/portal/", 200},
	} {
		req := httptest.NewRequest(http.MethodGet, tc.path, nil)
		rec := httptest.NewRecorder()
		srv.Handler.ServeHTTP(rec, req)
		if rec.Code != tc.want {
			t.Fatalf("GET %s = %d, want %d (body=%s)", tc.path, rec.Code, tc.want, rec.Body.String())
		}
	}

	reqMod := httptest.NewRequest(http.MethodGet, "/api/v1/modules", nil)
	recMod := httptest.NewRecorder()
	srv.Handler.ServeHTTP(recMod, reqMod)
	var modResp struct {
		Modules []ModuleDescriptor `json:"modules"`
	}
	if err := json.Unmarshal(recMod.Body.Bytes(), &modResp); err != nil || len(modResp.Modules) != 5 {
		t.Fatalf("expected 5 ordered modules, got err=%v mods=%+v", err, modResp.Modules)
	}
	if modResp.Modules[0].Name != "数据" || modResp.Modules[1].Name != "资源" || modResp.Modules[2].Name != "赛事" || modResp.Modules[3].Name != "影片" || modResp.Modules[4].Name != "工具" {
		t.Fatalf("unexpected module order: %+v", modResp.Modules)
	}

	reqTools := httptest.NewRequest(http.MethodGet, "/api/v1/tools/list", nil)
	recTools := httptest.NewRecorder()
	srv.Handler.ServeHTTP(recTools, reqTools)
	if recTools.Code != http.StatusOK || !bytes.Contains(recTools.Body.Bytes(), []byte("s19-mixer")) || !bytes.Contains(recTools.Body.Bytes(), []byte("match-scout")) {
		t.Fatalf("unexpected /api/v1/tools/list response: code=%d body=%s", recTools.Code, recTools.Body.String())
	}
}

func TestAuthenticatedTranscriptsAndPresets(t *testing.T) {
	srv, _ := newTestServer(t)

	// Unauthenticated write rejected
	req := httptest.NewRequest(http.MethodPut, "/api/v1/transcripts/tr1", bytes.NewBufferString(`{"wemId":"111","text":"hi"}`))
	rec := httptest.NewRecorder()
	srv.Handler.ServeHTTP(rec, req)
	if rec.Code != http.StatusUnauthorized {
		t.Fatalf("unauth status = %d, want 401", rec.Code)
	}

	// Authenticated transcript save & public search
	payload := `{"champion":"Ahri","skin":"Base","locale":"zh_CN","eventName":"Play_vo_Ahri_Move3D","wemId":"1181676615","text":"我们走吧","language":"zh","model":"base","shared":true}`
	req = httptest.NewRequest(http.MethodPut, "/api/v1/transcripts/ahri_1181676615", bytes.NewBufferString(payload))
	req.Header.Set("Authorization", "Bearer valid-token")
	rec = httptest.NewRecorder()
	srv.Handler.ServeHTTP(rec, req)
	if rec.Code != http.StatusOK {
		t.Fatalf("put transcript = %d (%s)", rec.Code, rec.Body.String())
	}

	req = httptest.NewRequest(http.MethodGet, "/api/v1/transcripts/public?champion=Ahri&q=走吧", nil)
	rec = httptest.NewRecorder()
	srv.Handler.ServeHTTP(rec, req)
	if rec.Code != http.StatusOK || !bytes.Contains(rec.Body.Bytes(), []byte("1181676615")) {
		t.Fatalf("public search unexpected: %d %s", rec.Code, rec.Body.String())
	}

	// Preset CRUD with optimistic revision
	req = httptest.NewRequest(http.MethodPut, "/api/v1/presets/vo_cn", bytes.NewBufferString(`{"name":"中文语音+字幕","config":{"audio":"mp3","transcribe":true}}`))
	req.Header.Set("Authorization", "Bearer valid-token")
	rec = httptest.NewRecorder()
	srv.Handler.ServeHTTP(rec, req)
	if rec.Code != http.StatusOK {
		t.Fatalf("put preset = %d (%s)", rec.Code, rec.Body.String())
	}

	// Holos action callback security
	srv.connection = Connection{CallbackToken: "cb-secret"}
	req = httptest.NewRequest(http.MethodPost, "/api/holos/actions", bytes.NewBufferString(`{"action_id":"maintenance_on","input_value":"测试公告"}`))
	req.Header.Set("X-Holos-Callback-Token", "wrong")
	rec = httptest.NewRecorder()
	srv.Handler.ServeHTTP(rec, req)
	if rec.Code != http.StatusUnauthorized {
		t.Fatalf("bad callback token = %d", rec.Code)
	}

	req = httptest.NewRequest(http.MethodPost, "/api/holos/actions", bytes.NewBufferString(`{"action_id":"maintenance_on","input_value":"测试公告"}`))
	req.Header.Set("X-Holos-Callback-Token", "cb-secret")
	rec = httptest.NewRecorder()
	srv.Handler.ServeHTTP(rec, req)
	if rec.Code != http.StatusOK {
		t.Fatalf("valid callback = %d (%s)", rec.Code, rec.Body.String())
	}
	if srv.maintenance.Load() != "测试公告" {
		t.Fatalf("maintenance not updated: %v", srv.maintenance.Load())
	}

	// Authenticated per-account voice notes batch upsert, filter, and delete
	notesPayload := `{"items":[{"id":"ahri_zh_cn_1181676615","champion":"Ahri","skin":"Skin 0","locale":"zh_CN","eventName":"Play_vo_Ahri_Move3D","wemId":"1181676615","note":"狐狸出场台词备注","source":"whisper"}]}`
	req = httptest.NewRequest(http.MethodPut, "/api/v1/lol/notes", bytes.NewBufferString(notesPayload))
	req.Header.Set("Authorization", "Bearer valid-token")
	rec = httptest.NewRecorder()
	srv.Handler.ServeHTTP(rec, req)
	if rec.Code != http.StatusOK || !bytes.Contains(rec.Body.Bytes(), []byte("狐狸出场台词备注")) {
		t.Fatalf("put notes failed: %d %s", rec.Code, rec.Body.String())
	}

	req = httptest.NewRequest(http.MethodGet, "/api/v1/lol/notes?champion=Ahri", nil)
	req.Header.Set("Authorization", "Bearer valid-token")
	rec = httptest.NewRecorder()
	srv.Handler.ServeHTTP(rec, req)
	if rec.Code != http.StatusOK || !bytes.Contains(rec.Body.Bytes(), []byte("1181676615")) {
		t.Fatalf("list notes failed: %d %s", rec.Code, rec.Body.String())
	}

	req = httptest.NewRequest(http.MethodDelete, "/api/v1/lol/notes/ahri_zh_cn_1181676615", nil)
	req.Header.Set("Authorization", "Bearer valid-token")
	rec = httptest.NewRecorder()
	srv.Handler.ServeHTTP(rec, req)
	if rec.Code != http.StatusOK {
		t.Fatalf("delete note failed: %d %s", rec.Code, rec.Body.String())
	}

	// Modules endpoint exposes renamed 资源 & new 赛事 module
	req = httptest.NewRequest(http.MethodGet, "/api/v1/modules", nil)
	rec = httptest.NewRecorder()
	srv.Handler.ServeHTTP(rec, req)
	if rec.Code != http.StatusOK || !bytes.Contains(rec.Body.Bytes(), []byte(`"name":"数据"`)) || !bytes.Contains(rec.Body.Bytes(), []byte(`"name":"资源"`)) || !bytes.Contains(rec.Body.Bytes(), []byte(`"name":"赛事"`)) {
		t.Fatalf("unexpected /api/v1/modules response: %d %s", rec.Code, rec.Body.String())
	}

	// Image proxy burst allowance does not exhaust API read budget (regression test for startup preload 429)
	for i := 0; i < 320; i++ {
		if !srv.allowIP("198.51.100.10", "/api/v1/meta/img", http.MethodGet) {
			t.Fatalf("image proxy bucket unexpectedly throttled at request #%d", i+1)
		}
	}
	if !srv.allowIP("198.51.100.10", "/api/v1/meta/champion", http.MethodGet) {
		t.Fatalf("API read bucket was starved by image proxy traffic")
	}

	// Tools catalog (4 tools incl. quotes & pet) + Pet catalog
	req = httptest.NewRequest(http.MethodGet, "/api/v1/tools/list", nil)
	rec = httptest.NewRecorder()
	srv.Handler.ServeHTTP(rec, req)
	if rec.Code != http.StatusOK || !bytes.Contains(rec.Body.Bytes(), []byte(`"id":"quotes"`)) || !bytes.Contains(rec.Body.Bytes(), []byte(`"id":"pet"`)) {
		t.Fatalf("unexpected tools list: %d %s", rec.Code, rec.Body.String())
	}

	req = httptest.NewRequest(http.MethodGet, "/api/v1/tools/pets/catalog", nil)
	rec = httptest.NewRecorder()
	srv.Handler.ServeHTTP(rec, req)
	if rec.Code != http.StatusOK || !bytes.Contains(rec.Body.Bytes(), []byte("petchibigwen")) || !bytes.Contains(rec.Body.Bytes(), []byte("petchibiahri")) {
		t.Fatalf("unexpected pets catalog: %d %s", rec.Code, rec.Body.String())
	}

	// Quotes read + non-admin rejection + Holos admin create/update/delete
	req = httptest.NewRequest(http.MethodGet, "/api/v1/tools/quotes?q=阿狸", nil)
	rec = httptest.NewRecorder()
	srv.Handler.ServeHTTP(rec, req)
	if rec.Code != http.StatusOK || !bytes.Contains(rec.Body.Bytes(), []byte(`"canEdit":false`)) || !bytes.Contains(rec.Body.Bytes(), []byte("九尾妖狐")) {
		t.Fatalf("unexpected quotes public list: %d %s", rec.Code, rec.Body.String())
	}

	// Regular user cannot create/edit/delete quotes
	req = httptest.NewRequest(http.MethodPost, "/api/v1/tools/quotes", bytes.NewBufferString(`{"championId":"103","championAlias":"Ahri","championName":"阿狸","category":"经典台词","text":"测试台词"}`))
	req.Header.Set("Authorization", "Bearer valid-token")
	rec = httptest.NewRecorder()
	srv.Handler.ServeHTTP(rec, req)
	if rec.Code != http.StatusForbidden {
		t.Fatalf("expected 403 for non-admin quote post, got %d (%s)", rec.Code, rec.Body.String())
	}

	// Admin check + CRUD
	req = httptest.NewRequest(http.MethodGet, "/api/v1/auth/me", nil)
	req.Header.Set("Authorization", "Bearer admin-token")
	rec = httptest.NewRecorder()
	srv.Handler.ServeHTTP(rec, req)
	if rec.Code != http.StatusOK || !bytes.Contains(rec.Body.Bytes(), []byte(`"isAdmin":true`)) {
		t.Fatalf("expected isAdmin true for admin token: %d %s", rec.Code, rec.Body.String())
	}

	req = httptest.NewRequest(http.MethodPost, "/api/v1/tools/quotes", bytes.NewBufferString(`{"id":"q-custom-1","championId":"103","championAlias":"Ahri","championName":"阿狸","category":"经典台词","text":"管理员新增测试语录"}`))
	req.Header.Set("Authorization", "Bearer admin-token")
	rec = httptest.NewRecorder()
	srv.Handler.ServeHTTP(rec, req)
	if rec.Code != http.StatusOK || !bytes.Contains(rec.Body.Bytes(), []byte("管理员新增测试语录")) {
		t.Fatalf("admin create quote failed: %d %s", rec.Code, rec.Body.String())
	}

	req = httptest.NewRequest(http.MethodPut, "/api/v1/tools/quotes/q-custom-1", bytes.NewBufferString(`{"championId":"103","championAlias":"Ahri","championName":"阿狸","category":"经典台词","text":"管理员修改后语录"}`))
	req.Header.Set("Authorization", "Bearer admin-token")
	rec = httptest.NewRecorder()
	srv.Handler.ServeHTTP(rec, req)
	if rec.Code != http.StatusOK || !bytes.Contains(rec.Body.Bytes(), []byte("管理员修改后语录")) {
		t.Fatalf("admin update quote failed: %d %s", rec.Code, rec.Body.String())
	}

	req = httptest.NewRequest(http.MethodDelete, "/api/v1/tools/quotes/q-custom-1", nil)
	req.Header.Set("Authorization", "Bearer admin-token")
	rec = httptest.NewRecorder()
	srv.Handler.ServeHTTP(rec, req)
	if rec.Code != http.StatusOK {
		t.Fatalf("admin delete quote failed: %d %s", rec.Code, rec.Body.String())
	}
}
