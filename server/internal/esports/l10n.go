package esports

import (
	"fmt"
	"net/url"
	"regexp"
	"strings"
	"unicode"
)

var cjkBracketTagRe = regexp.MustCompile(`\s*[\(（][^\)）]*[\)）]\s*`)

// IsOfficialWorldsOrMsiOverview validates whether a Leaguepedia OverviewPage/League/Region
// belongs to an official League of Legends World Championship (S-series) or Mid-Season Invitational (MSI),
// explicitly excluding regional finals, qualifiers, Rift Rivals, First Stand, or domestic play-ins.
func IsOfficialWorldsOrMsiOverview(overviewPage, league, region string) bool {
	ov := strings.TrimSpace(strings.ReplaceAll(overviewPage, "_", " "))
	lg := strings.TrimSpace(league)
	rg := strings.TrimSpace(region)
	if ov == "" {
		return false
	}
	lower := strings.ToLower(ov)

	// Reject domestic/regional qualifiers that sometimes tag League='World Championship' on Leaguepedia.
	domesticPrefixes := []string{
		"lpl/", "lck/", "lcs/", "lec/", "pcs/", "vcs/", "cblol/", "lla/", "ljl/", "lms/", "lco/", "tcl/", "lcl/",
		"na lcs/", "eu lcs/", "eu/", "na/", "korea/", "china/", "taiwan/", "apac/", "emea/",
	}
	for _, pref := range domesticPrefixes {
		if strings.HasPrefix(lower, pref) {
			return false
		}
	}
	rejectSubstrings := []string{
		"regional finals", "regional qualifier", "qualifier", "qualifiers",
		"worlds qualifying series", "all-star", "rift rivals", "academy",
		"challenger", "showmatch", "show match", "1v1", "teamfight", "wild rift",
		"promotion", "relegation", "circuit",
	}
	for _, bad := range rejectSubstrings {
		if strings.Contains(lower, bad) {
			return false
		}
	}

	switch lg {
	case "World Championship":
		return strings.EqualFold(rg, "International") ||
			strings.Contains(lower, "world championship")
	case "Mid-Season Invitational":
		return strings.EqualFold(rg, "International") ||
			strings.Contains(lower, "mid-season invitational")
	default:
		return false
	}
}

// EventTypeForLeague normalizes League to "Worlds" or "MSI".
func EventTypeForLeague(league, overviewPage string) string {
	lg := strings.ToLower(strings.TrimSpace(league))
	ov := strings.ToLower(strings.TrimSpace(overviewPage))
	if strings.Contains(lg, "mid-season") || strings.Contains(ov, "mid-season") {
		return "MSI"
	}
	if strings.Contains(lg, "world") || strings.Contains(ov, "world championship") || strings.Contains(ov, "world_championship") {
		return "Worlds"
	}
	return "Other"
}

// BaseTournamentKey merges stage subpages ("2024 Season World Championship/Main Event")
// back to their root edition overview ("2024 Season World Championship").
func BaseTournamentKey(overviewPage string) string {
	norm := strings.TrimSpace(strings.ReplaceAll(overviewPage, "_", " "))
	if idx := strings.IndexByte(norm, '/'); idx >= 0 {
		return strings.TrimSpace(norm[:idx])
	}
	return norm
}

// ExtractYear pulls a 4-digit year from DateStart/Year/OverviewPage, mapping Season 1..3 cleanly.
func ExtractYear(yearStr, dateStart, overviewPage string) int {
	for _, candidate := range []string{yearStr, dateStart} {
		c := strings.TrimSpace(candidate)
		if len(c) >= 4 && c[0] >= '1' && c[0] <= '2' {
			y := 0
			for i := 0; i < 4 && c[i] >= '0' && c[i] <= '9'; i++ {
				y = y*10 + int(c[i]-'0')
			}
			if y >= 2010 && y <= 2035 {
				return y
			}
		}
	}
	lower := strings.ToLower(overviewPage)
	switch {
	case strings.Contains(lower, "season 1 "):
		return 2011
	case strings.Contains(lower, "season 2 "):
		return 2012
	case strings.Contains(lower, "season 3 "):
		return 2013
	}
	for y := 2014; y <= 2030; y++ {
		if strings.Contains(overviewPage, fmt.Sprintf("%d", y)) {
			return y
		}
	}
	return 0
}

