using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace RuneterraVault.Core.Services;

public sealed class EsportsChampionRef
{
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("name_en")] public string NameEn { get; set; } = "";
    [JsonPropertyName("name_zh")] public string NameZh { get; set; } = "";
    [JsonPropertyName("title_zh")] public string TitleZh { get; set; } = "";
    [JsonPropertyName("icon_url")] public string IconUrl { get; set; } = "";
}

public sealed class EsportsTournamentSummary
{
    [JsonPropertyName("overview_page")] public string OverviewPage { get; set; } = "";
    [JsonPropertyName("sub_pages")] public List<string> SubPages { get; set; } = new();
    [JsonPropertyName("event_type")] public string EventType { get; set; } = "";
    [JsonPropertyName("code")] public string Code { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("name_zh")] public string NameZh { get; set; } = "";
    [JsonPropertyName("year")] public int Year { get; set; }
    [JsonPropertyName("date_start")] public string DateStart { get; set; } = "";
    [JsonPropertyName("date_end")] public string DateEnd { get; set; } = "";
    [JsonPropertyName("region")] public string Region { get; set; } = "";
    [JsonPropertyName("country")] public string Country { get; set; } = "";
    [JsonPropertyName("country_zh")] public string CountryZh { get; set; } = "";
    [JsonPropertyName("prizepool")] public string Prizepool { get; set; } = "";
    [JsonPropertyName("champion")] public string Champion { get; set; } = "";
    [JsonPropertyName("champion_zh")] public string ChampionZh { get; set; } = "";
    [JsonPropertyName("champion_logo_url")] public string ChampionLogoUrl { get; set; } = "";
    [JsonPropertyName("runner_up")] public string RunnerUp { get; set; } = "";
    [JsonPropertyName("runner_up_zh")] public string RunnerUpZh { get; set; } = "";
    [JsonPropertyName("runner_up_logo_url")] public string RunnerUpLogoUrl { get; set; } = "";
    [JsonPropertyName("finals_mvp")] public string FinalsMvp { get; set; } = "";
    [JsonPropertyName("team_count")] public int TeamCount { get; set; }
    [JsonPropertyName("participant_count")] public int ParticipantCount { get; set; }
    [JsonPropertyName("league_logo_url")] public string LeagueLogoUrl { get; set; } = "";
}

public sealed class EsportsHonorItem
{
    [JsonPropertyName("tournament_page")] public string TournamentPage { get; set; } = "";
    [JsonPropertyName("event_type")] public string EventType { get; set; } = "";
    [JsonPropertyName("code")] public string Code { get; set; } = "";
    [JsonPropertyName("year")] public int Year { get; set; }
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("team")] public string Team { get; set; } = "";
    [JsonPropertyName("team_zh")] public string TeamZh { get; set; } = "";
    [JsonPropertyName("team_logo_url")] public string TeamLogoUrl { get; set; } = "";
    [JsonPropertyName("place_number")] public int PlaceNumber { get; set; }
    [JsonPropertyName("is_champion")] public bool IsChampion { get; set; }
    [JsonPropertyName("is_mvp")] public bool IsMvp { get; set; }
}

public sealed class EsportsTournamentAppearance
{
    [JsonPropertyName("tournament_page")] public string TournamentPage { get; set; } = "";
    [JsonPropertyName("tournament_name")] public string TournamentName { get; set; } = "";
    [JsonPropertyName("event_type")] public string EventType { get; set; } = "";
    [JsonPropertyName("code")] public string Code { get; set; } = "";
    [JsonPropertyName("year")] public int Year { get; set; }
    [JsonPropertyName("team")] public string Team { get; set; } = "";
    [JsonPropertyName("team_zh")] public string TeamZh { get; set; } = "";
    [JsonPropertyName("team_logo_url")] public string TeamLogoUrl { get; set; } = "";
    [JsonPropertyName("role")] public string Role { get; set; } = "";
    [JsonPropertyName("role_zh")] public string RoleZh { get; set; } = "";
    [JsonPropertyName("place")] public string Place { get; set; } = "";
    [JsonPropertyName("place_number")] public int PlaceNumber { get; set; }
    [JsonPropertyName("prize_usd")] public string PrizeUsd { get; set; } = "";
}

