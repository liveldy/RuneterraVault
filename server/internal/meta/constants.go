package meta

import (
	"fmt"
	"html"
	"net/url"
	"regexp"
	"strings"
)

const (
	defaultDDragonBase       = "https://ddragon.leagueoflegends.com"
	defaultOpggAPIBase       = "https://lol-api-champion.op.gg/api"
	defaultOpggWebBase       = "https://op.gg"
	defaultOpggMCPURL        = "https://mcp-api.op.gg/mcp"
	defaultTencentGuidesBase = "https://lol.qq.com/act/lbp/common/guides"
	defaultTencentKiwiURL    = "https://game.gtimg.cn/images/lol/act/img/js/kiwi/kiwi_augments.json"
	defaultHextechMayhemURL  = "https://hextech.dtodo.cn/data/aram-mayhem-augments.zh_cn.json"
	defaultBlitzAPIBase      = "https://data.v2.iesdev.com/api/v1/query_objects/prod/lol"
	defaultMetaTFTCompsURL   = "https://api-hc.metatft.com/tft-comps-api/comps_data?queue=1100&patch=current"
	opggStaticCDN            = "https://opgg-static.akamaized.net"
)

var (
	SupportedRegions = []SelectOption{
		{Key: "global", Label: "全球全服总榜 (Global)", Group: "综合"},
		{Key: "cn", Label: "中国国服 (CN)", Group: "亚洲"},
		{Key: "kr", Label: "韩服 (KR)", Group: "亚洲"},
		{Key: "tw", Label: "台港澳服 (TW2)", Group: "亚洲"},
		{Key: "jp", Label: "日服 (JP)", Group: "亚洲"},
		{Key: "vn", Label: "越南服 (VN2)", Group: "亚洲"},
		{Key: "sg", Label: "新加坡/东南亚服 (SG2)", Group: "亚洲"},
		{Key: "na", Label: "北美服 (NA1)", Group: "欧美"},
		{Key: "euw", Label: "西欧服 (EUW1)", Group: "欧美"},
		{Key: "eune", Label: "北欧与东欧服 (EUNE1)", Group: "欧美"},
		{Key: "oce", Label: "大洋洲服 (OC1)", Group: "其它"},
		{Key: "br", Label: "巴西服 (BR1)", Group: "其它"},
		{Key: "lan", Label: "拉美北服 (LAN)", Group: "其它"},
		{Key: "las", Label: "拉美南服 (LAS)", Group: "其它"},
		{Key: "tr", Label: "土耳其服 (TR1)", Group: "其它"},
		{Key: "ru", Label: "俄罗斯服 (RU)", Group: "其它"},
		{Key: "me", Label: "中东服 (ME1)", Group: "其它"},
	}

	SupportedModes = []SelectOption{
		{Key: "ranked", Label: "单双排排位 (Ranked)"},
		{Key: "aram", Label: "极地大乱斗 (ARAM)"},
		{Key: "aram_mayhem", Label: "海克斯大乱斗 (Mayhem)"},
		{Key: "arena", Label: "斗魂竞技场 (Arena)"},
		{Key: "urf", Label: "无限火力 (URF)"},
		{Key: "nexus_blitz", Label: "极限闪击 (Nexus Blitz)"},
	}

	SupportedTiers = []SelectOption{
		{Key: "emerald_plus", Label: "翡翠及以上 (Emerald+)"},
		{Key: "diamond_plus", Label: "钻石及以上 (Diamond+)"},
		{Key: "master_plus", Label: "大师及以上 (Master+)"},
		{Key: "challenger", Label: "最强王者 (Challenger)"},
		{Key: "grandmaster", Label: "傲世宗师 (Grandmaster)"},
		{Key: "master", Label: "超凡大师 (Master)"},
		{Key: "platinum_plus", Label: "华贵铂金+ (Platinum+)"},
		{Key: "gold_plus", Label: "荣耀黄金+ (Gold+)"},
		{Key: "all", Label: "全分段综合 (All Tiers)"},
	}

	SupportedPositions = []SelectOption{
		{Key: "all", Label: "全部位置"},
		{Key: "top", Label: "上单 (TOP)"},
		{Key: "jungle", Label: "打野 (JUG)"},
		{Key: "mid", Label: "中单 (MID)"},
		{Key: "adc", Label: "下路 (BOT)"},
		{Key: "support", Label: "辅助 (SUP)"},
	}

	regionLabelMap   = buildLabelMap(SupportedRegions)
	modeLabelMap     = buildLabelMap(SupportedModes)
	tierLabelMap     = buildLabelMap(SupportedTiers)
	positionLabelMap = buildLabelMap(SupportedPositions)

	roleTagZhMap = map[string]string{
		"Fighter":  "战士",
		"Mage":     "法师",
		"Assassin": "刺客",
		"Marksman": "射手",
		"Support":  "辅助",
		"Tank":     "坦克",
	}

	statShardNamesZh = map[int][2]string{
		5001: {"成长生命值", "+10~180 生命值（基于英雄等级）"},
		5005: {"攻速", "+10% 攻击速度"},
		5007: {"技能急速", "+8 技能急速"},
		5008: {"适应之力", "+9 适应之力（5.4 攻击力或 9 法术强度）"},
		5010: {"移动速度", "+2% 移动速度"},
		5011: {"基础生命值", "+65 生命值"},
		5013: {"韧性与减速抗性", "+10% 韧性与减速抗性"},
	}

	arenaRarityZh = map[int]string{
		1: "白银强化",
		4: "黄金强化",
		8: "棱彩强化",
	}

	mayhemRarityZh = map[int]string{
		1: "白银海克斯",
		4: "黄金海克斯",
		8: "棱彩海克斯",
	}

	htmlTagRe = regexp.MustCompile(`<[^>]+>`)
)