// TournamentShortCode produces compact edition badges like "S14" or "MSI 2024".
func TournamentShortCode(eventType string, year int, overviewPage string) string {
	lower := strings.ToLower(overviewPage)
	if eventType == "MSI" {
		if year >= 2015 {
			return fmt.Sprintf("MSI %d", year)
		}
		return "MSI"
	}
	switch {
	case strings.Contains(lower, "season 1 "):
		return "S1"
	case strings.Contains(lower, "season 2 "):
		return "S2"
	case strings.Contains(lower, "season 3 "):
		return "S3"
	case year >= 2014:
		return fmt.Sprintf("S%d", year-2010)
	default:
		return "Worlds"
	}
}

// TranslateTournamentName creates a clean Chinese edition name.
func TranslateTournamentName(eventType string, year int, overviewPage, fallbackName string) string {
	code := TournamentShortCode(eventType, year, overviewPage)
	if eventType == "MSI" {
		if year > 0 {
			return fmt.Sprintf("%d 季中冠军赛 (%s)", year, code)
		}
		return "英雄联盟季中冠军赛 (MSI)"
	}
	if eventType == "Worlds" {
		if year > 0 && strings.HasPrefix(code, "S") {
			return fmt.Sprintf("%d %s 全球总决赛 (Worlds)", year, code)
		}
		return "英雄联盟全球总决赛 (Worlds)"
	}
	if fallbackName != "" {
		return fallbackName
	}
	return overviewPage
}

var roleMap = map[string]string{
	"top":           "上单",
	"jungle":        "打野",
	"jungler":       "打野",
	"mid":           "中单",
	"middle":        "中单",
	"bot":           "下路",
	"adc":           "下路",
	"ad carry":      "下路",
	"support":       "辅助",
	"sup":           "辅助",
	"coach":         "教练",
	"head coach":    "主教练",
	"assistant coach": "助教",
	"sub":           "替补",
	"substitute":    "替补",
	"flex":          "摇摆位",
}

// TranslateRole localizes player/staff roles cleanly while handling multi-roles ("Top, Mid").
func TranslateRole(raw string) string {
	s := strings.TrimSpace(raw)
	if s == "" {
		return "未知位置"
	}
	parts := strings.FieldsFunc(s, func(r rune) bool {
		return r == ',' || r == '/' || r == ';'
	})
	var out []string
	seen := make(map[string]bool)
	for _, p := range parts {
		clean := strings.TrimSpace(p)
		if clean == "" {
			continue
		}
		key := strings.ToLower(clean)
		// Strip trailing parenthetical qualifiers like "Sub/Mid" or "Coach (Interim)"
		base := strings.TrimSpace(cjkBracketTagRe.ReplaceAllString(key, ""))
		cn := roleMap[key]
		if cn == "" {
			cn = roleMap[base]
		}
		if cn == "" {
			cn = clean
		}
		if !seen[cn] {
			seen[cn] = true
			out = append(out, cn)
		}
	}
	if len(out) == 0 {
		return s
	}
	return strings.Join(out, " / ")
}

// CanonicalPrimaryRole normalizes to one filterable Chinese bucket ("上单"/"打野"/"中单"/"下路"/"辅助"/"教练").
func CanonicalPrimaryRole(raw string) string {
	lower := strings.ToLower(raw)
	switch {
	case strings.Contains(lower, "top"):
		return "上单"
	case strings.Contains(lower, "jung"):
		return "打野"
	case strings.Contains(lower, "mid"):
		return "中单"
	case strings.Contains(lower, "bot") || strings.Contains(lower, "adc") || strings.Contains(lower, "carry"):
		return "下路"
	case strings.Contains(lower, "sup"):
		return "辅助"
	case strings.Contains(lower, "coach"):
		return "教练"
	default:
		return TranslateRole(raw)
	}
}

