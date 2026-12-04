package meta

import (
	"context"
	"encoding/json"
	"fmt"
	"sort"
	"strconv"
	"strings"
	"time"
	"unicode"
)

const staticCatalogTTL = 24 * time.Hour

type staticCatalog struct {
	Patch      string
	LoadedAt   time.Time
	ByID       map[int]*ChampionEncyclopedia
	ByKeyLower map[string]*ChampionEncyclopedia
	Items            map[int]EntityIconRef
	Spells           map[int]EntityIconRef
	Runes            map[int]RuneNodeRef
	RuneTreeByRuneID map[int]int
	Ordered          []ChampionCatalogEntry
}

func (s *Service) ensureStaticCatalog(ctx context.Context) (*staticCatalog, error) {
	s.memMu.RLock()
	if s.static != nil && time.Since(s.static.LoadedAt) < staticCatalogTTL {
		st := s.static
		s.memMu.RUnlock()
		return st, nil
	}
	s.memMu.RUnlock()

	res, err := s.doFlight("static_catalog", func() (any, error) {
		return s.loadStaticCatalog(ctx)
	})
	if err != nil {
		s.memMu.RLock()
		st := s.static
		s.memMu.RUnlock()
		if st != nil {
			return st, nil
		}
		return nil, err
	}
	st := res.(*staticCatalog)
	s.memMu.Lock()
	s.static = st
	s.memMu.Unlock()
	return st, nil
}

