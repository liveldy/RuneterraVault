package meta

import (
	"context"
	"fmt"
	"strings"
	"time"
)

var curatedProAccounts = []ProAccountPreset{
	{Player: "Faker", Team: "T1", Role: "MID", Region: "KR", RiotID: "Hide on bush#KR1", IsVerified: true},
	{Player: "Chovy", Team: "GEN", Role: "MID", Region: "KR", RiotID: "허거덩#0303", IsVerified: true},
	{Player: "ShowMaker", Team: "DK", Role: "MID", Region: "KR", RiotID: "DK ShowMaker#KR1", IsVerified: true},
	{Player: "Gumayusi", Team: "T1", Role: "BOT", Region: "KR", RiotID: "T1 Gumayusi#KR1", IsVerified: true},
	{Player: "Keria", Team: "T1", Role: "SUP", Region: "KR", RiotID: "역천괴#KR1", IsVerified: true},
	{Player: "Oner", Team: "T1", Role: "JUG", Region: "KR", RiotID: "어린왕자#KR1", IsVerified: true},
	{Player: "Zeus", Team: "HLE", Role: "TOP", Region: "KR", RiotID: "우제#KR1", IsVerified: true},
	{Player: "Viper", Team: "HLE", Role: "BOT", Region: "KR", RiotID: "HLE Viper#KR1", IsVerified: true},
	{Player: "Canyon", Team: "GEN", Role: "JUG", Region: "KR", RiotID: "JUGKiNG#KR1", IsVerified: true},
	{Player: "Ruler", Team: "GEN", Role: "BOT", Region: "KR", RiotID: "GEN Ruler#KR1", IsVerified: true},
	{Player: "Kiin", Team: "GEN", Role: "TOP", Region: "KR", RiotID: "기인#KR1", IsVerified: true},
	{Player: "Duro", Team: "GEN", Role: "SUP", Region: "KR", RiotID: "GEN Duro#KR1", IsVerified: true},
	{Player: "Bdd", Team: "KT", Role: "MID", Region: "KR", RiotID: "KT Bdd#KR1", IsVerified: true},
	{Player: "Aiming", Team: "DK", Role: "BOT", Region: "KR", RiotID: "DK Aiming#KR1", IsVerified: true},
	{Player: "Lucid", Team: "DK", Role: "JUG", Region: "KR", RiotID: "DK Lucid#KR1", IsVerified: true},
	{Player: "Bin", Team: "BLG", Role: "TOP", Region: "KR", RiotID: "81062931del#KR1", IsVerified: true},
	{Player: "Knight", Team: "BLG", Role: "MID", Region: "KR", RiotID: "knight#11111", IsVerified: true},
	{Player: "Elk", Team: "BLG", Role: "BOT", Region: "KR", RiotID: "Elk#KR11", IsVerified: true},
	{Player: "ON", Team: "BLG", Role: "SUP", Region: "KR", RiotID: "ON#KR11", IsVerified: true},
	{Player: "Xun", Team: "JDG", Role: "JUG", Region: "KR", RiotID: "Xun#KR1", IsVerified: true},
	{Player: "369", Team: "TES", Role: "TOP", Region: "KR", RiotID: "369#KR111", IsVerified: true},
	{Player: "JackeyLove", Team: "TES", Role: "BOT", Region: "KR", RiotID: "JackeyLove#KR1", IsVerified: true},
	{Player: "Creme", Team: "TES", Role: "MID", Region: "KR", RiotID: "Creme#KR1", IsVerified: true},
	{Player: "Tarzan", Team: "AL", Role: "JUG", Region: "KR", RiotID: "Tarzan#KR1", IsVerified: true},
	{Player: "Rookie", Team: "iG", Role: "MID", Region: "KR", RiotID: "Rookie#KR1", IsVerified: true},
	{Player: "TheShy", Team: "iG", Role: "TOP", Region: "KR", RiotID: "TheShy#KR1", IsVerified: true},
	{Player: "Caps", Team: "G2", Role: "MID", Region: "EUW", RiotID: "G2 Caps#EUW", IsVerified: true},
	{Player: "BrokenBlade", Team: "G2", Role: "TOP", Region: "EUW", RiotID: "G2 BrokenBlade#EUW", IsVerified: true},
	{Player: "Hans sama", Team: "G2", Role: "BOT", Region: "EUW", RiotID: "G2 Hans sama#EUW", IsVerified: true},
	{Player: "Inspired", Team: "FLY", Role: "JUG", Region: "NA", RiotID: "FLY Inspired#NA1", IsVerified: true},
}

