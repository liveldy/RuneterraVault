package holos

import (
	"bytes"
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"net/http"
	"strings"
	"time"
)

type Client struct {
	Origin   string
	ClientID string
	Secret   string
	HTTP     *http.Client
}

type Identity struct {
	Active   bool     `json:"active"`
	Sub      string   `json:"sub"`
	Username string   `json:"username"`
	Status   string   `json:"status"`
	IsAdmin  bool     `json:"is_admin"`
	Roles    []string `json:"roles"`
	ClientID string   `json:"client_id"`
}

func (c *Client) httpClient() *http.Client {
	if c.HTTP != nil {
		return c.HTTP
	}
	return &http.Client{Timeout: 8 * time.Second}
}

func (c *Client) PostJSON(ctx context.Context, path string, body any, bearer string, out any) error {
	payload, err := json.Marshal(body)
	if err != nil {
		return err
	}
	url := strings.TrimRight(c.Origin, "/") + path
	req, err := http.NewRequestWithContext(ctx, http.MethodPost, url, bytes.NewReader(payload))
	if err != nil {
		return err
	}
	req.Header.Set("Content-Type", "application/json")
	if bearer != "" {
		req.Header.Set("Authorization", "Bearer "+bearer)
	}
	resp, err := c.httpClient().Do(req)
	if err != nil {
		return errors.New("无法连接 Holos 认证中心")
	}
	defer resp.Body.Close()
	if resp.StatusCode < 200 || resp.StatusCode >= 300 {
		return fmt.Errorf("Holos 接口响应异常 (%d)", resp.StatusCode)
	}
	if out == nil {
		_, _ = io.Copy(io.Discard, io.LimitReader(resp.Body, 1<<20))
		return nil
	}
	return json.NewDecoder(io.LimitReader(resp.Body, 1<<20)).Decode(out)
}

func (c *Client) Introspect(ctx context.Context, token string) (Identity, error) {
	var id Identity
	if c.ClientID == "" || c.Secret == "" {
		return id, errors.New("服务端尚未配置 Holos 接入凭证")
	}
	err := c.PostJSON(ctx, "/oauth2/introspect", map[string]string{
		"token":         token,
		"client_id":     c.ClientID,
		"client_secret": c.Secret,
	}, "", &id)
	if err != nil {
		return id, err
	}
	if !id.Active || id.Sub == "" || id.ClientID != c.ClientID || (id.Status != "" && id.Status != "active" && id.Status != "normal") {
		return id, errors.New("账号凭证无效或账号受限")
	}
	return id, nil
}