public sealed class EsportsPlayerSummary
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("overview_page")] public string OverviewPage { get; set; } = "";
    [JsonPropertyName("display_name")] public string DisplayName { get; set; } = "";
    [JsonPropertyName("name_zh")] public string NameZh { get; set; } = "";
    [JsonPropertyName("native_name")] public string NativeName { get; set; } = "";
    [JsonPropertyName("name_full")] public string NameFull { get; set; } = "";
    [JsonPropertyName("role")] public string Role { get; set; } = "";
    [JsonPropertyName("role_zh")] public string RoleZh { get; set; } = "";
    [JsonPropertyName("role_bucket")] public string RoleBucket { get; set; } = "";
    [JsonPropertyName("team")] public string Team { get; set; } = "";
    [JsonPropertyName("team_zh")] public string TeamZh { get; set; } = "";
    [JsonPropertyName("team_logo_url")] public string TeamLogoUrl { get; set; } = "";
    [JsonPropertyName("region")] public string Region { get; set; } = "";
    [JsonPropertyName("region_zh")] public string RegionZh { get; set; } = "";
    [JsonPropertyName("country")] public string Country { get; set; } = "";
    [JsonPropertyName("country_zh")] public string CountryZh { get; set; } = "";
    [JsonPropertyName("age")] public string Age { get; set; } = "";
    [JsonPropertyName("is_retired")] public bool IsRetired { get; set; }
    [JsonPropertyName("portrait_url")] public string PortraitUrl { get; set; } = "";
    [JsonPropertyName("worlds_appearances")] public int WorldsAppearances { get; set; }
    [JsonPropertyName("msi_appearances")] public int MsiAppearances { get; set; }
    [JsonPropertyName("worlds_championships")] public int WorldsChampionships { get; set; }
    [JsonPropertyName("msi_championships")] public int MsiChampionships { get; set; }
    [JsonPropertyName("latest_year")] public int LatestYear { get; set; }
    [JsonPropertyName("best_finish_number")] public int BestFinishNumber { get; set; }
    [JsonPropertyName("best_honor_label")] public string BestHonorLabel { get; set; } = "";
    [JsonPropertyName("honors")] public List<EsportsHonorItem> Honors { get; set; } = new();
    [JsonPropertyName("events_played")] public List<string> EventsPlayed { get; set; } = new();
}

public sealed class EsportsOverviewResponse
{
    [JsonPropertyName("worlds")] public List<EsportsTournamentSummary> Worlds { get; set; } = new();
    [JsonPropertyName("msi")] public List<EsportsTournamentSummary> Msi { get; set; } = new();
    [JsonPropertyName("hot_players")] public List<EsportsPlayerSummary> HotPlayers { get; set; } = new();
    [JsonPropertyName("total_players")] public int TotalPlayers { get; set; }
    [JsonPropertyName("region_facets")] public List<string> RegionFacets { get; set; } = new();
    [JsonPropertyName("role_facets")] public List<string> RoleFacets { get; set; } = new();
    [JsonPropertyName("champions_zh_count")] public int ChampionsZhCount { get; set; }
    [JsonPropertyName("updated_at")] public string UpdatedAt { get; set; } = "";
    [JsonPropertyName("data_source")] public string DataSource { get; set; } = "";
    [JsonPropertyName("notice")] public string Notice { get; set; } = "";
}

public sealed class EsportsPlayersSearchResponse
{
    [JsonPropertyName("items")] public List<EsportsPlayerSummary> Items { get; set; } = new();
    [JsonPropertyName("total")] public int Total { get; set; }
    [JsonPropertyName("region_facets")] public List<string> RegionFacets { get; set; } = new();
    [JsonPropertyName("role_facets")] public List<string> RoleFacets { get; set; } = new();
}

public sealed class EsportsRosterMember
{
    [JsonPropertyName("player_id")] public string PlayerId { get; set; } = "";
    [JsonPropertyName("display_name")] public string DisplayName { get; set; } = "";
    [JsonPropertyName("role")] public string Role { get; set; } = "";
    [JsonPropertyName("role_zh")] public string RoleZh { get; set; } = "";
    [JsonPropertyName("flag")] public string Flag { get; set; } = "";
    [JsonPropertyName("country_zh")] public string CountryZh { get; set; } = "";
    [JsonPropertyName("portrait_url")] public string PortraitUrl { get; set; } = "";
}