var regionMap = map[string]string{
	"china":         "LPL 中国大陆",
	"cn":            "LPL 中国大陆",
	"lpl":           "LPL 中国大陆",
	"korea":         "LCK 韩国",
	"kr":            "LCK 韩国",
	"lck":           "LCK 韩国",
	"emea":          "LEC 欧洲与中东非",
	"europe":        "LEC 欧洲",
	"eu":            "LEC 欧洲",
	"lec":           "LEC 欧洲",
	"eu lcs":        "EU LCS 欧洲",
	"north america": "LCS 北美",
	"na":            "LCS 北美",
	"lcs":           "LCS 北美",
	"na lcs":        "NA LCS 北美",
	"americas":      "LTA 美洲",
	"lta":           "LTA 美洲",
	"pacific":       "LCP 太平洋",
	"apac":          "LCP 亚太赛区",
	"lcp":           "LCP 太平洋",
	"pcs":           "PCS 太平洋",
	"lms":           "LMS 港澳台",
	"taiwan":        "港澳台",
	"tw":            "LMS/PCS 港澳台",
	"vietnam":       "VCS 越南",
	"vn":            "VCS 越南",
	"vcs":           "VCS 越南",
	"brazil":        "CBLOL 巴西",
	"br":            "CBLOL 巴西",
	"cblol":         "CBLOL 巴西",
	"latin america": "LLA 拉美",
	"lat":           "LLA 拉美",
	"lla":           "LLA 拉美",
	"japan":         "LJL 日本",
	"jp":            "LJL 日本",
	"ljl":           "LJL 日本",
	"oceania":       "LCO 大洋洲",
	"oce":           "LCO 大洋洲",
	"lco":           "LCO 大洋洲",
	"turkey":        "TCL 土耳其",
	"tr":            "TCL 土耳其",
	"tcl":           "TCL 土耳其",
	"cis":           "LCL 独联体",
	"lcl":           "LCL 独联体",
	"sea":           "SEA 东南亚",
	"international": "全球国际赛区",
	"wildcard":      "外卡赛区",
}

// TranslateRegion localizes esports regions/leagues.
func TranslateRegion(raw string) string {
	clean := strings.TrimSpace(raw)
	if clean == "" {
		return "未分配赛区"
	}
	if cn, ok := regionMap[strings.ToLower(clean)]; ok {
		return cn
	}
	return clean
}

var countryMap = map[string]string{
	"south korea":      "韩国",
	"korea":            "韩国",
	"china":            "中国",
	"taiwan":           "中国台湾",
	"hong kong":        "中国香港",
	"macau":            "中国澳门",
	"united states":    "美国",
	"usa":              "美国",
	"canada":           "加拿大",
	"denmark":          "丹麦",
	"sweden":           "瑞典",
	"germany":          "德国",
	"france":           "法国",
	"poland":           "波兰",
	"spain":            "西班牙",
	"united kingdom":   "英国",
	"england":          "英国",
	"scotland":         "英国",
	"netherlands":      "荷兰",
	"belgium":          "比利时",
	"slovenia":         "斯洛文尼亚",
	"czech republic":   "捷克",
	"czechia":          "捷克",
	"slovakia":         "斯洛伐克",
	"australia":        "澳大利亚",
	"new zealand":      "新西兰",
	"vietnam":          "越南",
	"japan":            "日本",
	"brazil":           "巴西",
	"turkey":           "土耳其",
	"russia":           "俄罗斯",
	"ukraine":          "乌克兰",
	"romania":          "罗马尼亚",
	"greece":           "希腊",
	"norway":           "挪威",
	"finland":          "芬兰",
	"singapore":        "新加坡",
	"malaysia":         "马来西亚",
	"thailand":         "泰国",
	"philippines":      "菲律宾",
	"indonesia":        "印度尼西亚",
	"argentina":        "阿根廷",
	"chile":            "智利",
	"mexico":           "墨西哥",
	"peru":             "秘鲁",
	"colombia":         "哥伦比亚",
	"hungary":          "匈牙利",
	"croatia":          "克罗地亚",
	"serbia":           "塞尔维亚",
	"bulgaria":         "保加利亚",
	"israel":           "以色列",
	"armenia":          "亚美尼亚",
	"switzerland":      "瑞士",
	"austria":          "奥地利",
	"portugal":         "葡萄牙",
	"italy":            "意大利",
	"estonia":          "爱沙尼亚",
	"latvia":           "拉脱维亚",
	"lithuania":        "立陶宛",
	"iceland":          "冰岛",
	"ireland":          "爱尔兰",
}

