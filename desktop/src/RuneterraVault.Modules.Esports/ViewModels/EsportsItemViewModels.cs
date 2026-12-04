using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using RuneterraVault.Core.Services;

namespace RuneterraVault.Modules.Esports.ViewModels;

public static class EsportsPlacementFormatter
{
    public static string FormatTier(int placeNumber, string? rawPlace, string? explicitLabel = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitLabel) && !explicitLabel.StartsWith('#'))
            return explicitLabel.Trim();

        var raw = (rawPlace ?? "").Trim().Replace('–', '-');
        var lower = raw.ToLowerInvariant();
        switch (placeNumber)
        {
            case 1: return "冠军";
            case 2: return "亚军";
            case 3:
            case 4: return "四强";
            case 5:
            case 6:
            case 7:
            case 8: return "八强";
        }
        if (lower.Contains("3-4", StringComparison.Ordinal) || lower is "3rd-4th" or "3" or "4") return "四强";
        if (lower.Contains("5-8", StringComparison.Ordinal) || lower.Contains("5-6", StringComparison.Ordinal) || lower.Contains("7-8", StringComparison.Ordinal)) return "八强";
        if ((placeNumber >= 9 && placeNumber <= 16) || lower.Contains("9-16", StringComparison.Ordinal) || lower.Contains("9-12", StringComparison.Ordinal) || lower.Contains("13-16", StringComparison.Ordinal)) return "十六强";
        if (placeNumber is >= 17 and <= 24) return "入围/小组";
        if (placeNumber > 24) return $"第 {placeNumber} 名";
        return string.IsNullOrWhiteSpace(raw) ? "-" : raw;
    }
}

public sealed partial class TournamentCardVm : ObservableObject
{
    public EsportsTournamentSummary Model { get; }

    public TournamentCardVm(EsportsTournamentSummary model) => Model = model;

    public string OverviewPage => Model.OverviewPage;
    public string EventType => Model.EventType;
    public string Code => Model.Code;
    public string ShortYearLabel => IsWorlds ? Model.Code : (Model.Year > 0 ? Model.Year.ToString() : "MSI");
    public string NameZh => Model.NameZh;
    public string NameEn => Model.Name;
    public int Year => Model.Year;
    public string DateRange => !string.IsNullOrWhiteSpace(Model.DateStart)
        ? $"{Model.DateStart} ~ {(string.IsNullOrWhiteSpace(Model.DateEnd) ? "?" : Model.DateEnd)}"
        : Model.Year > 0 ? $"{Model.Year}" : "日期待定";
    public string CountryDisplay => !string.IsNullOrWhiteSpace(Model.CountryZh) ? Model.CountryZh : Model.Country;
    public string MetaLine => string.IsNullOrWhiteSpace(Model.Prizepool)
        ? $"{CountryDisplay} · {DateRange}"
        : $"{CountryDisplay} · {Model.Prizepool}";
    public string ChampionDisplay => !string.IsNullOrWhiteSpace(Model.ChampionZh) ? Model.ChampionZh : Model.Champion;
    public string RunnerUpDisplay => !string.IsNullOrWhiteSpace(Model.RunnerUpZh) ? Model.RunnerUpZh : Model.RunnerUp;
    public bool HasChampion => !string.IsNullOrWhiteSpace(Model.Champion);
    public bool HasRunnerUp => !string.IsNullOrWhiteSpace(Model.RunnerUp);
    public bool HasMvp => !string.IsNullOrWhiteSpace(Model.FinalsMvp);
    public bool IsWorlds => string.Equals(Model.EventType, "Worlds", StringComparison.OrdinalIgnoreCase);

    [ObservableProperty] private BitmapSource? _leagueLogo;
    [ObservableProperty] private BitmapSource? _championLogo;
    [ObservableProperty] private BitmapSource? _runnerUpLogo;

    public async Task LoadLogosAsync(EsportsImageCache cache)
    {
        if (LeagueLogo is null && !string.IsNullOrWhiteSpace(Model.LeagueLogoUrl))
            LeagueLogo = await cache.GetBitmapAsync(Model.LeagueLogoUrl, 72);
        if (ChampionLogo is null && !string.IsNullOrWhiteSpace(Model.ChampionLogoUrl))
            ChampionLogo = await cache.GetBitmapAsync(Model.ChampionLogoUrl, 48);
        if (RunnerUpLogo is null && !string.IsNullOrWhiteSpace(Model.RunnerUpLogoUrl))
            RunnerUpLogo = await cache.GetBitmapAsync(Model.RunnerUpLogoUrl, 48);
    }
}