public sealed class EsportsTeamStanding
{
    [JsonPropertyName("place")] public string Place { get; set; } = "";
    [JsonPropertyName("place_label")] public string PlaceLabel { get; set; } = "";
    [JsonPropertyName("place_number")] public int PlaceNumber { get; set; }
    [JsonPropertyName("team")] public string Team { get; set; } = "";
    [JsonPropertyName("team_zh")] public string TeamZh { get; set; } = "";
    [JsonPropertyName("team_short")] public string TeamShort { get; set; } = "";
    [JsonPropertyName("team_logo_url")] public string TeamLogoUrl { get; set; } = "";
    [JsonPropertyName("region")] public string Region { get; set; } = "";
    [JsonPropertyName("region_zh")] public string RegionZh { get; set; } = "";
    [JsonPropertyName("prize")] public string Prize { get; set; } = "";
    [JsonPropertyName("prize_usd")] public string PrizeUsd { get; set; } = "";
    [JsonPropertyName("phase")] public string Phase { get; set; } = "";
    [JsonPropertyName("roster")] public List<EsportsRosterMember> Roster { get; set; } = new();
}

public sealed class EsportsMatchEntry
{
    [JsonPropertyName("match_id")] public string MatchId { get; set; } = "";
    [JsonPropertyName("tab")] public string Tab { get; set; } = "";
    [JsonPropertyName("round")] public string Round { get; set; } = "";
    [JsonPropertyName("n_match_in_tab")] public int NMatchInTab { get; set; }
    [JsonPropertyName("n_tab_in_page")] public int NTabInPage { get; set; }
    [JsonPropertyName("best_of")] public string BestOf { get; set; } = "";
    [JsonPropertyName("team1")] public string Team1 { get; set; } = "";
    [JsonPropertyName("team1_zh")] public string Team1Zh { get; set; } = "";
    [JsonPropertyName("team1_logo")] public string Team1Logo { get; set; } = "";
    [JsonPropertyName("team2")] public string Team2 { get; set; } = "";
    [JsonPropertyName("team2_zh")] public string Team2Zh { get; set; } = "";
    [JsonPropertyName("team2_logo")] public string Team2Logo { get; set; } = "";
    [JsonPropertyName("score1")] public string Score1 { get; set; } = "";
    [JsonPropertyName("score2")] public string Score2 { get; set; } = "";
    [JsonPropertyName("winner")] public string Winner { get; set; } = "";
    [JsonPropertyName("datetime_utc")] public string DateTimeUtc { get; set; } = "";
    [JsonPropertyName("vod_highlight_url")] public string VodHighlightUrl { get; set; } = "";
    [JsonPropertyName("vod_interview_url")] public string VodInterviewUrl { get; set; } = "";
    [JsonPropertyName("bilibili_url")] public string BilibiliUrl { get; set; } = "";
    [JsonPropertyName("youtube_url")] public string YouTubeUrl { get; set; } = "";
}

public sealed class EsportsGameEntry
{
    [JsonPropertyName("game_id")] public string GameId { get; set; } = "";
    [JsonPropertyName("match_id")] public string MatchId { get; set; } = "";
    [JsonPropertyName("game_in_match")] public int GameInMatch { get; set; }
    [JsonPropertyName("team1")] public string Team1 { get; set; } = "";
    [JsonPropertyName("team2")] public string Team2 { get; set; } = "";
    [JsonPropertyName("winner")] public string Winner { get; set; } = "";
    [JsonPropertyName("gamelength")] public string Gamelength { get; set; } = "";
    [JsonPropertyName("patch")] public string Patch { get; set; } = "";
    [JsonPropertyName("datetime_utc")] public string DateTimeUtc { get; set; } = "";
    [JsonPropertyName("team1_bans")] public List<EsportsChampionRef> Team1Bans { get; set; } = new();
    [JsonPropertyName("team2_bans")] public List<EsportsChampionRef> Team2Bans { get; set; } = new();
    [JsonPropertyName("team1_picks")] public List<EsportsChampionRef> Team1Picks { get; set; } = new();
    [JsonPropertyName("team2_picks")] public List<EsportsChampionRef> Team2Picks { get; set; } = new();
    [JsonPropertyName("vod_url")] public string VodUrl { get; set; } = "";
    [JsonPropertyName("bilibili_url")] public string BilibiliUrl { get; set; } = "";
    [JsonPropertyName("youtube_url")] public string YouTubeUrl { get; set; } = "";
}