func (s *Service) loadStaticCatalog(ctx context.Context) (*staticCatalog, error) {
	var verList []string
	verURL := strings.TrimRight(s.cfg.DataDragonBaseURL, "/") + "/api/versions.json"
	if vb, err := s.simpleGET(ctx, verURL); err == nil {
		_ = json.Unmarshal(vb, &verList)
	}
	ver := "16.23.1"
	if len(verList) > 0 && strings.TrimSpace(verList[0]) != "" {
		ver = strings.TrimSpace(verList[0])
	}

	cat := &staticCatalog{
		Patch:      shortPatch(ver),
		LoadedAt:   time.Now(),
		ByID:       make(map[int]*ChampionEncyclopedia, 200),
		ByKeyLower: make(map[string]*ChampionEncyclopedia, 200),
		Items:            make(map[int]EntityIconRef, 1024),
		Spells:           make(map[int]EntityIconRef, 32),
		Runes:            make(map[int]RuneNodeRef, 128),
		RuneTreeByRuneID: make(map[int]int, 128),
	}

	ddBase := strings.TrimRight(s.cfg.DataDragonBaseURL, "/")
	cdnBase := fmt.Sprintf("%s/cdn/%s", ddBase, ver)

	// 1. Complete zh_CN champion encyclopedia (bio, tips, skills, base stats, icons)
	champURL := fmt.Sprintf("%s/data/zh_CN/championFull.json", cdnBase)
	cb, err := s.simpleGET(ctx, champURL)
	if err != nil {
		return nil, fmt.Errorf("fetch championFull.json: %w", err)
	}
	var cResp struct {
		Data map[string]struct {
			ID        string   `json:"id"`
			Key       string   `json:"key"`
			Name      string   `json:"name"`
			Title     string   `json:"title"`
			Lore      string   `json:"lore"`
			Blurb     string   `json:"blurb"`
			AllyTips  []string `json:"allytips"`
			EnemyTips []string `json:"enemytips"`
			Tags      []string `json:"tags"`
			Partype   string   `json:"partype"`
			Info      struct {
				Attack     int `json:"attack"`
				Defense    int `json:"defense"`
				Magic      int `json:"magic"`
				Difficulty int `json:"difficulty"`
			} `json:"info"`
			Stats struct {
				HP                 float64 `json:"hp"`
				HPPerLevel         float64 `json:"hpperlevel"`
				MP                 float64 `json:"mp"`
				MPPerLevel         float64 `json:"mpperlevel"`
				MoveSpeed          float64 `json:"movespeed"`
				Armor              float64 `json:"armor"`
				ArmorPerLevel      float64 `json:"armorperlevel"`
				SpellBlock         float64 `json:"spellblock"`
				SpellBlockPerLevel float64 `json:"spellblockperlevel"`
				AttackRange        float64 `json:"attackrange"`
				HPRegen            float64 `json:"hpregen"`
				HPRegenPerLevel    float64 `json:"hpregenperlevel"`
				MPRegen            float64 `json:"mpregen"`
				MPRegenPerLevel    float64 `json:"mpregenperlevel"`
				AttackDamage       float64 `json:"attackdamage"`
				AttackDamagePerLvl float64 `json:"attackdamageperlevel"`
				AttackSpeed        float64 `json:"attackspeed"`
				AttackSpeedPerLvl  float64 `json:"attackspeedperlevel"`
			} `json:"stats"`
			Passive struct {
				Name        string `json:"name"`
				Description string `json:"description"`
				Image       struct {
					Full string `json:"full"`
				} `json:"image"`
			} `json:"passive"`
			Spells []struct {
				ID           string `json:"id"`
				Name         string `json:"name"`
				Description  string `json:"description"`
				CooldownBurn string `json:"cooldownBurn"`
				CostBurn     string `json:"costBurn"`
				RangeBurn    string `json:"rangeBurn"`
				Image        struct {
					Full string `json:"full"`
				} `json:"image"`
			} `json:"spells"`
		} `json:"data"`
	}
	if err := json.Unmarshal(cb, &cResp); err != nil {
		return nil, fmt.Errorf("decode championFull.json: %w", err)
	}

	slotLetters := []string{"Q", "W", "E", "R"}
	for _, c := range cResp.Data {
		cid, _ := strconv.Atoi(strings.TrimSpace(c.Key))
		if cid <= 0 {
			continue
		}
		tagsZh := make([]string, 0, len(c.Tags))
		for _, tg := range c.Tags {
			tagsZh = append(tagsZh, TranslateRoleTag(tg))
		}
		passiveIcon := ""
		if c.Passive.Image.Full != "" {
			passiveIcon = BuildMetaImgProxyURL(fmt.Sprintf("%s/img/passive/%s", cdnBase, c.Passive.Image.Full))
		}
		spells := make([]ChampionSpellInfo, 0, len(c.Spells))
		for i, sp := range c.Spells {
			slot := fmt.Sprintf("S%d", i+1)
			if i < len(slotLetters) {
				slot = slotLetters[i]
			}
			img := sp.Image.Full
			if img == "" {
				img = sp.ID + ".png"
			}
			spells = append(spells, ChampionSpellInfo{
				Slot:        slot,
				ID:          sp.ID,
				Name:        sp.Name,
				Description: CleanDescriptionHTML(sp.Description),
				Cooldown:    sp.CooldownBurn,
				Cost:        sp.CostBurn,
				Range:       sp.RangeBurn,
				IconURL:     BuildMetaImgProxyURL(fmt.Sprintf("%s/img/spell/%s", cdnBase, img)),
			})
		}

		// Data Dragon zh_CN puts hero title (阿狸) in "title" and moniker (九尾妖狐) in "name".
		titleZh := strings.TrimSpace(c.Title)
		nameZh := strings.TrimSpace(c.Name)
		displayZh := titleZh
		if displayZh == "" {
			displayZh = nameZh
		} else if nameZh != "" && !strings.EqualFold(titleZh, nameZh) {
			displayZh = titleZh + " · " + nameZh
		}

		slug := strings.ToLower(c.ID)
		iconURL := BuildMetaImgProxyURL(fmt.Sprintf("%s/img/champion/%s.png", cdnBase, c.ID))
		splashURL := BuildMetaImgProxyURL(fmt.Sprintf("%s/cdn/img/champion/splash/%s_0.jpg", ddBase, c.ID))

		enc := &ChampionEncyclopedia{
			ChampionID: cid,
			Key:        c.ID,
			Slug:       slug,
			NameEn:     c.ID,
			TitleZh:    titleZh,
			NameZh:     nameZh,
			DisplayZh:  displayZh,
			Tags:       c.Tags,
			TagsZh:     tagsZh,
			IconURL:    iconURL,
			SplashURL:  splashURL,
			Lore:       CleanDescriptionHTML(c.Lore),
			AllyTips:   c.AllyTips,
			EnemyTips:  c.EnemyTips,
			Stats: ChampionStatsBase{
				HP:                 c.Stats.HP,
				HPPerLevel:         c.Stats.HPPerLevel,
				MP:                 c.Stats.MP,
				MPPerLevel:         c.Stats.MPPerLevel,
				Partype:            c.Partype,
				MoveSpeed:          c.Stats.MoveSpeed,
				Armor:              c.Stats.Armor,
				ArmorPerLevel:      c.Stats.ArmorPerLevel,
				MagicResist:        c.Stats.SpellBlock,
				MagicResistPerLvl:  c.Stats.SpellBlockPerLevel,
				AttackRange:        c.Stats.AttackRange,
				HPRegen:            c.Stats.HPRegen,
				HPRegenPerLevel:    c.Stats.HPRegenPerLevel,
				MPRegen:            c.Stats.MPRegen,
				MPRegenPerLevel:    c.Stats.MPRegenPerLevel,
				AttackDamage:       c.Stats.AttackDamage,
				AttackDamagePerLvl: c.Stats.AttackDamagePerLvl,
				AttackSpeed:        c.Stats.AttackSpeed,
				AttackSpeedPerLvl:  c.Stats.AttackSpeedPerLvl,
				AttackRating:       c.Info.Attack,
				DefenseRating:      c.Info.Defense,
				MagicRating:        c.Info.Magic,
				Difficulty:         c.Info.Difficulty,
			},
			Passive: ChampionSpellInfo{
				Slot:        "P",
				ID:          c.ID + "_Passive",
				Name:        c.Passive.Name,
				Description: CleanDescriptionHTML(c.Passive.Description),
				IconURL:     passiveIcon,
			},
			Spells: spells,
		}
		cat.ByID[cid] = enc
		cat.ByKeyLower[slug] = enc
		cat.ByKeyLower[strings.ToLower(c.ID)] = enc
		if titleZh != "" {
			cat.ByKeyLower[strings.ToLower(titleZh)] = enc
		}
		if nameZh != "" {
			cat.ByKeyLower[strings.ToLower(nameZh)] = enc
		}
		cat.Ordered = append(cat.Ordered, ChampionCatalogEntry{
			ChampionID: cid,
			Key:        enc.Key,
			Slug:       enc.Slug,
			NameZh:     enc.NameZh,
			TitleZh:    enc.TitleZh,
			DisplayZh:  enc.DisplayZh,
			TagsZh:     enc.TagsZh,
			IconURL:    enc.IconURL,
		})
	}
	sort.Slice(cat.Ordered, func(i, j int) bool {
		return cat.Ordered[i].DisplayZh < cat.Ordered[j].DisplayZh
	})

	// 2. zh_CN Items dictionary (Summoner's Rift + ARAM + Arena Prism items)
	if ib, ierr := s.simpleGET(ctx, fmt.Sprintf("%s/data/zh_CN/item.json", cdnBase)); ierr == nil {
		var iResp struct {
			Data map[string]struct {
				Name        string `json:"name"`
				Plaintext   string `json:"plaintext"`
				Description string `json:"description"`
				Gold        struct {
					Total int `json:"total"`
				} `json:"gold"`
				Image struct {
					Full string `json:"full"`
				} `json:"image"`
			} `json:"data"`
		}
		if json.Unmarshal(ib, &iResp) == nil {
			for idStr, item := range iResp.Data {
				id, err := strconv.Atoi(idStr)
				if err != nil || id <= 0 {
					continue
				}
				img := item.Image.Full
				if img == "" {
					img = idStr + ".png"
				}
				desc := CleanDescriptionHTML(item.Plaintext)
				if desc == "" {
					desc = CleanDescriptionHTML(item.Description)
				}
				cat.Items[id] = EntityIconRef{
					ID:          id,
					NameZh:      item.Name,
					Description: desc,
					GoldTotal:   item.Gold.Total,
					IconURL:     BuildMetaImgProxyURL(fmt.Sprintf("%s/img/item/%s", cdnBase, img)),
				}
			}
		}
	}

	// 3. zh_CN Summoner Spells
	if sb, serr := s.simpleGET(ctx, fmt.Sprintf("%s/data/zh_CN/summoner.json", cdnBase)); serr == nil {
		var sResp struct {
			Data map[string]struct {
				ID          string `json:"id"`
				Key         string `json:"key"`
				Name        string `json:"name"`
				Description string `json:"description"`
				Image       struct {
					Full string `json:"full"`
				} `json:"image"`
			} `json:"data"`
		}
		if json.Unmarshal(sb, &sResp) == nil {
			for _, sp := range sResp.Data {
				id, err := strconv.Atoi(strings.TrimSpace(sp.Key))
				if err != nil || id <= 0 {
					continue
				}
				img := sp.Image.Full
				if img == "" {
					img = sp.ID + ".png"
				}
				cat.Spells[id] = EntityIconRef{
					ID:          id,
					NameZh:      sp.Name,
					Description: CleanDescriptionHTML(sp.Description),
					IconURL:     BuildMetaImgProxyURL(fmt.Sprintf("%s/img/spell/%s", cdnBase, img)),
				}
			}
		}
	}

	// 4. zh_CN Runes Reforged + Stat Shards
	if rb, rerr := s.simpleGET(ctx, fmt.Sprintf("%s/data/zh_CN/runesReforged.json", cdnBase)); rerr == nil {
		var trees []struct {
			ID    int    `json:"id"`
			Key   string `json:"key"`
			Icon  string `json:"icon"`
			Name  string `json:"name"`
			Slots []struct {
				Runes []struct {
					ID        int    `json:"id"`
					Name      string `json:"name"`
					Icon      string `json:"icon"`
					ShortDesc string `json:"shortDesc"`
				} `json:"runes"`
			} `json:"slots"`
		}
		if json.Unmarshal(rb, &trees) == nil {
			for _, t := range trees {
				cat.Runes[t.ID] = RuneNodeRef{
					ID:      t.ID,
					NameZh:  t.Name,
					IconURL: BuildMetaImgProxyURL(fmt.Sprintf("%s/cdn/img/%s", ddBase, strings.TrimLeft(t.Icon, "/"))),
				}
				for _, sl := range t.Slots {
					for _, rn := range sl.Runes {
						cat.RuneTreeByRuneID[rn.ID] = t.ID
						cat.Runes[rn.ID] = RuneNodeRef{
							ID:          rn.ID,
							NameZh:      rn.Name,
							IconURL:     BuildMetaImgProxyURL(fmt.Sprintf("%s/cdn/img/%s", ddBase, strings.TrimLeft(rn.Icon, "/"))),
							Description: CleanDescriptionHTML(rn.ShortDesc),
						}
					}
				}
			}
		}
	}
	for id, pair := range statShardNamesZh {
		cat.Runes[id] = RuneNodeRef{
			ID:          id,
			NameZh:      pair[0],
			Description: pair[1],
			IconURL:     BuildMetaImgProxyURL(fmt.Sprintf("%s/meta/images/lol/%s/perkShard/%d.png", opggStaticCDN, ver, id)),
		}
	}

	return cat, nil
}