public sealed partial class PlayerCardVm : ObservableObject
{
    public EsportsPlayerSummary Model { get; }

    public PlayerCardVm(EsportsPlayerSummary model) => Model = model;

    public string Id => Model.Id;
    public string DisplayName => Model.DisplayName;
    public string NameZh => Model.NameZh;
    public string RoleZh => Model.RoleZh;
    public string TeamZh => string.IsNullOrWhiteSpace(Model.TeamZh) ? Model.Team : Model.TeamZh;
    public string RegionZh => Model.RegionZh;
    public string CountryZh => Model.CountryZh;
    public string BestHonorLabel => Model.BestHonorLabel;
    public bool HasChampionship => Model.WorldsChampionships > 0 || Model.MsiChampionships > 0;
    public string Initials => Model.Id.Length >= 2 ? Model.Id[..2].ToUpperInvariant() : Model.Id.ToUpperInvariant();
    public string AppearanceStats => $"Worlds ×{Model.WorldsAppearances} · MSI ×{Model.MsiAppearances}";
    public string ChampBadges => Model.WorldsChampionships > 0 || Model.MsiChampionships > 0
        ? $"Worlds冠×{Model.WorldsChampionships} · MSI冠×{Model.MsiChampionships}"
        : AppearanceStats;

    [ObservableProperty] private BitmapSource? _portraitImage;
    [ObservableProperty] private BitmapSource? _teamLogo;

    public async Task LoadMediaAsync(EsportsImageCache cache)
    {
        if (PortraitImage is null && !string.IsNullOrWhiteSpace(Model.PortraitUrl))
            PortraitImage = await cache.GetPortraitBitmapAsync(Model.PortraitUrl, 96, 96);
        if (TeamLogo is null && !string.IsNullOrWhiteSpace(Model.TeamLogoUrl))
            TeamLogo = await cache.GetBitmapAsync(Model.TeamLogoUrl, 40);
    }
}

public sealed partial class RosterMemberVm : ObservableObject
{
    public EsportsRosterMember Model { get; }
    public RosterMemberVm(EsportsRosterMember model) => Model = model;

    public string PlayerId => Model.PlayerId;
    public string DisplayName => Model.DisplayName;
    public string RoleZh => Model.RoleZh;
    public bool IsCoach => RoleZh.Contains("教练", StringComparison.OrdinalIgnoreCase);
    public string Initials => DisplayName.Length >= 2 ? DisplayName[..2].ToUpperInvariant() : DisplayName.ToUpperInvariant();

    [ObservableProperty] private BitmapSource? _portrait;

    public async Task LoadAvatarAsync(EsportsImageCache cache)
    {
        if (Portrait is null && !string.IsNullOrWhiteSpace(Model.PortraitUrl))
            Portrait = await cache.GetPortraitBitmapAsync(Model.PortraitUrl, 72, 72);
    }
}

public sealed partial class StandingRowVm : ObservableObject
{
    public EsportsTeamStanding Model { get; }
    public List<RosterMemberVm> RosterMembers { get; }

    public StandingRowVm(EsportsTeamStanding model)
    {
        Model = model;
        RosterMembers = model.Roster.Select(r => new RosterMemberVm(r)).ToList();
    }

    public string PlaceLabel => EsportsPlacementFormatter.FormatTier(Model.PlaceNumber, Model.Place, Model.PlaceLabel);
    public string TeamZh => string.IsNullOrWhiteSpace(Model.TeamZh) ? Model.Team : Model.TeamZh;
    public string TeamEn => Model.Team;
    public string RegionZh => Model.RegionZh;
    public string PrizeDisplay => !string.IsNullOrWhiteSpace(Model.PrizeUsd)
        ? $"${Model.PrizeUsd}"
        : (string.IsNullOrWhiteSpace(Model.Prize) ? "-" : Model.Prize);
    public List<EsportsRosterMember> Roster => Model.Roster;
    public bool IsChampion => Model.PlaceNumber == 1;