public sealed class EsportsChampionPickStat
{
    [JsonPropertyName("champion")] public EsportsChampionRef Champion { get; set; } = new();
    [JsonPropertyName("picks")] public int Picks { get; set; }
    [JsonPropertyName("bans")] public int Bans { get; set; }
    [JsonPropertyName("wins")] public int Wins { get; set; }
    [JsonPropertyName("win_rate")] public double WinRate { get; set; }
    [JsonPropertyName("presence_pct")] public double PresencePct { get; set; }
}

public sealed class EsportsTournamentDetailResponse
{
    [JsonPropertyName("summary")] public EsportsTournamentSummary Summary { get; set; } = new();
    [JsonPropertyName("standings")] public List<EsportsTeamStanding> Standings { get; set; } = new();
    [JsonPropertyName("matches")] public List<EsportsMatchEntry> Matches { get; set; } = new();
    [JsonPropertyName("games")] public List<EsportsGameEntry> Games { get; set; } = new();
    [JsonPropertyName("champion_stats")] public List<EsportsChampionPickStat> ChampionStats { get; set; } = new();
    [JsonPropertyName("total_games")] public int TotalGames { get; set; }
}

public sealed class EsportsPlayerAggregateStats
{
    [JsonPropertyName("games")] public int Games { get; set; }
    [JsonPropertyName("wins")] public int Wins { get; set; }
    [JsonPropertyName("losses")] public int Losses { get; set; }
    [JsonPropertyName("win_rate")] public double WinRate { get; set; }
    [JsonPropertyName("avg_kills")] public double AvgKills { get; set; }
    [JsonPropertyName("avg_deaths")] public double AvgDeaths { get; set; }
    [JsonPropertyName("avg_assists")] public double AvgAssists { get; set; }
    [JsonPropertyName("kda")] public double Kda { get; set; }
    [JsonPropertyName("avg_cs")] public double AvgCs { get; set; }
    [JsonPropertyName("avg_gold")] public double AvgGold { get; set; }
    [JsonPropertyName("avg_damage")] public double AvgDamage { get; set; }
    [JsonPropertyName("unique_champions")] public int UniqueChampions { get; set; }
    [JsonPropertyName("worlds_games")] public int WorldsGames { get; set; }
    [JsonPropertyName("msi_games")] public int MsiGames { get; set; }
}

public sealed class EsportsPlayerChampionStat
{
    [JsonPropertyName("champion")] public EsportsChampionRef Champion { get; set; } = new();
    [JsonPropertyName("games")] public int Games { get; set; }
    [JsonPropertyName("wins")] public int Wins { get; set; }
    [JsonPropertyName("win_rate")] public double WinRate { get; set; }
    [JsonPropertyName("avg_kills")] public double AvgKills { get; set; }
    [JsonPropertyName("avg_deaths")] public double AvgDeaths { get; set; }
    [JsonPropertyName("avg_assists")] public double AvgAssists { get; set; }
    [JsonPropertyName("kda")] public double Kda { get; set; }
    [JsonPropertyName("avg_cs")] public double AvgCs { get; set; }
    [JsonPropertyName("avg_damage")] public double AvgDamage { get; set; }
}

public sealed class EsportsPlayerMatchGame
{
    [JsonPropertyName("tournament_page")] public string TournamentPage { get; set; } = "";
    [JsonPropertyName("tournament_name")] public string TournamentName { get; set; } = "";
    [JsonPropertyName("event_type")] public string EventType { get; set; } = "";
    [JsonPropertyName("datetime_utc")] public string DateTimeUtc { get; set; } = "";
    [JsonPropertyName("team")] public string Team { get; set; } = "";
    [JsonPropertyName("opponent")] public string Opponent { get; set; } = "";
    [JsonPropertyName("role")] public string Role { get; set; } = "";
    [JsonPropertyName("role_zh")] public string RoleZh { get; set; } = "";
    [JsonPropertyName("champion")] public EsportsChampionRef Champion { get; set; } = new();
    [JsonPropertyName("win")] public bool Win { get; set; }
    [JsonPropertyName("kills")] public int Kills { get; set; }
    [JsonPropertyName("deaths")] public int Deaths { get; set; }
    [JsonPropertyName("assists")] public int Assists { get; set; }
    [JsonPropertyName("cs")] public int Cs { get; set; }
    [JsonPropertyName("gold")] public int Gold { get; set; }
    [JsonPropertyName("damage")] public int Damage { get; set; }
    [JsonPropertyName("gamelength")] public string Gamelength { get; set; } = "";
    [JsonPropertyName("bilibili_url")] public string BilibiliUrl { get; set; } = "";
    [JsonPropertyName("youtube_url")] public string YouTubeUrl { get; set; } = "";
}