// TranslateCountry maps English nationality strings to Chinese.
func TranslateCountry(raw string) string {
	clean := strings.TrimSpace(raw)
	if clean == "" {
		return "未知"
	}
	if cn, ok := countryMap[strings.ToLower(clean)]; ok {
		return cn
	}
	return clean
}

var teamNameMap = map[string]string{
	"t1":                          "T1",
	"sk telecom t1":               "SKT T1",
	"sk telecom t1 k":             "SKT T1 K",
	"gen.g":                       "Gen.G",
	"gen.g esports":               "Gen.G",
	"samsung galaxy":              "SSG",
	"samsung white":               "SSW",
	"samsung blue":                "SSB",
	"bilibili gaming":             "BLG",
	"edward gaming":               "EDG",
	"invictus gaming":             "IG",
	"funplus phoenix":             "FPX",
	"royal never give up":         "RNG",
	"star horn royal club":        "SHRC",
	"royal club":                  "RYL",
	"top esports":                 "TES",
	"jd gaming":                   "JDG",
	"weibo gaming":                "WBG",
	"weibogaming":                 "WBG",
	"suning":                      "SN",
	"lng esports":                 "LNG",
	"suzhou lng esports":          "LNG",
	"anyone's legend":             "AL",
	"team we":                     "WE",
	"omg":                         "OMG",
	"oh my god":                   "OMG",
	"lgd gaming":                  "LGD",
	"drx":                         "DRX",
	"dragonx":                     "DRX",
	"dplus kia":                   "DK",
	"dwg kia":                     "DK",
	"damwon gaming":               "DWG",
	"hanwha life esports":         "HLE",
	"rox tigers":                  "ROX",
	"koo tigers":                  "KOO",
	"kt rolster":                  "KT",
	"taipei assassins":            "TPA",
	"fnatic":                      "FNC",
	"g2 esports":                  "G2",
	"cloud9":                      "C9",
	"cloud9 kia":                  "C9",
	"team liquid":                 "TL",
	"team solomid":                "TSM",
	"tsm":                         "TSM",
	"flyquest":                    "FLY",
	"mad lions":                   "MAD",
	"mad lions koi":               "MDK",
	"movistar koi":                "MKOI",
	"karmine corp":                "KC",
	"psg talon":                   "PSG",
	"ctbc flying oyster":          "CFO",
	"gam esports":                 "GAM",
	"moscow five":                 "M5",
	"azubu frost":                 "AZF",
	"counter logic gaming":        "CLG",
	"counter logic gaming europe": "CLG.EU",
	"flash wolves":                "FW",
	"ahq e-sports club":           "ahq",
	"100 thieves":                 "100T",
	"pain gaming":                 "PNG",
	"detonation focusme":          "DFM",
	"estrals esports":             "EST",
}

// TranslateTeamName returns the canonical short/common English esports club name without Chinese translations.
func TranslateTeamName(raw string) string {
	clean := strings.TrimSpace(raw)
	if clean == "" {
		return ""
	}
	if canonical, ok := teamNameMap[strings.ToLower(clean)]; ok {
		return canonical
	}
	stripped := strings.TrimSpace(cjkBracketTagRe.ReplaceAllString(clean, ""))
	if stripped != "" {
		if canonical, ok := teamNameMap[strings.ToLower(stripped)]; ok {
			return canonical
		}
		return stripped
	}
	return clean
}