func buildLabelMap(opts []SelectOption) map[string]string {
	m := make(map[string]string, len(opts))
	for _, o := range opts {
		m[strings.ToLower(o.Key)] = o.Label
	}
	return m
}

func TranslateRegion(region string) string {
	k := strings.ToLower(strings.TrimSpace(region))
	if k == "" {
		k = "global"
	}
	if lbl, ok := regionLabelMap[k]; ok {
		return lbl
	}
	return strings.ToUpper(k)
}

func TranslateMode(mode string) string {
	k := strings.ToLower(strings.TrimSpace(mode))
	if lbl, ok := modeLabelMap[k]; ok {
		return lbl
	}
	return strings.ToUpper(k)
}

func TranslateTierFilter(tier string) string {
	k := strings.ToLower(strings.TrimSpace(tier))
	if lbl, ok := tierLabelMap[k]; ok {
		return lbl
	}
	return "翡翠及以上"
}

func TranslatePosition(pos string) string {
	k := strings.ToLower(strings.TrimSpace(pos))
	if k == "none" || k == "" {
		return "全位置"
	}
	if k == "bot" {
		k = "adc"
	}
	if lbl, ok := positionLabelMap[k]; ok {
		return lbl
	}
	return strings.ToUpper(k)
}

func FormatTierBadge(tier int) string {
	switch tier {
	case 0:
		return "OP"
	case 1:
		return "T1"
	case 2:
		return "T2"
	case 3:
		return "T3"
	case 4:
		return "T4"
	case 5:
		return "T5"
	default:
		if tier <= 0 {
			return "-"
		}
		return fmt.Sprintf("T%d", tier)
	}
}

func FormatGameLengthBucket(mark int) string {
	switch {
	case mark <= 0:
		return "0-25分"
	case mark == 25:
		return "25-30分"
	case mark == 30:
		return "30-35分"
	case mark == 35:
		return "35-40分"
	default:
		return fmt.Sprintf("%d+分", mark)
	}
}

func TranslateRoleTag(tag string) string {
	if zh, ok := roleTagZhMap[strings.TrimSpace(tag)]; ok {
		return zh
	}
	return tag
}

func CleanDescriptionHTML(raw string) string {
	s := strings.ReplaceAll(raw, "<br>", "\n")
	s = strings.ReplaceAll(s, "<br/>", "\n")
	s = strings.ReplaceAll(s, "<br />", "\n")
	s = strings.ReplaceAll(s, "<li>", "\n· ")
	s = htmlTagRe.ReplaceAllString(s, "")
	s = html.UnescapeString(s)
	lines := strings.Split(s, "\n")
	out := make([]string, 0, len(lines))
	for _, ln := range lines {
		ln = strings.TrimSpace(ln)
		if ln != "" {
			out = append(out, ln)
		}
	}
	return strings.Join(out, "\n")
}

func BuildMetaImgProxyURL(raw string) string {
	if strings.TrimSpace(raw) == "" {
		return ""
	}
	return "/api/v1/meta/img?u=" + url.QueryEscape(raw)
}

// ComputeLevelStat calculates exact LoL champion stat scaling at level [1..18].
func ComputeLevelStat(base, growth float64, level int) float64 {
	if level <= 1 {
		return base
	}
	n := float64(level - 1)
	return base + growth*n*(0.7025+0.0175*n)
}