public sealed class EsportsPlayerImageItem
{
    [JsonPropertyName("file_name")] public string FileName { get; set; } = "";
    [JsonPropertyName("image_url")] public string ImageUrl { get; set; } = "";
    [JsonPropertyName("team")] public string Team { get; set; } = "";
    [JsonPropertyName("tournament")] public string Tournament { get; set; } = "";
    [JsonPropertyName("image_type")] public string ImageType { get; set; } = "";
    [JsonPropertyName("caption")] public string Caption { get; set; } = "";
    [JsonPropertyName("sort_date")] public string SortDate { get; set; } = "";
}

public sealed class EsportsPlayerDetailResponse
{
    [JsonPropertyName("summary")] public EsportsPlayerSummary Summary { get; set; } = new();
    [JsonPropertyName("birthdate")] public string Birthdate { get; set; } = "";
    [JsonPropertyName("residency")] public string Residency { get; set; } = "";
    [JsonPropertyName("residency_zh")] public string ResidencyZh { get; set; } = "";
    [JsonPropertyName("contract")] public string Contract { get; set; } = "";
    [JsonPropertyName("soloqueue_ids")] public List<string> SoloqueueIds { get; set; } = new();
    [JsonPropertyName("twitter")] public string Twitter { get; set; } = "";
    [JsonPropertyName("stream")] public string Stream { get; set; } = "";
    [JsonPropertyName("fav_champs")] public List<EsportsChampionRef> FavChamps { get; set; } = new();
    [JsonPropertyName("honors")] public List<EsportsHonorItem> Honors { get; set; } = new();
    [JsonPropertyName("appearances")] public List<EsportsTournamentAppearance> Appearances { get; set; } = new();
    [JsonPropertyName("career_stats")] public EsportsPlayerAggregateStats CareerStats { get; set; } = new();
    [JsonPropertyName("champion_pool")] public List<EsportsPlayerChampionStat> ChampionPool { get; set; } = new();
    [JsonPropertyName("recent_games")] public List<EsportsPlayerMatchGame> RecentGames { get; set; } = new();
    [JsonPropertyName("images")] public List<EsportsPlayerImageItem> Images { get; set; } = new();
}

public sealed class EsportsClubSummary
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("short")] public string Short { get; set; } = "";
    [JsonPropertyName("display_name")] public string DisplayName { get; set; } = "";
    [JsonPropertyName("region")] public string Region { get; set; } = "";
    [JsonPropertyName("region_zh")] public string RegionZh { get; set; } = "";
    [JsonPropertyName("location")] public string Location { get; set; } = "";
    [JsonPropertyName("logo_url")] public string LogoUrl { get; set; } = "";
    [JsonPropertyName("worlds_titles")] public int WorldsTitles { get; set; }
    [JsonPropertyName("msi_titles")] public int MsiTitles { get; set; }
    [JsonPropertyName("appearances")] public int Appearances { get; set; }
    [JsonPropertyName("best_finish_number")] public int BestFinishNumber { get; set; }
    [JsonPropertyName("best_honor_label")] public string BestHonorLabel { get; set; } = "";
    [JsonPropertyName("is_disbanded")] public bool IsDisbanded { get; set; }
    [JsonPropertyName("roster_count")] public int RosterCount { get; set; }
    [JsonPropertyName("honors")] public List<EsportsHonorItem> Honors { get; set; } = new();
    [JsonPropertyName("active_roster")] public List<EsportsPlayerSummary> ActiveRoster { get; set; } = new();
}

public sealed class EsportsClubsResponse
{
    [JsonPropertyName("updated_at")] public string UpdatedAt { get; set; } = "";
    [JsonPropertyName("data_source")] public string DataSource { get; set; } = "";
    [JsonPropertyName("total")] public int Total { get; set; }
    [JsonPropertyName("region_facets")] public List<string> RegionFacets { get; set; } = new();
    [JsonPropertyName("items")] public List<EsportsClubSummary> Items { get; set; } = new();
}