var playerKnownZh = map[string]string{
	"faker":      "李相赫（大魔王）",
	"uzi":        "简自豪（狂小狗）",
	"theshy":     "姜承録（TheShy）",
	"rookie":     "宋义进（肉鸡）",
	"deft":       "金赫奎（羊驼）",
	"chovy":      "郑志勋（Chovy）",
	"knight":     "卓定（左手）",
	"bin":        "陈泽彬（阿斌）",
	"jackeylove": "喻文波（阿水）",
	"clearlove":  "明凯（厂长）",
	"xiaohu":     "李元浩（小虎）",
	"meiko":      "田野（Meiko）",
	"ming":       "史森明（小明）",
	"keria":      "柳岷析（小K）",
	"gumayusi":   "李珉炯（小吕布）",
	"zeus":       "崔祐齐（宙斯）",
	"oner":       "文炫竣（Oner）",
	"doran":      "崔玄准（多兰）",
	"showmaker":  "许秀（许哥）",
	"canyon":     "金建敷（三叔）",
	"ruler":      "朴载赫（尺帝）",
	"viper":      "朴到贤（Viper）",
	"scout":      "李汭燦（小学弟）",
	"tian":       "高天亮（小天）",
	"doinb":      "金泰相（Doinb）",
	"crisp":      "刘青松（撕少）",
	"gimgoon":    "金韩泉（贡子哥）",
	"lwx":        "林炜翔（翔哥）",
	"ning":       "高振宁（宁王）",
	"baolan":     "王柳毅（宝蓝）",
	"flandre":    "李炫君（圣枪哥）",
	"jiejie":     "赵礼杰（Jiejie）",
	"wei":        "闫扬威（Wei）",
	"gala":       "陈伟（GALA）",
	"369":        "白家浩（369）",
	"elk":        "赵嘉豪（Elk）",
	"on":         "骆文俊（ON）",
	"xun":        "彭立勋（Xun）",
	"beryl":      "赵乾熙（原神哥）",
	"zeka":       "金建佑（Zeka）",
	"kingen":     "黄星勋（Kingen）",
	"pyosik":     "洪畅贤（小P）",
	"peanut":     "韩王浩（小花生）",
	"smeb":       "宋京浩（Smeb）",
	"mata":       "赵世衡（Mata）",
	"imp":        "具晟彬（小婊砸）",
	"bengi":      "裴性雄（笨鸡）",
	"marin":      "张庆欢（马润）",
	"wolf":       "李宰宛（Wolf）",
	"bang":       "裴浚植（Bang）",
	"ambition":   "姜赞镕（安掌门）",
	"crown":      "李民皓（皇冠哥）",
	"cuvee":      "李成镇（CuVee）",
	"corejj":     "曹容仁（CoreJJ）",
	"nuguri":     "张夏权（牛古力）",
	"ghost":      "张容准（Ghost）",
	"khan":       "金东河（汉子哥）",
	"caps":       "拉斯穆斯·温特（Caps）",
	"perkz":      "卢卡·佩尔科维奇（阿P）",
	"rekkles":    "马丁·拉尔森（欧成）",
	"bjergsen":   "索伦·比约格森（比尔森）",
	"doublelift": "彭亦亮（大师兄）",
	"yagao":      "曾奇（牙膏）",
	"kanavi":     "徐进赫（Kanavi）",
	"tarzan":     "李承勇（Tarzan）",
	"peyz":       "金修焕（Peyz）",
	"lehends":    "孙施尤（Lehends）",
	"kiin":       "金基仁（Kiin）",
	"delight":    "刘焕中（Delight）",
	"missing":    "娄运峰（Missing）",
	"hang":       "付明航（Hang）",
	"light":      "王光宇（Light）",
	"crème":      "林坚（小奶油）",
	"creme":      "林坚（小奶油）",
	"sofm":       "黎光维（大越子）",
	"mlxg":       "刘世宇（香锅）",
	"letme":      "严君泽（让帝）",
	"karsa":      "洪浩轩（咖萨）",
	"swordart":   "胡硕杰（蛇蛇）",
	"maple":      "黄熠棠（Maple）",
	"toyz":       "刘伟健（Toyz）",
	"bebe":       "张博为（Bebe）",
	"xpeke":      "恩里克·塞德诺（xPeke）",
	"jankos":     "马尔钦·扬科夫斯基（一血王）",
	"wunder":     "马丁·汉森（Wunder）",
	"mikyx":      "米哈埃尔·梅勒（Mikyx）",
	"hylissang":  "兹德拉夫茨·加拉博夫",
	"kuro":       "李瑞行（Kuro）",
	"pray":       "金钟仁（鼠王）",
	"gorilla":    "姜范现（GorillA）",
	"score":      "高东彬（Score）",
	"bdd":        "郭普成（Bdd）",
	"teddy":      "朴辰成（机长）",
	"clid":       "金太敏（Clid）",
	"effort":     "李相浩（Effort）",
	"hoit":       "柳浩成（Hoit）",
	"cryin":      "袁成伟（果子哥）",
	"doomsday":   "末日",
	"kramer":     "河悰勋（Kramer）",
	"angel":      "向涛（黑天使）",
	"huanfeng":   "唐焕烽（海边少年）",
	"breath":     "陈晨（呼吸哥）",
	"ale":        "胡嘉乐（阿乐）",
	"kaiser":     "诺曼·凯泽",
	"elyoya":     "哈维尔·普拉德斯",
	"hans sama":  "史蒂文·利夫",
	"brokenblade": "塞尔根·切利克",
	"impact":     "郑彦永（大木）",
	"blaber":     "罗伯特·黄",
	"inspired":   "卡茨佩尔·斯沃马",
	"bwipo":      "加布里埃尔·劳",
	"cuzz":       "文友赞（Cuzz）",
	"aiming":     "金河蓝（Aiming）",
	"kelin":      "徐亨圭（Kellin）",
	"kellin":     "徐亨圭（Kellin）",
	"rascal":     "金光熙（哥）",
	"deokdam":    "徐大吉（Deokdam）",
	"kkoma":      "金正均（kkOma 教练）",
	"tom (im jae-hyeon)": "任载贤（Tom 教练）",
	"tabe":       "王柏勤（Tabe 教练）",
	"homme":      "尹成荣（Homme 教练）",
	"daeny":      "梁大仁（Daeny 教练）",
	"maokai":     "杨济胜（茂凯教练）",
	"kim (kim jeong-soo)": "金晶洙（Kim 教练）",
	"faker ":     "李相赫（大魔王）",
}

