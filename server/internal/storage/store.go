package storage

import (
	"bytes"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"errors"
	"os"
	"path/filepath"
	"sort"
	"strings"
	"time"

	bolt "go.etcd.io/bbolt"
)

var (
	ErrNotFound = errors.New("record not found")
	ErrConflict = errors.New("record revision conflict")
)

type Preset struct {
	ID          string          `json:"id"`
	Name        string          `json:"name"`
	Module      string          `json:"module"`
	Description string          `json:"description,omitempty"`
	Config      json.RawMessage `json:"config"`
	Revision    uint64          `json:"revision"`
	UpdatedAt   string          `json:"updatedAt"`
}

type TranscriptRecord struct {
	ID         string          `json:"id"`
	Champion   string          `json:"champion"`
	Skin       string          `json:"skin"`
	Locale     string          `json:"locale"`
	EventName  string          `json:"eventName,omitempty"`
	WemID      string          `json:"wemId"`
	Text       string          `json:"text"`
	Language   string          `json:"language"`
	Model      string          `json:"model"`
	DurationMs int64           `json:"durationMs,omitempty"`
	Shared     bool            `json:"shared"`
	Segments   json.RawMessage `json:"segments,omitempty"`
	OwnerSub   string          `json:"ownerSub,omitempty"`
	OwnerName  string          `json:"ownerName,omitempty"`
	UpdatedAt  string          `json:"updatedAt"`
}

type VoiceNoteRecord struct {
	ID        string `json:"id"`
	Champion  string `json:"champion"`
	Skin      string `json:"skin,omitempty"`
	Locale    string `json:"locale"`
	EventName string `json:"eventName,omitempty"`
	WemID     string `json:"wemId"`
	Note      string `json:"note"`
	Source    string `json:"source,omitempty"`
	UpdatedAt string `json:"updatedAt"`
}

type AuditLog struct {
	ID        string `json:"id"`
	CreatedAt string `json:"created_at"`
	Level     string `json:"level"`
	Category  string `json:"category"`
	UserID    string `json:"user_id"`
	UserLabel string `json:"user_label"`
	Action    string `json:"action"`
	Summary   string `json:"summary"`
	Detail    string `json:"detail,omitempty"`
	RemoteIP  string `json:"remote_ip,omitempty"`
}

type Store struct {
	db *bolt.DB
}

var buckets = []string{"settings", "presets", "transcripts", "public_transcripts", "voice_notes", "quotes", "audit"}

func Open(dir string) (*Store, error) {
	if err := os.MkdirAll(dir, 0o700); err != nil {
		return nil, err
	}
	db, err := bolt.Open(filepath.Join(dir, "runeterravault.db"), 0o600, &bolt.Options{Timeout: 3 * time.Second})
	if err != nil {
		return nil, err
	}
	err = db.Update(func(tx *bolt.Tx) error {
		for _, name := range buckets {
			if _, err := tx.CreateBucketIfNotExists([]byte(name)); err != nil {
				return err
			}
		}
		return nil
	})
	if err != nil {
		_ = db.Close()
		return nil, err
	}
	return &Store{db: db}, nil
}

func (s *Store) Close() error {
	return s.db.Close()
}

func userPrefix(sub string) []byte {
	sum := sha256.Sum256([]byte(sub))
	return []byte(hex.EncodeToString(sum[:]) + "/")
}

func userKey(sub, id string) []byte {
	return append(userPrefix(sub), []byte(id)...)
}

func (s *Store) ReadSetting(key string, out any) error {
	return s.db.View(func(tx *bolt.Tx) error {
		raw := tx.Bucket([]byte("settings")).Get([]byte(key))
		if raw == nil {
			return ErrNotFound
		}
		return json.Unmarshal(raw, out)
	})
}

func (s *Store) WriteSetting(key string, val any) error {
	data, err := json.Marshal(val)
	if err != nil {
		return err
	}
	return s.db.Update(func(tx *bolt.Tx) error {
		return tx.Bucket([]byte("settings")).Put([]byte(key), data)
	})
}

func (s *Store) ListPresets(sub string) ([]Preset, error) {
	out := []Preset{}
	err := s.db.View(func(tx *bolt.Tx) error {
		c := tx.Bucket([]byte("presets")).Cursor()
		p := userPrefix(sub)
		for k, v := c.Seek(p); k != nil && bytes.HasPrefix(k, p); k, v = c.Next() {
			var item Preset
			if err := json.Unmarshal(v, &item); err == nil {
				out = append(out, item)
			}
		}
		return nil
	})
	sort.Slice(out, func(i, j int) bool { return out[i].UpdatedAt > out[j].UpdatedAt })
	return out, err
}