func (cat *staticCatalog) lookupChampion(idOrKey string) *ChampionEncyclopedia {
	q := strings.TrimSpace(idOrKey)
	if q == "" {
		return nil
	}
	if cid, err := strconv.Atoi(q); err == nil {
		if ch, ok := cat.ByID[cid]; ok {
			return ch
		}
	}
	low := strings.ToLower(q)
	if ch, ok := cat.ByKeyLower[low]; ok {
		return ch
	}
	compact := strings.NewReplacer(" ", "", "'", "", ".", "", "-", "").Replace(low)
	if ch, ok := cat.ByKeyLower[compact]; ok {
		return ch
	}
	// Prefix / substring fallback for cross-module Esports champion names
	for _, ch := range cat.ByID {
		if strings.EqualFold(ch.Key, q) || strings.EqualFold(ch.NameZh, q) || strings.EqualFold(ch.TitleZh, q) {
			return ch
		}
	}
	return nil
}

func (cat *staticCatalog) lookupItem(ddVer string, id int) EntityIconRef {
	if it, ok := cat.Items[id]; ok {
		return it
	}
	return EntityIconRef{
		ID:      id,
		NameZh:  fmt.Sprintf("装备 #%d", id),
		IconURL: BuildMetaImgProxyURL(fmt.Sprintf("%s/cdn/%s/img/item/%d.png", defaultDDragonBase, ddVer, id)),
	}
}