// ContainsHan reports whether s contains at least one CJK unified ideograph (e.g., Chinese players' NativeName).
func ContainsHan(s string) bool {
	for _, r := range s {
		if unicode.Is(unicode.Han, r) {
			return true
		}
	}
	return false
}

// TranslatePlayerName produces the best localized Chinese display name for a player.
func TranslatePlayerName(id, nativeName, nameFull string) string {
	key := strings.ToLower(strings.TrimSpace(id))
	if zh, ok := playerKnownZh[key]; ok {
		return zh
	}
	if ContainsHan(nativeName) {
		return fmt.Sprintf("%s (%s)", strings.TrimSpace(nativeName), strings.TrimSpace(id))
	}
	if strings.TrimSpace(nativeName) != "" && !strings.EqualFold(strings.TrimSpace(nativeName), strings.TrimSpace(id)) {
		return fmt.Sprintf("%s (%s)", strings.TrimSpace(id), strings.TrimSpace(nativeName))
	}
	if strings.TrimSpace(nameFull) != "" && !strings.EqualFold(strings.TrimSpace(nameFull), strings.TrimSpace(id)) {
		return fmt.Sprintf("%s (%s)", strings.TrimSpace(id), strings.TrimSpace(nameFull))
	}
	return strings.TrimSpace(id)
}