public sealed class EsportsClubTournamentRecord
{
    [JsonPropertyName("overview_page")] public string OverviewPage { get; set; } = "";
    [JsonPropertyName("event_type")] public string EventType { get; set; } = "";
    [JsonPropertyName("code")] public string Code { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("year")] public int Year { get; set; }
    [JsonPropertyName("place")] public string Place { get; set; } = "";
    [JsonPropertyName("place_label")] public string PlaceLabel { get; set; } = "";
    [JsonPropertyName("place_number")] public int PlaceNumber { get; set; }
    [JsonPropertyName("prize_usd")] public string PrizeUsd { get; set; } = "";
    [JsonPropertyName("roster_summary")] public string RosterSummary { get; set; } = "";
}

public sealed class EsportsClubDetailResponse
{
    [JsonPropertyName("summary")] public EsportsClubSummary Summary { get; set; } = new();
    [JsonPropertyName("coach")] public string Coach { get; set; } = "";
    [JsonPropertyName("twitter")] public string Twitter { get; set; } = "";
    [JsonPropertyName("youtube")] public string Youtube { get; set; } = "";
    [JsonPropertyName("honors")] public List<EsportsHonorItem> Honors { get; set; } = new();
    [JsonPropertyName("history")] public List<EsportsClubTournamentRecord> History { get; set; } = new();
    [JsonPropertyName("roster")] public List<EsportsPlayerSummary> Roster { get; set; } = new();
    [JsonPropertyName("recent_matches")] public List<EsportsMatchEntry> RecentMatches { get; set; } = new();
    [JsonPropertyName("champion_stats")] public List<EsportsChampionPickStat> ChampionStats { get; set; } = new();
}

public sealed class EsportsTftStandingRow
{
    [JsonPropertyName("place_number")] public int PlaceNumber { get; set; }
    [JsonPropertyName("place_label")] public string PlaceLabel { get; set; } = "";
    [JsonPropertyName("player")] public string Player { get; set; } = "";
    [JsonPropertyName("flag")] public string Flag { get; set; } = "";
    [JsonPropertyName("country_zh")] public string CountryZh { get; set; } = "";
    [JsonPropertyName("team")] public string Team { get; set; } = "";
    [JsonPropertyName("prize_usd")] public string PrizeUsd { get; set; } = "";
}

public sealed class EsportsTftTournamentSummary
{
    [JsonPropertyName("page")] public string Page { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("short_name")] public string ShortName { get; set; } = "";
    [JsonPropertyName("series")] public string Series { get; set; } = "";
    [JsonPropertyName("year")] public int Year { get; set; }
    [JsonPropertyName("start_date")] public string StartDate { get; set; } = "";
    [JsonPropertyName("end_date")] public string EndDate { get; set; } = "";
    [JsonPropertyName("location")] public string Location { get; set; } = "";
    [JsonPropertyName("country_zh")] public string CountryZh { get; set; } = "";
    [JsonPropertyName("patch")] public string Patch { get; set; } = "";
    [JsonPropertyName("prizepool_usd")] public string PrizePoolUsd { get; set; } = "";
    [JsonPropertyName("participants")] public int Participants { get; set; }
    [JsonPropertyName("champion")] public string Champion { get; set; } = "";
    [JsonPropertyName("champion_flag")] public string ChampionFlag { get; set; } = "";
    [JsonPropertyName("runner_up")] public string RunnerUp { get; set; } = "";
    [JsonPropertyName("runner_flag")] public string RunnerFlag { get; set; } = "";
    [JsonPropertyName("bilibili_url")] public string BilibiliUrl { get; set; } = "";
    [JsonPropertyName("youtube_url")] public string YouTubeUrl { get; set; } = "";
}

public sealed class EsportsTftPlayerRank
{
    [JsonPropertyName("rank")] public int Rank { get; set; }
    [JsonPropertyName("player")] public string Player { get; set; } = "";
    [JsonPropertyName("flag")] public string Flag { get; set; } = "";
    [JsonPropertyName("country_zh")] public string CountryZh { get; set; } = "";
    [JsonPropertyName("titles")] public int Titles { get; set; }
    [JsonPropertyName("top4_count")] public int Top4Count { get; set; }
    [JsonPropertyName("appearances")] public int Appearances { get; set; }
    [JsonPropertyName("total_prize")] public int TotalPrize { get; set; }
    [JsonPropertyName("latest_event")] public string LatestEvent { get; set; } = "";
}

