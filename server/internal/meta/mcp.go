package meta

import (
	"bufio"
	"bytes"
	"context"
	"encoding/json"
	"fmt"
	"io"
	"net/http"
	"strconv"
	"strings"
	"sync"
	"unicode"
)

// mcpClient communicates with OP.GG's Streamable HTTP MCP server (opgginc/opgg-mcp)
// and translates both JSON and OP.GG TONL dataclass payloads into uniform maps/slices.
type mcpClient struct {
	endpoint string
	client   *http.Client

	mu        sync.Mutex
	sessionID string
	reqSeq    int64
}

func newMCPClient(endpoint string, client *http.Client) *mcpClient {
	if strings.TrimSpace(endpoint) == "" {
		endpoint = defaultOpggMCPURL
	}
	return &mcpClient{
		endpoint: strings.TrimRight(endpoint, "/"),
		client:   client,
		reqSeq:   1,
	}
}

func (m *mcpClient) nextID() int64 {
	m.mu.Lock()
	defer m.mu.Unlock()
	m.reqSeq++
	return m.reqSeq
}

func (m *mcpClient) getSession(ctx context.Context) string {
	m.mu.Lock()
	sid := m.sessionID
	m.mu.Unlock()
	if sid != "" {
		return sid
	}
	payload := map[string]any{
		"jsonrpc": "2.0",
		"id":      m.nextID(),
		"method":  "initialize",
		"params": map[string]any{
			"protocolVersion": "2024-11-05",
			"capabilities":    map[string]any{},
			"clientInfo":      map[string]string{"name": "RuneterraVault", "version": "1.0.0"},
		},
	}
	_, newSID, err := m.postRPC(ctx, payload, "")
	if err == nil && newSID != "" {
		m.mu.Lock()
		m.sessionID = newSID
		m.mu.Unlock()
	}
	return newSID
}

func (m *mcpClient) CallTool(ctx context.Context, toolName string, args map[string]any) (any, error) {
	if args == nil {
		args = map[string]any{}
	}
	if _, ok := args["client_app"]; !ok {
		args["client_app"] = "RuneterraVault/1.0.0"
	}

	sid := m.getSession(ctx)
	payload := map[string]any{
		"jsonrpc": "2.0",
		"id":      m.nextID(),
		"method":  "tools/call",
		"params": map[string]any{
			"name":      toolName,
			"arguments": args,
		},
	}
	raw, _, err := m.postRPC(ctx, payload, sid)
	if err != nil && sid != "" {
		// Retry once with a fresh session if upstream evicted session ID
		m.mu.Lock()
		m.sessionID = ""
		m.mu.Unlock()
		sid = m.getSession(ctx)
		raw, _, err = m.postRPC(ctx, payload, sid)
	}
	if err != nil {
		return nil, err
	}

	var rpcResp struct {
		Error *struct {
			Code    int    `json:"code"`
			Message string `json:"message"`
		} `json:"error"`
		Result *struct {
			IsError bool `json:"isError"`
			Content []struct {
				Type string `json:"type"`
				Text string `json:"text"`
			} `json:"content"`
		} `json:"result"`
	}
	if err := json.Unmarshal(raw, &rpcResp); err != nil {
		return nil, fmt.Errorf("decode mcp json-rpc: %w", err)
	}
	if rpcResp.Error != nil {
		return nil, fmt.Errorf("mcp error %d: %s", rpcResp.Error.Code, rpcResp.Error.Message)
	}
	if rpcResp.Result == nil || len(rpcResp.Result.Content) == 0 {
		return nil, fmt.Errorf("empty mcp result for %s", toolName)
	}
	txt := rpcResp.Result.Content[0].Text
	if rpcResp.Result.IsError {
		return nil, fmt.Errorf("mcp tool %s error: %s", toolName, txt)
	}
	return ParseMCPPayload(txt)
}