func (s *Store) PutPreset(sub string, item Preset) (Preset, error) {
	item.UpdatedAt = time.Now().UTC().Format(time.RFC3339)
	err := s.db.Update(func(tx *bolt.Tx) error {
		b := tx.Bucket([]byte("presets"))
		k := userKey(sub, item.ID)
		var prev Preset
		if existing := b.Get(k); existing != nil {
			_ = json.Unmarshal(existing, &prev)
			if item.Revision > 0 && item.Revision < prev.Revision {
				return ErrConflict
			}
			item.Revision = prev.Revision + 1
		} else {
			item.Revision = 1
		}
		raw, err := json.Marshal(item)
		if err != nil {
			return err
		}
		return b.Put(k, raw)
	})
	return item, err
}

func (s *Store) DeletePreset(sub, id string) error {
	return s.db.Update(func(tx *bolt.Tx) error {
		b := tx.Bucket([]byte("presets"))
		k := userKey(sub, id)
		if b.Get(k) == nil {
			return ErrNotFound
		}
		return b.Delete(k)
	})
}

func (s *Store) ListTranscripts(sub, champion, locale string) ([]TranscriptRecord, error) {
	out := []TranscriptRecord{}
	champLower := strings.ToLower(strings.TrimSpace(champion))
	locLower := strings.ToLower(strings.TrimSpace(locale))
	err := s.db.View(func(tx *bolt.Tx) error {
		c := tx.Bucket([]byte("transcripts")).Cursor()
		p := userPrefix(sub)
		for k, v := c.Seek(p); k != nil && bytes.HasPrefix(k, p); k, v = c.Next() {
			var item TranscriptRecord
			if err := json.Unmarshal(v, &item); err != nil {
				continue
			}
			if champLower != "" && strings.ToLower(item.Champion) != champLower {
				continue
			}
			if locLower != "" && strings.ToLower(item.Locale) != locLower {
				continue
			}
			out = append(out, item)
		}
		return nil
	})
	sort.Slice(out, func(i, j int) bool { return out[i].UpdatedAt > out[j].UpdatedAt })
	return out, err
}

func (s *Store) PutTranscript(sub, ownerName string, item TranscriptRecord) (TranscriptRecord, error) {
	item.OwnerSub = sub
	item.OwnerName = ownerName
	item.UpdatedAt = time.Now().UTC().Format(time.RFC3339)
	raw, err := json.Marshal(item)
	if err != nil {
		return item, err
	}
	pubKey := []byte(strings.ToLower(item.Champion) + "|" + strings.ToLower(item.Locale) + "|" + item.WemID)
	err = s.db.Update(func(tx *bolt.Tx) error {
		if err := tx.Bucket([]byte("transcripts")).Put(userKey(sub, item.ID), raw); err != nil {
			return err
		}
		pub := tx.Bucket([]byte("public_transcripts"))
		if item.Shared {
			return pub.Put(pubKey, raw)
		}
		return pub.Delete(pubKey)
	})
	return item, err
}

func (s *Store) DeleteTranscript(sub, id string) error {
	return s.db.Update(func(tx *bolt.Tx) error {
		b := tx.Bucket([]byte("transcripts"))
		k := userKey(sub, id)
		raw := b.Get(k)
		if raw == nil {
			return ErrNotFound
		}
		var item TranscriptRecord
		if json.Unmarshal(raw, &item) == nil {
			pubKey := []byte(strings.ToLower(item.Champion) + "|" + strings.ToLower(item.Locale) + "|" + item.WemID)
			_ = tx.Bucket([]byte("public_transcripts")).Delete(pubKey)
		}
		return b.Delete(k)
	})
}

func (s *Store) SearchPublicTranscripts(champion, locale, query string, limit int) ([]TranscriptRecord, error) {
	if limit <= 0 || limit > 200 {
		limit = 50
	}
	out := []TranscriptRecord{}
	champLower := strings.ToLower(strings.TrimSpace(champion))
	locLower := strings.ToLower(strings.TrimSpace(locale))
	qLower := strings.ToLower(strings.TrimSpace(query))
	err := s.db.View(func(tx *bolt.Tx) error {
		c := tx.Bucket([]byte("public_transcripts")).Cursor()
		for k, v := c.First(); k != nil; k, v = c.Next() {
			var item TranscriptRecord
			if err := json.Unmarshal(v, &item); err != nil {
				continue
			}
			if champLower != "" && strings.ToLower(item.Champion) != champLower {
				continue
			}
			if locLower != "" && strings.ToLower(item.Locale) != locLower {
				continue
			}
			if qLower != "" && !strings.Contains(strings.ToLower(item.Text), qLower) &&
				!strings.Contains(strings.ToLower(item.EventName), qLower) &&
				!strings.Contains(strings.ToLower(item.WemID), qLower) {
				continue
			}
			out = append(out, item)
			if len(out) >= limit {
				break
			}
		}
		return nil
	})
	return out, err
}

func (s *Store) Counts() (presets int, transcripts int, publicCount int) {
	_ = s.db.View(func(tx *bolt.Tx) error {
		presets = tx.Bucket([]byte("presets")).Stats().KeyN
		transcripts = tx.Bucket([]byte("transcripts")).Stats().KeyN
		publicCount = tx.Bucket([]byte("public_transcripts")).Stats().KeyN
		return nil
	})
	return
}