public sealed class EsportsTftOverviewResponse
{
    [JsonPropertyName("updated_at")] public string UpdatedAt { get; set; } = "";
    [JsonPropertyName("data_source")] public string DataSource { get; set; } = "";
    [JsonPropertyName("tournaments")] public List<EsportsTftTournamentSummary> Tournaments { get; set; } = new();
    [JsonPropertyName("top_players")] public List<EsportsTftPlayerRank> TopPlayers { get; set; } = new();
}

public sealed class EsportsTftTournamentDetailResponse
{
    [JsonPropertyName("summary")] public EsportsTftTournamentSummary Summary { get; set; } = new();
    [JsonPropertyName("standings")] public List<EsportsTftStandingRow> Standings { get; set; } = new();
}

public sealed partial class VaultApiClient
{
    private readonly ConcurrentDictionary<string, byte[]> _imageByteCache = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _imgGate = new(24, 24);
    public string? LastEsportsError { get; private set; }

    public SessionPreloadCache SessionCache
    {
        get
        {
            _sessionCache ??= new SessionPreloadCache(_settings);
            return _sessionCache;
        }
    }
    private SessionPreloadCache? _sessionCache;

    public async Task<EsportsOverviewResponse?> GetEsportsOverviewAsync(bool forceRefresh = false, CancellationToken ct = default)
    {
        var q = forceRefresh ? "?refresh=1" : "";
        return await GetJsonWithSessionCacheAsync<EsportsOverviewResponse>(
            $"/api/v1/esports/overview{q}",
            "esports:overview",
            TimeSpan.FromSeconds(45),
            useSessionCache: !forceRefresh,
            ct).ConfigureAwait(false);
    }