func (cat *staticCatalog) lookupSpell(ddVer string, id int) EntityIconRef {
	if sp, ok := cat.Spells[id]; ok {
		return sp
	}
	return EntityIconRef{
		ID:      id,
		NameZh:  fmt.Sprintf("技能 #%d", id),
		IconURL: BuildMetaImgProxyURL(fmt.Sprintf("%s/meta/images/lol/%s/spell/%d.png", opggStaticCDN, ddVer, id)),
	}
}

func (cat *staticCatalog) lookupRune(ddVer string, id int) RuneNodeRef {
	if rn, ok := cat.Runes[id]; ok {
		return rn
	}
	return RuneNodeRef{
		ID:      id,
		NameZh:  fmt.Sprintf("符文 #%d", id),
		IconURL: BuildMetaImgProxyURL(fmt.Sprintf("%s/meta/images/lol/%s/perk/%d.png", opggStaticCDN, ddVer, id)),
	}
}

func shortPatch(ver string) string {
	parts := strings.Split(ver, ".")
	if len(parts) >= 2 {
		return parts[0] + "." + parts[1]
	}
	return ver
}

func toUpperSnakeCase(camel string) string {
	if camel == "" {
		return ""
	}
	var b strings.Builder
	for i, r := range camel {
		if i > 0 && unicode.IsUpper(r) && !unicode.IsUpper(rune(camel[i-1])) {
			b.WriteByte('_')
		}
		b.WriteRune(unicode.ToUpper(r))
	}
	return b.String()
}