// ExtractChineseRealName extracts pure localized name when NativeName has Chinese or known map exists.
func ExtractChineseRealName(id, nativeName, nameFull string) string {
	key := strings.ToLower(strings.TrimSpace(id))
	if zh, ok := playerKnownZh[key]; ok {
		return zh
	}
	if ContainsHan(nativeName) {
		return strings.TrimSpace(nativeName)
	}
	if strings.TrimSpace(nativeName) != "" {
		return strings.TrimSpace(nativeName)
	}
	return strings.TrimSpace(nameFull)
}

// FinalsMvpRecord records verified Worlds & MSI Finals MVPs.
type FinalsMvpRecord struct {
	BaseKey string
	Player  string
}

var verifiedFinalsMvps = map[string]string{
	"2014 Season World Championship": "Mata",
	"2015 Season World Championship": "MaRin",
	"2016 Season World Championship": "Faker",
	"2017 Season World Championship": "Ruler",
	"2018 Season World Championship": "Ning",
	"2019 Season World Championship": "Tian",
	"2020 Season World Championship": "Canyon",
	"2021 Season World Championship": "Scout",
	"2022 Season World Championship": "Kingen",
	"2023 Season World Championship": "Zeus",
	"2024 Season World Championship": "Faker",
	"2015 Mid-Season Invitational":   "Clearlove",
	"2016 Mid-Season Invitational":   "Faker",
	"2017 Mid-Season Invitational":   "Wolf",
	"2018 Mid-Season Invitational":   "Uzi",
	"2019 Mid-Season Invitational":   "Caps",
	"2021 Mid-Season Invitational":   "GALA",
	"2022 Mid-Season Invitational":   "Wei",
	"2023 Mid-Season Invitational":   "Knight",
	"2024 Mid-Season Invitational":   "Lehends",
}

// LookupFinalsMVP returns the official Finals MVP player ID for a given base tournament overview page, if known.
func LookupFinalsMVP(baseKey string) string {
	return verifiedFinalsMvps[baseKey]
}

// FormatPlacementLabel converts numeric or range placements into standard Chinese esports tier labels (冠军/亚军/四强/八强/十六强).
func FormatPlacementLabel(placeNum int, placeRaw string) string {
	raw := strings.TrimSpace(placeRaw)
	lower := strings.ToLower(strings.ReplaceAll(raw, "–", "-"))
	switch placeNum {
	case 1:
		return "冠军"
	case 2:
		return "亚军"
	case 3, 4:
		return "四强"
	case 5, 6, 7, 8:
		return "八强"
	}
	if strings.Contains(lower, "3-4") || lower == "3rd-4th" || lower == "3" || lower == "4" {
		return "四强"
	}
	if strings.Contains(lower, "5-8") || strings.Contains(lower, "5-6") || strings.Contains(lower, "7-8") {
		return "八强"
	}
	if (placeNum >= 9 && placeNum <= 16) || strings.Contains(lower, "9-16") || strings.Contains(lower, "9-12") || strings.Contains(lower, "13-16") {
		return "十六强"
	}
	if placeNum >= 17 && placeNum <= 24 {
		return "入围/小组"
	}
	if placeNum > 24 {
		return fmt.Sprintf("第 %d 名", placeNum)
	}
	if raw == "" || raw == "-" {
		return "-"
	}
	return raw
}

// FormatHonorTitle builds clean Chinese placement titles strictly for Worlds & MSI.
func FormatHonorTitle(eventType string, year int, code string, placeNum int, placeRaw string, isMvp bool) string {
	prefix := strings.TrimSpace(code)
	if eventType == "MSI" && (prefix == "" || strings.EqualFold(prefix, "MSI")) && year > 0 {
		prefix = fmt.Sprintf("MSI %d", year)
	}
	if isMvp {
		if eventType == "MSI" {
			if strings.HasPrefix(strings.ToUpper(prefix), "MSI") {
				return fmt.Sprintf("%s 决赛 MVP (FMVP)", prefix)
			}
			return fmt.Sprintf("%s MSI 决赛 MVP (FMVP)", prefix)
		}
		return fmt.Sprintf("%s Worlds FMVP", prefix)
	}
	tier := FormatPlacementLabel(placeNum, placeRaw)
	if eventType == "MSI" {
		if strings.HasPrefix(strings.ToUpper(prefix), "MSI") {
			return fmt.Sprintf("%s %s", prefix, tier)
		}
		return fmt.Sprintf("%s MSI %s", prefix, tier)
	}
	return fmt.Sprintf("%s Worlds %s", prefix, tier)
}