    [ObservableProperty] private BitmapSource? _teamLogo;

    public async Task LoadLogoAsync(EsportsImageCache cache)
    {
        var tasks = new List<Task>();
        if (TeamLogo is null && !string.IsNullOrWhiteSpace(Model.TeamLogoUrl))
            tasks.Add(LoadTeamAsync(cache));
        tasks.AddRange(RosterMembers.Select(rm => rm.LoadAvatarAsync(cache)));
        await Task.WhenAll(tasks);
    }

    private async Task LoadTeamAsync(EsportsImageCache cache) =>
        TeamLogo = await cache.GetBitmapAsync(Model.TeamLogoUrl, 56);
}

public sealed partial class MatchRowVm : ObservableObject
{
    public EsportsMatchEntry Model { get; }
    public MatchRowVm(EsportsMatchEntry model) => Model = model;

    public string RoundLabel => string.IsNullOrWhiteSpace(Model.Round) ? Model.Tab : $"{Model.Tab} · {Model.Round}";
    public string BestOfLabel => string.IsNullOrWhiteSpace(Model.BestOf) ? "" : $"BO{Model.BestOf}";
    public string Team1Zh => string.IsNullOrWhiteSpace(Model.Team1Zh) ? Model.Team1 : Model.Team1Zh;
    public string Team2Zh => string.IsNullOrWhiteSpace(Model.Team2Zh) ? Model.Team2 : Model.Team2Zh;
    public bool IsTeam1Winner => Model.Winner == "1";
    public bool IsTeam2Winner => Model.Winner == "2";
    public string ScoreDisplay => string.IsNullOrWhiteSpace(Model.Score1) && string.IsNullOrWhiteSpace(Model.Score2)
        ? "VS"
        : $"{Model.Score1} : {Model.Score2}";
    public string DateDisplay => Model.DateTimeUtc.Length >= 16 ? Model.DateTimeUtc[..16] : Model.DateTimeUtc;
    public string BilibiliUrl => !string.IsNullOrWhiteSpace(Model.BilibiliUrl)
        ? Model.BilibiliUrl
        : $"https://search.bilibili.com/all?keyword={Uri.EscapeDataString($"{Team1Zh} vs {Team2Zh} LoL")}";
    public string YouTubeUrl => !string.IsNullOrWhiteSpace(Model.VodHighlightUrl)
        ? Model.VodHighlightUrl
        : (!string.IsNullOrWhiteSpace(Model.YouTubeUrl)
            ? Model.YouTubeUrl
            : $"https://www.youtube.com/results?search_query={Uri.EscapeDataString($"{Team1Zh} vs {Team2Zh} LoL")}");

    [ObservableProperty] private BitmapSource? _team1Logo;
    [ObservableProperty] private BitmapSource? _team2Logo;

    public async Task LoadLogosAsync(EsportsImageCache cache)
    {
        if (Team1Logo is null && !string.IsNullOrWhiteSpace(Model.Team1Logo))
            Team1Logo = await cache.GetBitmapAsync(Model.Team1Logo, 44);
        if (Team2Logo is null && !string.IsNullOrWhiteSpace(Model.Team2Logo))
            Team2Logo = await cache.GetBitmapAsync(Model.Team2Logo, 44);
    }
}

public sealed partial class ChampionBadgeVm : ObservableObject
{
    public EsportsChampionRef Model { get; }
    public ChampionBadgeVm(EsportsChampionRef model) => Model = model;

    public string DisplayName => string.IsNullOrWhiteSpace(Model.NameZh) || Model.NameZh == Model.NameEn
        ? Model.NameEn
        : $"{Model.NameZh} ({Model.NameEn})";
    public string ShortZh => string.IsNullOrWhiteSpace(Model.NameZh) ? Model.NameEn : Model.NameZh;
    public string MetaLookupKey => !string.IsNullOrWhiteSpace(Model.NameEn) ? Model.NameEn : Model.NameZh;

    [ObservableProperty] private BitmapSource? _icon;

    public async Task LoadIconAsync(EsportsImageCache cache)
    {
        if (Icon is null && !string.IsNullOrWhiteSpace(Model.IconUrl))
            Icon = await cache.GetBitmapAsync(Model.IconUrl, 48);
    }
}