    public async Task<EsportsTournamentDetailResponse?> GetEsportsTournamentAsync(string overviewPage, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(overviewPage)) return null;
        var path = $"/api/v1/esports/tournament?page={Uri.EscapeDataString(overviewPage)}";
        return await GetJsonWithSessionCacheAsync<EsportsTournamentDetailResponse>(
            path,
            $"esports:tour:{overviewPage}",
            TimeSpan.FromSeconds(45),
            useSessionCache: true,
            ct).ConfigureAwait(false);
    }

    public async Task<EsportsPlayersSearchResponse?> SearchEsportsPlayersAsync(
        string query = "",
        string eventFilter = "",
        string region = "",
        string role = "",
        bool championOnly = false,
        bool activeOnly = false,
        int limit = 24,
        int offset = 0,
        CancellationToken ct = default)
    {
        var qs = $"q={Uri.EscapeDataString(query ?? "")}" +
                 $"&event={Uri.EscapeDataString(eventFilter ?? "")}" +
                 $"&region={Uri.EscapeDataString(region ?? "")}" +
                 $"&role={Uri.EscapeDataString(role ?? "")}" +
                 $"&champion_only={(championOnly ? "1" : "0")}" +
                 $"&active_only={(activeOnly ? "1" : "0")}" +
                 $"&limit={limit}&offset={offset}";
        return await GetEsportsJsonAsync<EsportsPlayersSearchResponse>($"/api/v1/esports/players?{qs}", TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
    }

    public async Task<EsportsPlayerDetailResponse?> GetEsportsPlayerDetailAsync(string id, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        var path = $"/api/v1/esports/player?id={Uri.EscapeDataString(id)}";
        return await GetJsonWithSessionCacheAsync<EsportsPlayerDetailResponse>(
            path,
            $"esports:player:{id}",
            TimeSpan.FromSeconds(45),
            useSessionCache: true,
            ct).ConfigureAwait(false);
    }

    public async Task<EsportsClubsResponse?> GetEsportsTeamsAsync(bool forceRefresh = false, CancellationToken ct = default)
    {
        var q = forceRefresh ? "?refresh=1" : "";
        return await GetJsonWithSessionCacheAsync<EsportsClubsResponse>(
            $"/api/v1/esports/teams{q}",
            "esports:teams",
            TimeSpan.FromSeconds(45),
            useSessionCache: !forceRefresh,
            ct).ConfigureAwait(false);
    }

    public async Task<EsportsClubDetailResponse?> GetEsportsTeamDetailAsync(string id, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        var path = $"/api/v1/esports/team?id={Uri.EscapeDataString(id)}";
        return await GetJsonWithSessionCacheAsync<EsportsClubDetailResponse>(
            path,
            $"esports:team:{id}",
            TimeSpan.FromSeconds(45),
            useSessionCache: true,
            ct).ConfigureAwait(false);
    }

    public async Task<EsportsTftOverviewResponse?> GetTftEsportsOverviewAsync(bool forceRefresh = false, CancellationToken ct = default)
    {
        var q = forceRefresh ? "?refresh=1" : "";
        return await GetJsonWithSessionCacheAsync<EsportsTftOverviewResponse>(
            $"/api/v1/esports/tft/overview{q}",
            "esports:tft:overview",
            TimeSpan.FromSeconds(45),
            useSessionCache: !forceRefresh,
            ct).ConfigureAwait(false);
    }

    public async Task<EsportsTftTournamentDetailResponse?> GetTftEsportsTournamentAsync(string page, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(page)) return null;
        var path = $"/api/v1/esports/tft/tournament?page={Uri.EscapeDataString(page)}";
        return await GetJsonWithSessionCacheAsync<EsportsTftTournamentDetailResponse>(
            path,
            $"esports:tft:tour:{page}",
            TimeSpan.FromSeconds(45),
            useSessionCache: true,
            ct).ConfigureAwait(false);
    }

    public void ClearSessionCaches()
    {
        _imageByteCache.Clear();
        _sessionCache?.ClearOnExit();
    }

    public async Task<byte[]?> FetchEsportsImageBytesAsync(string relativeOrAbsoluteUrl, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(relativeOrAbsoluteUrl)) return null;
        var resolved = ResolveUrl(relativeOrAbsoluteUrl);
        if (_imageByteCache.TryGetValue(resolved, out var hit))
            return hit;
        if (SessionCache.TryGetBytes(resolved, out var diskBytes) && diskBytes is not null)
        {
            _imageByteCache[resolved] = diskBytes;
            return diskBytes;
        }

        await _imgGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_imageByteCache.TryGetValue(resolved, out hit))
                return hit;
            if (SessionCache.TryGetBytes(resolved, out diskBytes) && diskBytes is not null)
            {
                _imageByteCache[resolved] = diskBytes;
                return diskBytes;
            }
            using var resp = await _http.GetAsync(resolved, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            var bytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            if (bytes.Length > 0)
            {
                if (_imageByteCache.Count > 1200) _imageByteCache.Clear();
                _imageByteCache[resolved] = bytes;
                SessionCache.StoreBytes(resolved, bytes);
                return bytes;
            }
        }
        catch
        {
            // Ignore broken external image assets gracefully so cards still render
        }
        finally
        {
            _imgGate.Release();
        }
        return null;
    }

    private async Task<T?> GetJsonWithSessionCacheAsync<T>(
        string relativePath,
        string cacheKey,
        TimeSpan timeout,
        bool useSessionCache,
        CancellationToken ct)
    {
        if (useSessionCache && SessionCache.TryGetJson<T>(cacheKey, out var cached) && cached is not null)
            return cached;

        var fetched = await GetEsportsJsonAsync<T>(relativePath, timeout, ct).ConfigureAwait(false);
        if (fetched is not null)
        {
            SessionCache.StoreJson(cacheKey, fetched);
        }
        else if (relativePath.StartsWith("/api/v1/meta", StringComparison.Ordinal))
        {
            LastMetaError = LastEsportsError;
        }
        return fetched;
    }

    private async Task<T?> GetEsportsJsonAsync<T>(string relativePath, TimeSpan timeout, CancellationToken ct)
    {
        LastEsportsError = null;
        var errors = new List<string>();
        foreach (var baseUrl in CandidateBaseUrls())
        {
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(timeout);
                var data = await _http.GetFromJsonAsync<T>($"{baseUrl}{relativePath}", cts.Token).ConfigureAwait(false);
                if (data is not null)
                {
                    ActiveBaseUrl = baseUrl;
                    return data;
                }
                errors.Add($"{baseUrl}: 空响应");
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                errors.Add($"{baseUrl}: {ex.Message}");
            }
        }
        LastEsportsError = errors.Count > 0 ? string.Join(" | ", errors.Take(2)) : "所有服务端地址均无响应";
        return default;
    }
}