// ParseDelimiterList splits Leaguepedia Cargo multi-value fields separated by ";;".
func ParseDelimiterList(raw string) []string {
	if strings.TrimSpace(raw) == "" {
		return nil
	}
	parts := strings.Split(raw, ";;")
	out := make([]string, 0, len(parts))
	for _, p := range parts {
		out = append(out, strings.TrimSpace(p))
	}
	return out
}

// ParseCommaList splits comma-separated ban/pick lists cleanly.
func ParseCommaList(raw string) []string {
	if strings.TrimSpace(raw) == "" {
		return nil
	}
	parts := strings.Split(raw, ",")
	out := make([]string, 0, len(parts))
	for _, p := range parts {
		if t := strings.TrimSpace(p); t != "" && !strings.EqualFold(t, "none") {
			out = append(out, t)
		}
	}
	return out
}

var (
	brTagRe      = regexp.MustCompile(`(?i)<br\s*/?>`)
	htmlTagRe    = regexp.MustCompile(`<[^>]+>`)
	quotedLblRe  = regexp.MustCompile(`'([A-Za-z0-9_]{1,8}:)'`)
	multiSpaceRe = regexp.MustCompile(`\s{2,}`)
)

// CleanWikitext strips wiki markup (<br>, '', "", HTML tags) into clean readable text.
func CleanWikitext(raw string) string {
	s := strings.TrimSpace(raw)
	if s == "" {
		return ""
	}
	s = brTagRe.ReplaceAllString(s, " · ")
	s = htmlTagRe.ReplaceAllString(s, "")
	s = strings.ReplaceAll(s, "'''", "")
	s = strings.ReplaceAll(s, "''", "")
	s = quotedLblRe.ReplaceAllString(s, "$1")
	s = strings.ReplaceAll(s, "\"\"", "")
	s = strings.ReplaceAll(s, `\"`, "")
	s = strings.Trim(s, "\"' ")
	return strings.TrimSpace(multiSpaceRe.ReplaceAllString(s, " "))
}

// ParseSoloqueueIDs normalizes MediaWiki formatted soloqueue account lists into clean "Region: IGN" items.
func ParseSoloqueueIDs(raw string) []string {
	if strings.TrimSpace(raw) == "" {
		return nil
	}
	normalized := brTagRe.ReplaceAllString(raw, "\n")
	parts := strings.FieldsFunc(normalized, func(r rune) bool {
		return r == '\n' || r == ',' || r == ';'
	})
	out := make([]string, 0, len(parts))
	for _, p := range parts {
		clean := CleanWikitext(p)
		if clean != "" {
			out = append(out, clean)
		}
	}
	return out
}

// BuildBilibiliVideoSearchURL builds a clean Bilibili match VOD search URL.
func BuildBilibiliVideoSearchURL(terms ...string) string {
	var clean []string
	for _, t := range terms {
		if s := strings.TrimSpace(t); s != "" {
			clean = append(clean, s)
		}
	}
	if len(clean) == 0 {
		return "https://search.bilibili.com/all?keyword=LoL+Worlds"
	}
	return "https://search.bilibili.com/all?keyword=" + url.QueryEscape(strings.Join(clean, " "))
}

// BuildYouTubeVideoSearchURL builds a YouTube match VOD search URL when a direct VOD URL is absent.
func BuildYouTubeVideoSearchURL(terms ...string) string {
	var clean []string
	for _, t := range terms {
		if s := strings.TrimSpace(t); s != "" {
			clean = append(clean, s)
		}
	}
	if len(clean) == 0 {
		return "https://www.youtube.com/results?search_query=LoL+Esports"
	}
	return "https://www.youtube.com/results?search_query=" + url.QueryEscape(strings.Join(clean, " "))
}