public sealed partial class ChampionStatRowVm : ObservableObject
{
    public EsportsChampionPickStat Model { get; }
    public ChampionStatRowVm(EsportsChampionPickStat model) => Model = model;

    public string NameZh => Model.Champion.NameZh;
    public string NameEn => Model.Champion.NameEn;
    public string MetaLookupKey => !string.IsNullOrWhiteSpace(Model.Champion.NameEn) ? Model.Champion.NameEn : Model.Champion.NameZh;
    public int Picks => Model.Picks;
    public int Bans => Model.Bans;
    public int Wins => Model.Wins;
    public string WinRateText => $"{Model.WinRate:F1}%";
    public string PresenceText => $"{Model.PresencePct:F1}%";

    [ObservableProperty] private BitmapSource? _icon;

    public async Task LoadIconAsync(EsportsImageCache cache)
    {
        if (Icon is null && !string.IsNullOrWhiteSpace(Model.Champion.IconUrl))
            Icon = await cache.GetBitmapAsync(Model.Champion.IconUrl, 48);
    }
}

public sealed partial class GameRowVm : ObservableObject
{
    public EsportsGameEntry Model { get; }
    public List<ChampionBadgeVm> Team1Picks { get; }
    public List<ChampionBadgeVm> Team2Picks { get; }
    public List<ChampionBadgeVm> Team1Bans { get; }
    public List<ChampionBadgeVm> Team2Bans { get; }

    public GameRowVm(EsportsGameEntry model)
    {
        Model = model;
        Team1Picks = model.Team1Picks.Select(c => new ChampionBadgeVm(c)).ToList();
        Team2Picks = model.Team2Picks.Select(c => new ChampionBadgeVm(c)).ToList();
        Team1Bans = model.Team1Bans.Select(c => new ChampionBadgeVm(c)).ToList();
        Team2Bans = model.Team2Bans.Select(c => new ChampionBadgeVm(c)).ToList();
    }

    public string GameBadge => Model.GameInMatch > 0 ? $"第 {Model.GameInMatch} 局" : "单局";
    public string Matchup => $"{Model.Team1} vs {Model.Team2}";
    public string WinnerTeam => Model.Winner == "1" ? Model.Team1 : Model.Winner == "2" ? Model.Team2 : "-";
    public string Patch => Model.Patch;
    public string Gamelength => Model.Gamelength;
    public string DateDisplay => Model.DateTimeUtc.Length >= 16 ? Model.DateTimeUtc[..16] : Model.DateTimeUtc;
    public string BilibiliUrl => !string.IsNullOrWhiteSpace(Model.BilibiliUrl)
        ? Model.BilibiliUrl
        : $"https://search.bilibili.com/all?keyword={Uri.EscapeDataString($"{Model.Team1} vs {Model.Team2} G{Math.Max(1, Model.GameInMatch)} LoL")}";
    public string YouTubeUrl => !string.IsNullOrWhiteSpace(Model.VodUrl)
        ? Model.VodUrl
        : (!string.IsNullOrWhiteSpace(Model.YouTubeUrl)
            ? Model.YouTubeUrl
            : $"https://www.youtube.com/results?search_query={Uri.EscapeDataString($"{Model.Team1} vs {Model.Team2} Game {Math.Max(1, Model.GameInMatch)} LoL")}");
    public string YouTubeLabel => !string.IsNullOrWhiteSpace(Model.VodUrl) ? "YouTube 直达" : "YouTube 录像";

    public Task LoadIconsAsync(EsportsImageCache cache) =>
        Task.WhenAll(Team1Picks.Concat(Team2Picks).Concat(Team1Bans).Concat(Team2Bans).Select(c => c.LoadIconAsync(cache)));
}

public sealed partial class PlayerHonorCardVm : ObservableObject
{
    public EsportsHonorItem Model { get; }
    public PlayerHonorCardVm(EsportsHonorItem model) => Model = model;

    public string Title => Model.Title;
    public string SubText => $"{Model.Year} · {(string.IsNullOrWhiteSpace(Model.TeamZh) ? Model.Team : Model.TeamZh)}";
    public string EventBadge => Model.IsMvp ? "FMVP" : (Model.EventType == "MSI" ? "MSI" : "Worlds");
    public bool IsChampion => Model.IsChampion;

    [ObservableProperty] private BitmapSource? _teamLogo;