func (m *mcpClient) postRPC(ctx context.Context, payload any, sid string) ([]byte, string, error) {
	bodyBytes, err := json.Marshal(payload)
	if err != nil {
		return nil, "", err
	}
	req, err := http.NewRequestWithContext(ctx, http.MethodPost, m.endpoint, bytes.NewReader(bodyBytes))
	if err != nil {
		return nil, "", err
	}
	req.Header.Set("Content-Type", "application/json")
	req.Header.Set("Accept", "application/json, text/event-stream")
	req.Header.Set("User-Agent", "RuneterraVault/1.0.0")
	if sid != "" {
		req.Header.Set("Mcp-Session-Id", sid)
	}

	resp, err := m.client.Do(req)
	if err != nil {
		return nil, "", err
	}
	defer resp.Body.Close()

	newSID := resp.Header.Get("Mcp-Session-Id")
	b, err := io.ReadAll(io.LimitReader(resp.Body, 8<<20))
	if err != nil {
		return nil, newSID, err
	}
	if resp.StatusCode < 200 || resp.StatusCode >= 300 {
		return nil, newSID, fmt.Errorf("mcp http %d: %s", resp.StatusCode, strings.TrimSpace(string(b)))
	}

	// Handle SSE event-stream responses if upstream streams data lines
	if strings.Contains(resp.Header.Get("Content-Type"), "text/event-stream") {
		sc := bufio.NewScanner(bytes.NewReader(b))
		var lastData []byte
		for sc.Scan() {
			ln := sc.Text()
			if strings.HasPrefix(ln, "data:") {
				lastData = []byte(strings.TrimSpace(strings.TrimPrefix(ln, "data:")))
			}
		}
		if len(lastData) > 0 {
			b = lastData
		}
	}
	return b, newSID, nil
}

// ParseMCPPayload decodes either JSON text or OP.GG's class-header + constructor TONL text.
func ParseMCPPayload(text string) (any, error) {
	trim := strings.TrimSpace(text)
	if trim == "" {
		return map[string]any{}, nil
	}
	if trim[0] == '{' || trim[0] == '[' {
		var out any
		if err := json.Unmarshal([]byte(trim), &out); err != nil {
			return nil, err
		}
		return out, nil
	}

	schemas := map[string][]string{}
	lines := strings.Split(trim, "\n")
	idx := 0
	for idx < len(lines) {
		ln := strings.TrimSpace(lines[idx])
		if ln == "" {
			idx++
			break
		}
		if strings.HasPrefix(ln, "class ") {
			rest := strings.TrimPrefix(ln, "class ")
			if colon := strings.IndexByte(rest, ':'); colon > 0 {
				clsName := strings.TrimSpace(rest[:colon])
				fieldRaw := strings.TrimSpace(rest[colon+1:])
				fields := strings.Split(fieldRaw, ",")
				for i := range fields {
					fields[i] = strings.TrimSpace(fields[i])
				}
				schemas[clsName] = fields
			}
			idx++
			continue
		}
		break
	}

	expr := strings.TrimSpace(strings.Join(lines[idx:], "\n"))
	if expr == "" {
		return map[string]any{}, nil
	}
	p := &tonlParser{src: expr, schemas: schemas}
	val, err := p.parseValue()
	if err != nil {
		return nil, fmt.Errorf("parse tonl: %w", err)
	}
	return val, nil
}

type tonlParser struct {
	src     string
	pos     int
	schemas map[string][]string
}

func (p *tonlParser) skipWS() {
	for p.pos < len(p.src) {
		c := p.src[p.pos]
		if c == ' ' || c == '\t' || c == '\r' || c == '\n' {
			p.pos++
		} else {
			break
		}
	}
}

