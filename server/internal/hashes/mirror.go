package hashes

import (
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"net/http"
	"os"
	"path/filepath"
	"regexp"
	"sort"
	"strings"
	"sync"
	"time"
)

var validHashName = regexp.MustCompile(`^(hashes\.game\.txt(\.[0-9]+)?|hashes\.lcu\.txt|hashes\.binentries\.txt|hashes\.binfields\.txt|hashes\.bintypes\.txt|hashes\.binhashes\.txt)$`)

var cdragonFiles = []string{
	"hashes.game.txt.0",
	"hashes.game.txt.1",
	"hashes.game.txt.2",
	"hashes.game.txt.3",
	"hashes.game.txt.4",
	"hashes.game.txt.5",
	"hashes.game.txt.6",
	"hashes.game.txt.7",
	"hashes.game.txt.8",
	"hashes.lcu.txt",
	"hashes.binentries.txt",
	"hashes.binfields.txt",
	"hashes.bintypes.txt",
	"hashes.binhashes.txt",
}

type FileMeta struct {
	Name      string `json:"name"`
	Size      int64  `json:"size"`
	SHA256    string `json:"sha256"`
	UpdatedAt string `json:"updatedAt"`
}

type Mirror struct {
	Dir    string
	HTTP   *http.Client
	mu     sync.Mutex
	locked map[string]*sync.Mutex
}

func NewMirror(dir string) (*Mirror, error) {
	if err := os.MkdirAll(dir, 0o755); err != nil {
		return nil, err
	}
	return &Mirror{
		Dir:    dir,
		HTTP:   &http.Client{Timeout: 120 * time.Second},
		locked: map[string]*sync.Mutex{},
	}, nil
}

func (m *Mirror) fileLock(name string) *sync.Mutex {
	m.mu.Lock()
	defer m.mu.Unlock()
	l := m.locked[name]
	if l == nil {
		l = &sync.Mutex{}
		m.locked[name] = l
	}
	return l
}

func IsValidName(name string) bool {
	return validHashName.MatchString(name)
}

func (m *Mirror) Manifest() []FileMeta {
	items := make([]FileMeta, 0, len(cdragonFiles))
	for _, name := range cdragonFiles {
		p := filepath.Join(m.Dir, name)
		info, err := os.Stat(p)
		if err != nil || info.IsDir() {
			items = append(items, FileMeta{Name: name})
			continue
		}
		meta := FileMeta{
			Name:      name,
			Size:      info.Size(),
			UpdatedAt: info.ModTime().UTC().Format(time.RFC3339),
		}
		if sum, err := os.ReadFile(p + ".sha256"); err == nil {
			meta.SHA256 = strings.TrimSpace(string(sum))
		}
		items = append(items, meta)
	}
	sort.Slice(items, func(i, j int) bool { return items[i].Name < items[j].Name })
	return items
}

func (m *Mirror) ResolveOrFetch(name string) (string, error) {
	if !IsValidName(name) {
		return "", errors.New("unsupported hash table filename")
	}
	lock := m.fileLock(name)
	lock.Lock()
	defer lock.Unlock()

	target := filepath.Join(m.Dir, name)
	if info, err := os.Stat(target); err == nil && info.Size() > 0 && time.Since(info.ModTime()) < 7*24*time.Hour {
		return target, nil
	}

	if err := m.fetchFromUpstream(name, target); err != nil {
		if info, statErr := os.Stat(target); statErr == nil && info.Size() > 0 {
			return target, nil
		}
		return "", err
	}
	return target, nil
}

func (m *Mirror) RefreshAll() (int, error) {
	refreshed := 0
	var lastErr error
	for _, name := range cdragonFiles {
		lock := m.fileLock(name)
		lock.Lock()
		err := m.fetchFromUpstream(name, filepath.Join(m.Dir, name))
		lock.Unlock()
		if err != nil {
			lastErr = err
		} else {
			refreshed++
		}
	}
	return refreshed, lastErr
}

func (m *Mirror) FlushCache() error {
	m.mu.Lock()
	defer m.mu.Unlock()
	entries, err := os.ReadDir(m.Dir)
	if err != nil {
		return err
	}
	for _, e := range entries {
		if !e.IsDir() {
			_ = os.Remove(filepath.Join(m.Dir, e.Name()))
		}
	}
	return nil
}

func (m *Mirror) fetchFromUpstream(name, target string) error {
	urls := []string{
		"https://raw.communitydragon.org/data/hashes/lol/" + name,
		"https://raw.githubusercontent.com/CommunityDragon/Data/master/hashes/lol/" + name,
	}
	var lastErr error
	for _, u := range urls {
		req, err := http.NewRequest(http.MethodGet, u, nil)
		if err != nil {
			lastErr = err
			continue
		}
		req.Header.Set("User-Agent", "RuneterraVault-Server/1.0.0")
		resp, err := m.HTTP.Do(req)
		if err != nil {
			lastErr = err
			continue
		}
		if resp.StatusCode != http.StatusOK {
			_ = resp.Body.Close()
			lastErr = fmt.Errorf("upstream %s returned %d", u, resp.StatusCode)
			continue
		}
		tmp := target + ".tmp"
		f, err := os.Create(tmp)
		if err != nil {
			_ = resp.Body.Close()
			return err
		}
		h := sha256.New()
		n, copyErr := io.Copy(io.MultiWriter(f, h), io.LimitReader(resp.Body, 256<<20))
		_ = resp.Body.Close()
		closeErr := f.Close()
		if copyErr != nil || closeErr != nil || n == 0 {
			_ = os.Remove(tmp)
			if copyErr != nil {
				lastErr = copyErr
			} else if closeErr != nil {
				lastErr = closeErr
			} else {
				lastErr = errors.New("empty upstream response")
			}
			continue
		}
		if err := os.Rename(tmp, target); err != nil {
			_ = os.Remove(tmp)
			return err
		}
		sum := hex.EncodeToString(h.Sum(nil))
		_ = os.WriteFile(target+".sha256", []byte(sum+"\n"), 0o644)
		return nil
	}
	return lastErr
}

// AvailableSummary returns count of cached hash files and total cached bytes.
func (m *Mirror) AvailableSummary() (cached int, totalBytes int64) {
	for _, item := range m.Manifest() {
		if item.Size > 0 {
			cached++
			totalBytes += item.Size
		}
	}
	return
}

func (m *Mirror) MarshalManifest() ([]byte, error) {
	return json.Marshal(map[string]any{
		"ok":    true,
		"files": m.Manifest(),
	})
}