    public async Task LoadLogoAsync(EsportsImageCache cache)
    {
        if (TeamLogo is null && !string.IsNullOrWhiteSpace(Model.TeamLogoUrl))
            TeamLogo = await cache.GetBitmapAsync(Model.TeamLogoUrl, 44);
    }
}

public sealed partial class PlayerAppearanceRowVm : ObservableObject
{
    public EsportsTournamentAppearance Model { get; }
    public PlayerAppearanceRowVm(EsportsTournamentAppearance model) => Model = model;

    public string TournamentPage => Model.TournamentPage;
    public string TournamentName => Model.TournamentName;
    public string EventType => Model.EventType;
    public string Code => Model.Code;
    public int Year => Model.Year;
    public string TeamZh => string.IsNullOrWhiteSpace(Model.TeamZh) ? Model.Team : Model.TeamZh;
    public string RoleZh => Model.RoleZh;
    public string PlaceLabel => EsportsPlacementFormatter.FormatTier(Model.PlaceNumber, Model.Place);
    public string PrizeDisplay => string.IsNullOrWhiteSpace(Model.PrizeUsd) ? "-" : $"${Model.PrizeUsd}";

    [ObservableProperty] private BitmapSource? _teamLogo;

    public async Task LoadLogoAsync(EsportsImageCache cache)
    {
        if (TeamLogo is null && !string.IsNullOrWhiteSpace(Model.TeamLogoUrl))
            TeamLogo = await cache.GetBitmapAsync(Model.TeamLogoUrl, 40);
    }
}

public sealed partial class PlayerChampRowVm : ObservableObject
{
    public EsportsPlayerChampionStat Model { get; }
    public PlayerChampRowVm(EsportsPlayerChampionStat model) => Model = model;

    public string NameZh => string.IsNullOrWhiteSpace(Model.Champion.NameZh) ? Model.Champion.NameEn : Model.Champion.NameZh;
    public string NameEn => Model.Champion.NameEn;
    public string MetaLookupKey => !string.IsNullOrWhiteSpace(Model.Champion.NameEn) ? Model.Champion.NameEn : Model.Champion.NameZh;
    public int Games => Model.Games;
    public int Wins => Model.Wins;
    public string WinRateText => $"{Model.WinRate:F1}%";
    public string KdaText => $"{Model.Kda:F2}";
    public string AvgKdaDetail => $"{Model.AvgKills:F1} / {Model.AvgDeaths:F1} / {Model.AvgAssists:F1}";
    public string AvgCsText => $"{Model.AvgCs:F1}";
    public string AvgDmgText => $"{Model.AvgDamage:F0}";

    [ObservableProperty] private BitmapSource? _icon;

    public async Task LoadIconAsync(EsportsImageCache cache)
    {
        if (Icon is null && !string.IsNullOrWhiteSpace(Model.Champion.IconUrl))
            Icon = await cache.GetBitmapAsync(Model.Champion.IconUrl, 48);
    }
}

public sealed partial class PlayerMatchRowVm : ObservableObject
{
    public EsportsPlayerMatchGame Model { get; }
    public PlayerMatchRowVm(EsportsPlayerMatchGame model) => Model = model;

    public string TournamentName => Model.TournamentName;
    public string Matchup => $"{Model.Team} vs {Model.Opponent}";
    public string ResultText => Model.Win ? "胜" : "负";
    public bool IsWin => Model.Win;
    public string ChampNameZh => string.IsNullOrWhiteSpace(Model.Champion.NameZh) ? Model.Champion.NameEn : Model.Champion.NameZh;
    public string MetaLookupKey => !string.IsNullOrWhiteSpace(Model.Champion.NameEn) ? Model.Champion.NameEn : Model.Champion.NameZh;
    public string KdaDetail => $"{Model.Kills}/{Model.Deaths}/{Model.Assists}";
    public int Cs => Model.Cs;
    public int Damage => Model.Damage;
    public string Gamelength => Model.Gamelength;
    public string DateDisplay => Model.DateTimeUtc.Length >= 10 ? Model.DateTimeUtc[..10] : Model.DateTimeUtc;
    public string BilibiliUrl => !string.IsNullOrWhiteSpace(Model.BilibiliUrl)
        ? Model.BilibiliUrl
        : $"https://search.bilibili.com/all?keyword={Uri.EscapeDataString($"{Model.Team} vs {Model.Opponent} LoL")}";
    public string YouTubeUrl => !string.IsNullOrWhiteSpace(Model.YouTubeUrl)
        ? Model.YouTubeUrl
        : $"https://www.youtube.com/results?search_query={Uri.EscapeDataString($"{Model.Team} vs {Model.Opponent} LoL")}";