func (p *tonlParser) parseValue() (any, error) {
	p.skipWS()
	if p.pos >= len(p.src) {
		return nil, fmt.Errorf("unexpected eof at %d", p.pos)
	}
	ch := p.src[p.pos]
	switch ch {
	case '[':
		return p.parseList()
	case '"':
		return p.parseString()
	case '{':
		// Rare embedded JSON object
		start := p.pos
		depth := 0
		inStr := false
		esc := false
		for p.pos < len(p.src) {
			c := p.src[p.pos]
			p.pos++
			if esc {
				esc = false
				continue
			}
			if c == '\\' && inStr {
				esc = true
				continue
			}
			if c == '"' {
				inStr = !inStr
				continue
			}
			if inStr {
				continue
			}
			if c == '{' {
				depth++
			} else if c == '}' {
				depth--
				if depth == 0 {
					var obj any
					if err := json.Unmarshal([]byte(p.src[start:p.pos]), &obj); err != nil {
						return p.src[start:p.pos], nil
					}
					return obj, nil
				}
			}
		}
		return nil, fmt.Errorf("unterminated map at %d", start)
	}

	if ch == '-' || (ch >= '0' && ch <= '9') {
		return p.parseNumber()
	}

	ident := p.readIdent()
	if ident == "" {
		return nil, fmt.Errorf("unexpected token '%c' at %d", ch, p.pos)
	}
	p.skipWS()
	if p.pos < len(p.src) && p.src[p.pos] == '(' {
		return p.parseStruct(ident)
	}
	switch ident {
	case "true":
		return true, nil
	case "false":
		return false, nil
	case "null", "nil", "None":
		return nil, nil
	default:
		return ident, nil
	}
}

func (p *tonlParser) readIdent() string {
	start := p.pos
	for p.pos < len(p.src) {
		r := rune(p.src[p.pos])
		if unicode.IsLetter(r) || unicode.IsDigit(r) || r == '_' {
			p.pos++
		} else {
			break
		}
	}
	return p.src[start:p.pos]
}

func (p *tonlParser) parseString() (string, error) {
	start := p.pos
	p.pos++ // skip opening "
	for p.pos < len(p.src) {
		c := p.src[p.pos]
		if c == '\\' {
			p.pos += 2
			continue
		}
		if c == '"' {
			p.pos++
			raw := p.src[start:p.pos]
			var s string
			if err := json.Unmarshal([]byte(raw), &s); err == nil {
				return s, nil
			}
			if unq, err := strconv.Unquote(raw); err == nil {
				return unq, nil
			}
			return raw[1 : len(raw)-1], nil
		}
		p.pos++
	}
	return "", fmt.Errorf("unterminated string at %d", start)
}

func (p *tonlParser) parseNumber() (any, error) {
	start := p.pos
	if p.src[p.pos] == '-' {
		p.pos++
	}
	isFloat := false
	for p.pos < len(p.src) {
		c := p.src[p.pos]
		if c >= '0' && c <= '9' {
			p.pos++
		} else if c == '.' || c == 'e' || c == 'E' || c == '+' || c == '-' {
			if c == '.' || c == 'e' || c == 'E' {
				isFloat = true
			}
			p.pos++
		} else {
			break
		}
	}
	tok := p.src[start:p.pos]
	if isFloat {
		f, err := strconv.ParseFloat(tok, 64)
		return f, err
	}
	i, err := strconv.ParseInt(tok, 10, 64)
	if err != nil {
		return strconv.ParseFloat(tok, 64)
	}
	return float64(i), nil // uniform float64 matching encoding/json interface{} numbers
}

func (p *tonlParser) parseList() ([]any, error) {
	p.pos++ // skip '['
	out := []any{}
	for {
		p.skipWS()
		if p.pos >= len(p.src) {
			return out, nil
		}
		if p.src[p.pos] == ']' {
			p.pos++
			return out, nil
		}
		val, err := p.parseValue()
		if err != nil {
			return nil, err
		}
		out = append(out, val)
		p.skipWS()
		if p.pos < len(p.src) && p.src[p.pos] == ',' {
			p.pos++
		}
	}
}

func (p *tonlParser) parseStruct(cls string) (map[string]any, error) {
	p.pos++ // skip '('
	vals := []any{}
	for {
		p.skipWS()
		if p.pos >= len(p.src) {
			break
		}
		if p.src[p.pos] == ')' {
			p.pos++
			break
		}
		v, err := p.parseValue()
		if err != nil {
			return nil, err
		}
		vals = append(vals, v)
		p.skipWS()
		if p.pos < len(p.src) && p.src[p.pos] == ',' {
			p.pos++
		}
	}
	fields := p.schemas[cls]
	obj := make(map[string]any, len(vals))
	for i, v := range vals {
		if i < len(fields) && fields[i] != "" {
			obj[fields[i]] = v
		} else {
			obj[fmt.Sprintf("arg_%d", i)] = v
		}
	}
	return obj, nil
}