func formatProLabel(p ProAccountPreset) string {
	return fmt.Sprintf("[%s · %s] %s · %s (%s)", p.Team, p.Role, p.Player, p.RiotID, p.Region)
}

// GetProAccounts returns curated world pro soloqueue accounts and optionally resolves any named pro live via OP.GG MCP.
func (s *Service) GetProAccounts(ctx context.Context, query string) (*ProAccountsResponse, error) {
	items := make([]ProAccountPreset, 0, len(curatedProAccounts)+1)
	for _, p := range curatedProAccounts {
		p.RegionZh = TranslateRegion(strings.ToLower(p.Region))
		p.Label = formatProLabel(p)
		items = append(items, p)
	}

	q := strings.TrimSpace(query)
	if q != "" {
		// Check if curated list already matches player name exactly
		matched := false
		for _, p := range items {
			if strings.EqualFold(p.Player, q) || strings.Contains(strings.ToLower(p.RiotID), strings.ToLower(q)) {
				matched = true
				break
			}
		}
		if !matched {
			for _, reg := range []string{"KR", "EUW", "NA", "TW"} {
				tCtx, cancel := context.WithTimeout(ctx, 5*time.Second)
				raw, err := s.mcp.CallTool(tCtx, "lol_get_pro_player_riot_id", map[string]any{
					"player_name": q,
					"region":      reg,
				})
				cancel()
				if err != nil {
					continue
				}
				pl := asMap(asMap(asMap(raw)["data"])["player"])
				if pl == nil {
					continue
				}
				nick := asString(pl["nickname"])
				// Reject false partial alias matches (e.g. academy sub using another pro's IGN)
				if !strings.EqualFold(nick, q) {
					continue
				}
				ridObj := asMap(pl["riot_id"])
				full := asString(ridObj["full"])
				if full == "" && asString(ridObj["game_name"]) != "" && asString(ridObj["tagline"]) != "" {
					full = asString(ridObj["game_name"]) + "#" + asString(ridObj["tagline"])
				}
				if full == "" {
					continue
				}
				teamShort := reg
				if tm := asMap(pl["team"]); tm != nil {
					if sn := asString(tm["short_name"]); sn != "" {
						teamShort = sn
					} else if nm := asString(tm["name"]); nm != "" {
						teamShort = nm
					}
				}
				resolved := ProAccountPreset{
					Player:     nick,
					Team:       teamShort,
					Role:       "PRO",
					Region:     reg,
					RegionZh:   TranslateRegion(strings.ToLower(reg)),
					RiotID:     full,
					IsVerified: true,
				}
				resolved.Label = formatProLabel(resolved)
				items = append([]ProAccountPreset{resolved}, items...)
				break
			}
		} else {
			// Float matched items to top when query provided
			var top, rest []ProAccountPreset
			for _, it := range items {
				if strings.Contains(strings.ToLower(it.Player+" "+it.Team+" "+it.RiotID), strings.ToLower(q)) {
					top = append(top, it)
				} else {
					rest = append(rest, it)
				}
			}
			items = append(top, rest...)
		}
	}

	return &ProAccountsResponse{
		UpdatedAt: time.Now().Format(time.RFC3339),
		Items:     nonNilSlice(items),
	}, nil
}