    [ObservableProperty] private BitmapSource? _icon;

    public async Task LoadIconAsync(EsportsImageCache cache)
    {
        if (Icon is null && !string.IsNullOrWhiteSpace(Model.Champion.IconUrl))
            Icon = await cache.GetBitmapAsync(Model.Champion.IconUrl, 44);
    }
}

public sealed partial class PlayerPhotoVm : ObservableObject
{
    public EsportsPlayerImageItem Model { get; }
    public PlayerPhotoVm(EsportsPlayerImageItem model) => Model = model;

    public string Caption => !string.IsNullOrWhiteSpace(Model.Tournament)
        ? $"{Model.Tournament} · {Model.Team}"
        : (!string.IsNullOrWhiteSpace(Model.Team) ? Model.Team : Model.ImageType);
    public string SubCaption => string.IsNullOrWhiteSpace(Model.SortDate) ? Model.ImageType : $"{Model.SortDate} · {Model.ImageType}";

    [ObservableProperty] private BitmapSource? _photo;

    public async Task LoadPhotoAsync(EsportsImageCache cache)
    {
        if (Photo is null && !string.IsNullOrWhiteSpace(Model.ImageUrl))
            Photo = await cache.GetPortraitBitmapAsync(Model.ImageUrl, 220, 220);
    }
}

public sealed partial class ClubCardVm : ObservableObject
{
    public EsportsClubSummary Model { get; }
    public ClubCardVm(EsportsClubSummary model) => Model = model;

    public string Id => Model.Id;
    public string DisplayName => string.IsNullOrWhiteSpace(Model.DisplayName) ? Model.Name : Model.DisplayName;
    public string Short => Model.Short;
    public string RegionZh => Model.RegionZh;
    public string BestHonorLabel => Model.BestHonorLabel;
    public int WorldsTitles => Model.WorldsTitles;
    public int MsiTitles => Model.MsiTitles;
    public int Appearances => Model.Appearances;
    public string HonorBadgeText => WorldsTitles > 0 || MsiTitles > 0
        ? $"Worlds冠×{WorldsTitles} · MSI冠×{MsiTitles}"
        : $"{BestHonorLabel} · {Appearances}届";
    public string SubMeta => $"{RegionZh} · 参赛 {Appearances} 届 · 队员 {Model.RosterCount} 人";
    public string Initials => DisplayName.Length >= 2 ? DisplayName[..2].ToUpperInvariant() : DisplayName.ToUpperInvariant();

    [ObservableProperty] private BitmapSource? _logo;

    public async Task LoadLogoAsync(EsportsImageCache cache)
    {
        if (Logo is null && !string.IsNullOrWhiteSpace(Model.LogoUrl))
            Logo = await cache.GetBitmapAsync(Model.LogoUrl, 64);
    }
}

public sealed partial class TftTournamentCardVm : ObservableObject
{
    public EsportsTftTournamentSummary Model { get; }
    public TftTournamentCardVm(EsportsTftTournamentSummary model) => Model = model;

    public string Page => Model.Page;
    public string ShortName => string.IsNullOrWhiteSpace(Model.ShortName) ? Model.Name : Model.ShortName;
    public string Name => Model.Name;
    public string YearBadge => Model.Year > 0 ? Model.Year.ToString() : "TFT";
    public string MetaLine => string.IsNullOrWhiteSpace(Model.PrizePoolUsd)
        ? $"{Model.Location} · {Model.StartDate}"
        : $"{Model.CountryZh} · 奖金 {Model.PrizePoolUsd} · {Model.StartDate}";
    public string ChampionLine => string.IsNullOrWhiteSpace(Model.Champion)
        ? "冠军：待定"
        : $"冠 {Model.Champion}{(string.IsNullOrWhiteSpace(Model.RunnerUp) ? "" : $" · 亚 {Model.RunnerUp}")}";
}
