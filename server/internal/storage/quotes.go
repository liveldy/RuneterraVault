package storage

import (
	"encoding/json"
	"sort"
	"strings"
	"time"

	bolt "go.etcd.io/bbolt"
)

// ChampionQuoteRecord stores one League of Legends champion voice line in the shared catalog.
type ChampionQuoteRecord struct {
	ID            string `json:"id"`
	ChampionID    string `json:"championId"`
	ChampionAlias string `json:"championAlias"`
	ChampionName  string `json:"championName"`
	Category      string `json:"category"` // 选人语音 | 禁用语音 | 经典台词
	Text          string `json:"text"`
	IconUrl       string `json:"iconUrl"`
	AudioKind     string `json:"audioKind"` // choose | ban | custom
	AudioPath     string `json:"audioPath"`
	UpdatedBy     string `json:"updatedBy,omitempty"`
	UpdatedAt     string `json:"updatedAt"`
}

// SeedDefaultQuotesIfNeeded populates default champion quotes once when the quotes bucket has never been seeded.
func (s *Store) SeedDefaultQuotesIfNeeded(defaults []ChampionQuoteRecord) error {
	if len(defaults) == 0 {
		return nil
	}
	return s.db.Update(func(tx *bolt.Tx) error {
		settings := tx.Bucket([]byte("settings"))
		if settings != nil && len(settings.Get([]byte("quotes_seeded_v1"))) > 0 {
			return nil
		}
		b := tx.Bucket([]byte("quotes"))
		if b == nil {
			var err error
			if b, err = tx.CreateBucketIfNotExists([]byte("quotes")); err != nil {
				return err
			}
		}
		now := time.Now().UTC().Format(time.RFC3339)
		for _, item := range defaults {
			if strings.TrimSpace(item.ID) == "" {
				continue
			}
			if item.UpdatedAt == "" {
				item.UpdatedAt = now
			}
			raw, err := json.Marshal(item)
			if err != nil {
				return err
			}
			if err := b.Put([]byte(item.ID), raw); err != nil {
				return err
			}
		}
		if settings != nil {
			_ = settings.Put([]byte("quotes_seeded_v1"), []byte(`true`))
		}
		return nil
	})
}

// ListQuotes queries quotes with optional category, champion alias/ID, and search keyword filters.
func (s *Store) ListQuotes(category, champion, q string) ([]ChampionQuoteRecord, error) {
	catLower := strings.ToLower(strings.TrimSpace(category))
	champLower := strings.ToLower(strings.TrimSpace(champion))
	qLower := strings.ToLower(strings.TrimSpace(q))
	out := []ChampionQuoteRecord{}
	err := s.db.View(func(tx *bolt.Tx) error {
		b := tx.Bucket([]byte("quotes"))
		if b == nil {
			return nil
		}
		c := b.Cursor()
		for k, v := c.First(); k != nil; k, v = c.Next() {
			var item ChampionQuoteRecord
			if err := json.Unmarshal(v, &item); err != nil {
				continue
			}
			if catLower != "" && catLower != "all" && catLower != "全部" && !strings.EqualFold(item.Category, category) {
				continue
			}
			if champLower != "" && champLower != "all" && champLower != "全部英雄" {
				if strings.ToLower(item.ChampionAlias) != champLower &&
					strings.ToLower(item.ChampionID) != champLower &&
					!strings.Contains(strings.ToLower(item.ChampionName), champLower) {
					continue
				}
			}
			if qLower != "" {
				hay := strings.ToLower(item.ChampionName + " " + item.ChampionAlias + " " + item.Text + " " + item.Category)
				if !strings.Contains(hay, qLower) {
					continue
				}
			}
			out = append(out, item)
		}
		return nil
	})
	sort.Slice(out, func(i, j int) bool {
		if out[i].ChampionName != out[j].ChampionName {
			return out[i].ChampionName < out[j].ChampionName
		}
		return out[i].ID < out[j].ID
	})
	return out, err
}

// PutQuote inserts or updates a champion quote record.
func (s *Store) PutQuote(item ChampionQuoteRecord) (ChampionQuoteRecord, error) {
	item.UpdatedAt = time.Now().UTC().Format(time.RFC3339)
	if strings.TrimSpace(item.Category) == "" {
		item.Category = "选人语音"
	}
	if strings.TrimSpace(item.AudioKind) == "" {
		item.AudioKind = "choose"
	}
	raw, err := json.Marshal(item)
	if err != nil {
		return item, err
	}
	err = s.db.Update(func(tx *bolt.Tx) error {
		b := tx.Bucket([]byte("quotes"))
		if b == nil {
			var e error
			if b, e = tx.CreateBucketIfNotExists([]byte("quotes")); e != nil {
				return e
			}
		}
		return b.Put([]byte(item.ID), raw)
	})
	return item, err
}

// DeleteQuote removes a quote record by ID.
func (s *Store) DeleteQuote(id string) error {
	return s.db.Update(func(tx *bolt.Tx) error {
		b := tx.Bucket([]byte("quotes"))
		if b == nil {
			return ErrNotFound
		}
		if b.Get([]byte(id)) == nil {
			return ErrNotFound
		}
		return b.Delete([]byte(id))
	})
}

// CountQuotes returns the total number of saved quotes.
func (s *Store) CountQuotes() int {
	n := 0
	_ = s.db.View(func(tx *bolt.Tx) error {
		if b := tx.Bucket([]byte("quotes")); b != nil {
			n = b.Stats().KeyN
		}
		return nil
	})
	return n
}
