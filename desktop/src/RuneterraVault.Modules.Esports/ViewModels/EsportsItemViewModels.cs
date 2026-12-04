using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using RuneterraVault.Core.Services;

namespace RuneterraVault.Modules.Esports.ViewModels;

public sealed partial class TournamentCardVm : ObservableObject
{
    public EsportsTournamentSummary Model { get; }

    public TournamentCardVm(EsportsTournamentSummary model) => Model = model;

    public string OverviewPage => Model.OverviewPage;
    public string EventType => Model.EventType;
    public string Code => Model.Code;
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

    [ObservableProperty] private BitmapSource? _championLogo;
    [ObservableProperty] private BitmapSource? _runnerUpLogo;

    public async Task LoadLogosAsync(EsportsImageCache cache)
    {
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
    public string AppearanceStats => $"S赛 ×{Model.WorldsAppearances} · MSI ×{Model.MsiAppearances}";
    public string ChampBadges => Model.WorldsChampionships > 0 || Model.MsiChampionships > 0
        ? $"S冠×{Model.WorldsChampionships} · MSI冠×{Model.MsiChampionships}"
        : AppearanceStats;

    [ObservableProperty] private BitmapSource? _portraitImage;
    [ObservableProperty] private BitmapSource? _teamLogo;

    public async Task LoadMediaAsync(EsportsImageCache cache)
    {
        if (PortraitImage is null && !string.IsNullOrWhiteSpace(Model.PortraitUrl))
            PortraitImage = await cache.GetBitmapAsync(Model.PortraitUrl, 110);
        if (TeamLogo is null && !string.IsNullOrWhiteSpace(Model.TeamLogoUrl))
            TeamLogo = await cache.GetBitmapAsync(Model.TeamLogoUrl, 40);
    }
}

public sealed partial class StandingRowVm : ObservableObject
{
    public EsportsTeamStanding Model { get; }
    public StandingRowVm(EsportsTeamStanding model) => Model = model;

    public string PlaceLabel => Model.PlaceNumber > 0 ? $"#{Model.PlaceNumber}" : (string.IsNullOrWhiteSpace(Model.Place) ? "-" : Model.Place);
    public string TeamZh => Model.TeamZh;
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
        if (TeamLogo is null && !string.IsNullOrWhiteSpace(Model.TeamLogoUrl))
            TeamLogo = await cache.GetBitmapAsync(Model.TeamLogoUrl, 56);
    }
}

public sealed partial class MatchRowVm : ObservableObject
{
    public EsportsMatchEntry Model { get; }
    public MatchRowVm(EsportsMatchEntry model) => Model = model;

    public string RoundLabel => string.IsNullOrWhiteSpace(Model.Round) ? Model.Tab : $"{Model.Tab} · {Model.Round}";
    public string BestOfLabel => string.IsNullOrWhiteSpace(Model.BestOf) ? "" : $"BO{Model.BestOf}";
    public string Team1Zh => Model.Team1Zh;
    public string Team2Zh => Model.Team2Zh;
    public string ScoreDisplay => string.IsNullOrWhiteSpace(Model.Score1) && string.IsNullOrWhiteSpace(Model.Score2)
        ? "VS"
        : $"{Model.Score1} : {Model.Score2}";
    public string DateDisplay => Model.DateTimeUtc.Length >= 16 ? Model.DateTimeUtc[..16] : Model.DateTimeUtc;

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

    public string Matchup => $"{Model.Team1} vs {Model.Team2}";
    public string WinnerTeam => Model.Winner == "1" ? Model.Team1 : Model.Winner == "2" ? Model.Team2 : "-";
    public string Patch => Model.Patch;
    public string Gamelength => Model.Gamelength;
    public string DateDisplay => Model.DateTimeUtc.Length >= 16 ? Model.DateTimeUtc[..16] : Model.DateTimeUtc;

    public async Task LoadIconsAsync(EsportsImageCache cache)
    {
        foreach (var c in Team1Picks.Concat(Team2Picks).Concat(Team1Bans).Concat(Team2Bans))
            await c.LoadIconAsync(cache);
    }
}

public sealed partial class PlayerHonorCardVm : ObservableObject
{
    public EsportsHonorItem Model { get; }
    public PlayerHonorCardVm(EsportsHonorItem model) => Model = model;

    public string Title => Model.Title;
    public string SubText => $"{Model.Year} · {(string.IsNullOrWhiteSpace(Model.TeamZh) ? Model.Team : Model.TeamZh)}";
    public string EventBadge => Model.IsMvp ? "FMVP" : (Model.EventType == "MSI" ? "MSI" : "S赛");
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
    public string PlaceLabel => Model.PlaceNumber > 0 ? $"第 {Model.PlaceNumber} 名" : (string.IsNullOrWhiteSpace(Model.Place) ? "-" : Model.Place);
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
    public string KdaDetail => $"{Model.Kills}/{Model.Deaths}/{Model.Assists}";
    public int Cs => Model.Cs;
    public int Damage => Model.Damage;
    public string Gamelength => Model.Gamelength;
    public string DateDisplay => Model.DateTimeUtc.Length >= 10 ? Model.DateTimeUtc[..10] : Model.DateTimeUtc;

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
            Photo = await cache.GetBitmapAsync(Model.ImageUrl, 220);
    }
}