func (s *Store) ListVoiceNotes(sub, champion, locale string) ([]VoiceNoteRecord, error) {
	out := []VoiceNoteRecord{}
	champLower := strings.ToLower(strings.TrimSpace(champion))
	locLower := strings.ToLower(strings.TrimSpace(locale))
	err := s.db.View(func(tx *bolt.Tx) error {
		b := tx.Bucket([]byte("voice_notes"))
		if b == nil {
			return nil
		}
		c := b.Cursor()
		p := userPrefix(sub)
		for k, v := c.Seek(p); k != nil && bytes.HasPrefix(k, p); k, v = c.Next() {
			var item VoiceNoteRecord
			if err := json.Unmarshal(v, &item); err != nil {
				continue
			}
			if champLower != "" && strings.ToLower(item.Champion) != champLower {
				continue
			}
			if locLower != "" && strings.ToLower(item.Locale) != locLower {
				continue
			}
			out = append(out, item)
		}
		return nil
	})
	sort.Slice(out, func(i, j int) bool { return out[i].UpdatedAt > out[j].UpdatedAt })
	return out, err
}

func (s *Store) UpsertVoiceNotes(sub string, items []VoiceNoteRecord) ([]VoiceNoteRecord, error) {
	now := time.Now().UTC().Format(time.RFC3339)
	saved := make([]VoiceNoteRecord, 0, len(items))
	err := s.db.Update(func(tx *bolt.Tx) error {
		b := tx.Bucket([]byte("voice_notes"))
		if b == nil {
			var err error
			if b, err = tx.CreateBucketIfNotExists([]byte("voice_notes")); err != nil {
				return err
			}
		}
		for _, item := range items {
			if strings.TrimSpace(item.ID) == "" && item.Champion != "" && item.WemID != "" {
				item.ID = strings.ToLower(strings.TrimSpace(item.Champion)) + "_" + strings.ToLower(strings.TrimSpace(item.Locale)) + "_" + strings.TrimSpace(item.WemID)
			}
			if strings.TrimSpace(item.ID) == "" {
				continue
			}
			if item.UpdatedAt == "" {
				item.UpdatedAt = now
			}
			k := userKey(sub, item.ID)
			if strings.TrimSpace(item.Note) == "" {
				_ = b.Delete(k)
				continue
			}
			raw, err := json.Marshal(item)
			if err != nil {
				return err
			}
			if err := b.Put(k, raw); err != nil {
				return err
			}
			saved = append(saved, item)
		}
		return nil
	})
	return saved, err
}

func (s *Store) DeleteVoiceNote(sub, id string) error {
	return s.db.Update(func(tx *bolt.Tx) error {
		b := tx.Bucket([]byte("voice_notes"))
		if b == nil {
			return ErrNotFound
		}
		k := userKey(sub, id)
		if b.Get(k) == nil {
			return ErrNotFound
		}
		return b.Delete(k)
	})
}

func (s *Store) AppendAudit(entry AuditLog) {
	if entry.ID == "" {
		entry.ID = time.Now().UTC().Format("20060102150405.000000000")
	}
	if entry.CreatedAt == "" {
		entry.CreatedAt = time.Now().UTC().Format(time.RFC3339)
	}
	raw, err := json.Marshal(entry)
	if err != nil {
		return
	}
	_ = s.db.Update(func(tx *bolt.Tx) error {
		b := tx.Bucket([]byte("audit"))
		if err := b.Put([]byte(entry.ID), raw); err != nil {
			return err
		}
		// Keep bounded audit history (2000 most recent entries).
		if n := b.Stats().KeyN; n > 2000 {
			c := b.Cursor()
			for i := 0; i < n-2000; i++ {
				k, _ := c.First()
				if k == nil {
					break
				}
				_ = b.Delete(k)
			}
		}
		return nil
	})
}

func (s *Store) QueryAudit(q string, limit int) []AuditLog {
	if limit <= 0 || limit > 500 {
		limit = 100
	}
	qLower := strings.ToLower(strings.TrimSpace(q))
	out := make([]AuditLog, 0, limit)
	_ = s.db.View(func(tx *bolt.Tx) error {
		c := tx.Bucket([]byte("audit")).Cursor()
		for k, v := c.Last(); k != nil; k, v = c.Prev() {
			var row AuditLog
			if err := json.Unmarshal(v, &row); err != nil {
				continue
			}
			if qLower != "" {
				hay := strings.ToLower(row.Action + " " + row.Summary + " " + row.UserLabel + " " + row.Category + " " + row.Detail)
				if !strings.Contains(hay, qLower) {
					continue
				}
			}
			out = append(out, row)
			if len(out) >= limit {
				break
			}
		}
		return nil
	})
	return out
}
