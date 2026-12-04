using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using RuneterraVault.Core.Services;

namespace RuneterraVault.Modules.Meta.ViewModels;

public sealed class MetaImageCache
{
    private readonly VaultApiClient _api;
    private readonly ConcurrentDictionary<string, BitmapSource> _cache = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Task<BitmapSource?>> _inflight = new(StringComparer.Ordinal);

    public MetaImageCache(VaultApiClient api) => _api = api;

    public Task<BitmapSource?> GetBitmapAsync(string? url, int decodeWidth = 64, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(url)) return Task.FromResult<BitmapSource?>(null);
        var key = $"{decodeWidth}|{url}";
        if (_cache.TryGetValue(key, out var hit))
            return Task.FromResult<BitmapSource?>(hit);

        return _inflight.GetOrAdd(key, async _cacheKey =>
        {
            try
            {
                var bytes = await _api.FetchEsportsImageBytesAsync(url, ct).ConfigureAwait(false);
                if (bytes is null || bytes.Length == 0) return null;

                var bmp = new BitmapImage();
                using var ms = new MemoryStream(bytes);
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                if (decodeWidth > 0) bmp.DecodePixelWidth = decodeWidth;
                bmp.StreamSource = ms;
                bmp.EndInit();
                bmp.Freeze();
                if (_cache.Count > 1200) _cache.Clear();
                _cache[key] = bmp;
                return (BitmapSource)bmp;
            }
            catch
            {
                return null;
            }
            finally
            {
                _inflight.TryRemove(key, out _);
            }
        });
    }

    public void Clear()
    {
        _cache.Clear();
        _inflight.Clear();
    }
}

public static class MetaPaletteHelper
{
    public static SolidColorBrush FreezeBrush(byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(Color.FromRgb(r, g, b));
        br.Freeze();
        return br;
    }

    public static readonly Brush OpTierBg = FreezeBrush(14, 52, 74);
    public static readonly Brush OpTierFg = FreezeBrush(34, 211, 238);
    public static readonly Brush T1Bg = FreezeBrush(12, 54, 46);
    public static readonly Brush T1Fg = FreezeBrush(16, 185, 129);
    public static readonly Brush T2Bg = FreezeBrush(16, 44, 72);
    public static readonly Brush T2Fg = FreezeBrush(56, 189, 248);
    public static readonly Brush T3Bg = FreezeBrush(26, 38, 56);
    public static readonly Brush T3Fg = FreezeBrush(148, 163, 184);
    public static readonly Brush LowTierBg = FreezeBrush(30, 36, 48);
    public static readonly Brush LowTierFg = FreezeBrush(100, 116, 139);

    public static readonly Brush WinHighBrush = FreezeBrush(16, 185, 129);
    public static readonly Brush WinMidBrush = FreezeBrush(71, 85, 105);
    public static readonly Brush WinLowBrush = FreezeBrush(225, 29, 72);

    public static readonly Brush SkillQBg = FreezeBrush(14, 116, 144);
    public static readonly Brush SkillWBg = FreezeBrush(5, 150, 105);
    public static readonly Brush SkillEBg = FreezeBrush(2, 132, 199);
    public static readonly Brush SkillRBg = FreezeBrush(190, 18, 60);

    public static (Brush Bg, Brush Fg) TierBrushes(string tierLabel) => tierLabel switch
    {
        "OP" => (OpTierBg, OpTierFg),
        "T1" => (T1Bg, T1Fg),
        "T2" => (T2Bg, T2Fg),
        "T3" => (T3Bg, T3Fg),
        _ => (LowTierBg, LowTierFg)
    };
}

public sealed partial class MetaEntityIconVm : ObservableObject
{
    public MetaEntityIconRef Model { get; }
    public MetaEntityIconVm(MetaEntityIconRef model) => Model = model;

    public string NameZh => Model.NameZh;
    public string Description => Model.Description;
    public string TooltipText => Model.GoldTotal > 0
        ? $"{Model.NameZh}（{Model.GoldTotal} 金币）\n{Model.Description}"
        : (string.IsNullOrWhiteSpace(Model.Description) ? Model.NameZh : $"{Model.NameZh}\n{Model.Description}");

    [ObservableProperty] private BitmapSource? _icon;

    public async Task LoadIconAsync(MetaImageCache cache)
    {
        if (Icon is null && !string.IsNullOrWhiteSpace(Model.IconUrl))
            Icon = await cache.GetBitmapAsync(Model.IconUrl, 56);
    }
}

public sealed partial class MetaCounterThumbVm : ObservableObject
{
    public MetaCounterMiniRef Model { get; }
    public MetaCounterThumbVm(MetaCounterMiniRef model) => Model = model;

    public string Key => Model.Key;
    public string NameZh => Model.NameZh;
    public string TooltipText => $"对阵 {Model.NameZh} 胜率 {Model.WinRate:F1}% ({Model.Play:N0} 场)";

    [ObservableProperty] private BitmapSource? _icon;

    public async Task LoadIconAsync(MetaImageCache cache)
    {
        if (Icon is null && !string.IsNullOrWhiteSpace(Model.IconUrl))
            Icon = await cache.GetBitmapAsync(Model.IconUrl, 48);
    }
}

public sealed partial class MetaTierRowVm : ObservableObject
{
    public MetaTierListEntry Model { get; }
    public List<MetaCounterThumbVm> Counters { get; }

    public MetaTierRowVm(MetaTierListEntry model)
    {
        Model = model;
        Counters = model.Counters.Select(c => new MetaCounterThumbVm(c)).ToList();
        (TierBg, TierFg) = MetaPaletteHelper.TierBrushes(model.TierLabel);
    }

    public int ChampionId => Model.ChampionId;
    public string Key => Model.Key;
    public string DisplayZh => Model.DisplayZh;
    public string Position => Model.Position;
    public string PositionZh => string.Equals(Model.PositionZh, "斗魂竞技场 (Arena)", StringComparison.Ordinal) ? "斗魂竞技场" : Model.PositionZh;
    public int Rank => Model.Rank;
    public string RankText => Model.Rank > 0 ? $"#{Model.Rank}" : "-";
    public string DeltaText => Model.RankDelta > 0 ? $"▲{Model.RankDelta}" : Model.RankDelta < 0 ? $"▼{-Model.RankDelta}" : "—";
    public int DeltaSign => Model.RankDelta > 0 ? 1 : Model.RankDelta < 0 ? -1 : 0;
    public Brush DeltaBrush => Model.RankDelta > 0 ? MetaPaletteHelper.WinHighBrush : Model.RankDelta < 0 ? MetaPaletteHelper.WinLowBrush : MetaPaletteHelper.T3Fg;
    public string TierLabel => Model.TierLabel;
    public Brush TierBg { get; }
    public Brush TierFg { get; }
    public string WinRateText => $"{Model.WinRate:F1}%";
    public int WinRateTier => Model.WinRate >= 52.0 ? 1 : Model.WinRate <= 48.0 ? -1 : 0;
    public Brush WinRateBrush => Model.WinRate >= 52.0 ? MetaPaletteHelper.WinHighBrush : Model.WinRate <= 48.0 ? MetaPaletteHelper.WinLowBrush : MetaPaletteHelper.WinMidBrush;
    public string PickRateText => $"{Model.PickRate:F1}%";
    public string BanRateText => Model.FirstPlaceRate > 0
        ? $"吃鸡 {Model.FirstPlaceRate:F1}% (均{Model.AvgPlace:F2}名)"
        : $"{Model.BanRate:F1}%";
    public string KdaText => Model.Kda > 0 ? $"{Model.Kda:F2}" : "-";
    public string PlayText => Model.Play >= 10000 ? $"{Model.Play / 10000.0:F1}万" : $"{Model.Play:N0}";

    [ObservableProperty] private BitmapSource? _icon;

    public async Task LoadIconsAsync(MetaImageCache cache)
    {
        var tasks = new List<Task>(4);
        if (Icon is null && !string.IsNullOrWhiteSpace(Model.IconUrl))
            tasks.Add(LoadSelfIconAsync(cache));
        tasks.AddRange(Counters.Select(c => c.LoadIconAsync(cache)));
        if (tasks.Count > 0) await Task.WhenAll(tasks);
    }

    private async Task LoadSelfIconAsync(MetaImageCache cache)
    {
        Icon = await cache.GetBitmapAsync(Model.IconUrl, 56);
    }
}

public sealed partial class MetaChampionPickerRowVm : ObservableObject
{
    public MetaChampionCatalogEntry Model { get; }
    public MetaChampionPickerRowVm(MetaChampionCatalogEntry model) => Model = model;

    public string Key => Model.Key;
    public string DisplayZh => Model.DisplayZh;
    public string TagsText => string.Join(" · ", Model.TagsZh);
    public string DefaultLane => Model.DefaultLane;

    [ObservableProperty] private BitmapSource? _icon;

    public async Task LoadIconAsync(MetaImageCache cache)
    {
        if (Icon is null && !string.IsNullOrWhiteSpace(Model.IconUrl))
            Icon = await cache.GetBitmapAsync(Model.IconUrl, 56);
    }
}

public sealed partial class MetaBuildOptionVm : ObservableObject
{
    public MetaBuildOption Model { get; }
    public List<MetaEntityIconVm> Items { get; }

    public MetaBuildOptionVm(MetaBuildOption model)
    {
        Model = model;
        Items = model.Items.Select(i => new MetaEntityIconVm(i)).ToList();
    }

    public string WinRateText => $"{Model.WinRate:F1}%";
    public string PickRateText => $"{Model.PickRate:F1}%";
    public string PlayText => Model.FirstPlaceRate > 0
        ? $"吃鸡 {Model.FirstPlaceRate:F1}% · 均 {Model.AvgPlace:F1} 名 ({Model.Play:N0})"
        : $"{Model.Play:N0} 场";

    public Task LoadIconsAsync(MetaImageCache cache) =>
        Task.WhenAll(Items.Select(i => i.LoadIconAsync(cache)));
}

public sealed partial class MetaRuneNodeVm : ObservableObject
{
    public MetaRuneNodeRef Model { get; }
    public MetaRuneNodeVm(MetaRuneNodeRef model) => Model = model;

    public string NameZh => Model.NameZh;
    public string TooltipText => string.IsNullOrWhiteSpace(Model.Description) ? Model.NameZh : $"{Model.NameZh}\n{Model.Description}";

    [ObservableProperty] private BitmapSource? _icon;

    public async Task LoadIconAsync(MetaImageCache cache)
    {
        if (Icon is null && !string.IsNullOrWhiteSpace(Model.IconUrl))
            Icon = await cache.GetBitmapAsync(Model.IconUrl, 48);
    }
}

public sealed partial class MetaRunePageVm : ObservableObject
{
    public MetaRunePageOption Model { get; }
    public MetaRuneNodeVm PrimaryStyle { get; }
    public List<MetaRuneNodeVm> PrimaryRunes { get; }
    public MetaRuneNodeVm SecondaryStyle { get; }
    public List<MetaRuneNodeVm> SecondaryRunes { get; }
    public List<MetaRuneNodeVm> StatShards { get; }

    public MetaRunePageVm(MetaRunePageOption model)
    {
        Model = model;
        PrimaryStyle = new MetaRuneNodeVm(model.PrimaryStyle);
        PrimaryRunes = model.PrimaryRunes.Select(r => new MetaRuneNodeVm(r)).ToList();
        SecondaryStyle = new MetaRuneNodeVm(model.SecondaryStyle);
        SecondaryRunes = model.SecondaryRunes.Select(r => new MetaRuneNodeVm(r)).ToList();
        StatShards = model.StatShards.Select(r => new MetaRuneNodeVm(r)).ToList();
    }

    public string Title => $"{Model.PrimaryStyle.NameZh} + {Model.SecondaryStyle.NameZh}";
    public string WinRateText => $"胜率 {Model.WinRate:F1}%";
    public string PickRateText => $"选择率 {Model.PickRate:F1}% · {Model.Play:N0} 场";

    public Task LoadIconsAsync(MetaImageCache cache) =>
        Task.WhenAll(
            new[] { PrimaryStyle, SecondaryStyle }
                .Concat(PrimaryRunes)
                .Concat(SecondaryRunes)
                .Concat(StatShards)
                .Select(n => n.LoadIconAsync(cache)));
}

public sealed record SkillLevelCellVm(int Level, string KeyLetter, Brush CellBrush);

public sealed class MetaSkillBuildVm
{
    public MetaSkillBuildOption Model { get; }
    public List<SkillLevelCellVm> Cells { get; }

    public MetaSkillBuildVm(MetaSkillBuildOption model)
    {
        Model = model;
        Cells = model.Order.Take(15).Select((letter, idx) =>
        {
            var upper = (letter ?? "").Trim().ToUpperInvariant();
            var bg = upper switch
            {
                "Q" => MetaPaletteHelper.SkillQBg,
                "W" => MetaPaletteHelper.SkillWBg,
                "E" => MetaPaletteHelper.SkillEBg,
                "R" => MetaPaletteHelper.SkillRBg,
                _ => MetaPaletteHelper.T3Bg
            };
            return new SkillLevelCellVm(idx + 1, upper, bg);
        }).ToList();
    }

    public string PriorityText => string.IsNullOrWhiteSpace(Model.PriorityText) ? "常规加点" : $"主副加点：{Model.PriorityText}";
    public string StatsText => $"胜率 {Model.WinRate:F1}% · 选择率 {Model.PickRate:F1}% · {Model.Play:N0} 场";
}

public sealed partial class MetaMatchupVm : ObservableObject
{
    public MetaMatchupEntry Model { get; }
    public MetaMatchupVm(MetaMatchupEntry model) => Model = model;

    public string OpponentKey => Model.OpponentKey;
    public string OpponentNameZh => Model.OpponentNameZh;
    public string WinRateText => $"{Model.WinRate:F1}%";
    public Brush WinRateBrush => Model.WinRate >= 50.0 ? MetaPaletteHelper.WinHighBrush : MetaPaletteHelper.WinLowBrush;
    public string DeltaText => Model.Delta >= 0 ? $"+{Model.Delta:F1}%" : $"{Model.Delta:F1}%";
    public string PlayText => $"{Model.Play:N0} 场";

    [ObservableProperty] private BitmapSource? _icon;

    public async Task LoadIconAsync(MetaImageCache cache)
    {
        if (Icon is null && !string.IsNullOrWhiteSpace(Model.OpponentIconUrl))
            Icon = await cache.GetBitmapAsync(Model.OpponentIconUrl, 52);
    }
}

public sealed partial class MetaSynergyVm : ObservableObject
{
    public MetaSynergyEntry Model { get; }
    public MetaSynergyVm(MetaSynergyEntry model) => Model = model;

    public string AllyKey => Model.AllyKey;
    public string AllyNameZh => Model.AllyNameZh;
    public string PositionZh => Model.PositionZh;
    public string TierLabel => Model.TierLabel;
    public string WinRateText => $"{Model.WinRate:F1}%";
    public string PlayText => $"{Model.Play:N0} 场";

    [ObservableProperty] private BitmapSource? _icon;

    public async Task LoadIconAsync(MetaImageCache cache)
    {
        if (Icon is null && !string.IsNullOrWhiteSpace(Model.AllyIconUrl))
            Icon = await cache.GetBitmapAsync(Model.AllyIconUrl, 52);
    }
}

public sealed partial class MetaSpellVm : ObservableObject
{
    public MetaChampionSpellInfo Model { get; }
    public MetaSpellVm(MetaChampionSpellInfo model) => Model = model;

    public string Slot => Model.Slot;
    public string Name => Model.Name;
    public string Description => Model.Description;
    public string MetaLine
    {
        get
        {
            if (Model.Slot == "P") return "被动技能";
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(Model.Cooldown)) parts.Add($"冷却: {Model.Cooldown}s");
            if (!string.IsNullOrWhiteSpace(Model.Cost) && Model.Cost != "0") parts.Add($"消耗: {Model.Cost}");
            if (!string.IsNullOrWhiteSpace(Model.Range)) parts.Add($"射程: {Model.Range}");
            return parts.Count > 0 ? string.Join(" · ", parts) : "主动技能";
        }
    }

    [ObservableProperty] private BitmapSource? _icon;

    public async Task LoadIconAsync(MetaImageCache cache)
    {
        if (Icon is null && !string.IsNullOrWhiteSpace(Model.IconUrl))
            Icon = await cache.GetBitmapAsync(Model.IconUrl, 64);
    }
}

public sealed record MetaScaledStatVm(string Label, string ValueText, string GrowthText);

public sealed partial class MetaLeaderboardVm : ObservableObject
{
    public MetaLeaderboardEntry Model { get; }
    public MetaLeaderboardVm(MetaLeaderboardEntry model) => Model = model;

    public string RankText => $"#{Model.Rank}";
    public string RiotId => Model.RiotId;
    public string TierText => string.IsNullOrWhiteSpace(Model.Tier) ? "-" : $"{Model.Tier} {Model.Division} · {Model.Lp} LP";
    public string WinRateText => $"{Model.WinRate:F1}% ({Model.Win}胜{Model.Lose}负)";
    public string KdaText => Model.Kda;
    public string AvgDamageText => $"{Model.AvgDamage:N0}";
    public string OpScoreText => $"{Model.OpScore:F1}";

    [ObservableProperty] private BitmapSource? _icon;

    public async Task LoadIconAsync(MetaImageCache cache)
    {
        if (Icon is null && !string.IsNullOrWhiteSpace(Model.IconUrl))
            Icon = await cache.GetBitmapAsync(Model.IconUrl, 48);
    }
}

public sealed partial class MetaSummonerChampVm : ObservableObject
{
    public MetaSummonerChampionStat Model { get; }
    public MetaSummonerChampVm(MetaSummonerChampionStat model) => Model = model;

    public string Key => Model.Key;
    public string NameZh => Model.NameZh;
    public string WinRateText => $"{Model.WinRate:F1}%";
    public string RecordText => $"{Model.Play}场 ({Model.Win}胜{Model.Lose}负)";
    public string KdaText => $"KDA {Model.Kda} · OP {Model.AvgOpScore:F1}";

    [ObservableProperty] private BitmapSource? _icon;

    public async Task LoadIconAsync(MetaImageCache cache)
    {
        if (Icon is null && !string.IsNullOrWhiteSpace(Model.IconUrl))
            Icon = await cache.GetBitmapAsync(Model.IconUrl, 52);
    }
}

public sealed partial class MetaSummonerRankVm : ObservableObject
{
    public MetaSummonerRankEntry Model { get; }
    public MetaSummonerRankVm(MetaSummonerRankEntry model) => Model = model;

    public string QueueType => Model.QueueType;
    public string TierLine => $"{Model.Tier} {Model.Division} · {Model.Lp} LP";
    public string RecordLine => $"{Model.Wins}胜 {Model.Losses}负 · 胜率 {Model.WinRate:F1}%";

    [ObservableProperty] private BitmapSource? _tierIcon;

    public async Task LoadIconAsync(MetaImageCache cache)
    {
        if (TierIcon is null && !string.IsNullOrWhiteSpace(Model.TierIconUrl))
            TierIcon = await cache.GetBitmapAsync(Model.TierIconUrl, 64);
    }
}

public sealed partial class MetaMatchParticipantVm : ObservableObject
{
    public MetaSummonerMatchParticipant Model { get; }
    public List<MetaEntityIconVm> Items { get; }
    public List<MetaEntityIconVm> Spells { get; }

    public MetaMatchParticipantVm(MetaSummonerMatchParticipant model)
    {
        Model = model;
        Items = model.Items.Select(i => new MetaEntityIconVm(i)).ToList();
        Spells = model.Spells.Select(s => new MetaEntityIconVm(s)).ToList();
    }

    public string RiotId => Model.RiotId;
    public string ChampionKey => Model.ChampionKey;
    public string ChampionNameZh => Model.ChampionNameZh;
    public string KdaText => $"{Model.Kills}/{Model.Deaths}/{Model.Assists}";
    public string DetailStats => $"CS {Model.Cs} · 伤害 {Model.Damage:N0} · OP {Model.OpScore:F1}";

    [ObservableProperty] private BitmapSource? _championIcon;

    public Task LoadIconsAsync(MetaImageCache cache)
    {
        var tasks = new List<Task>();
        if (ChampionIcon is null && !string.IsNullOrWhiteSpace(Model.ChampionIconUrl))
            tasks.Add(LoadHeroAsync(cache));
        tasks.AddRange(Items.Select(i => i.LoadIconAsync(cache)));
        tasks.AddRange(Spells.Select(s => s.LoadIconAsync(cache)));
        return Task.WhenAll(tasks);
    }

    private async Task LoadHeroAsync(MetaImageCache cache)
    {
        ChampionIcon = await cache.GetBitmapAsync(Model.ChampionIconUrl, 48);
    }
}

public sealed partial class MetaSummonerMatchVm : ObservableObject
{
    public MetaSummonerMatchEntry Model { get; }
    public List<MetaEntityIconVm> FocusItems { get; }
    public List<MetaEntityIconVm> FocusSpells { get; }

    public MetaSummonerMatchVm(MetaSummonerMatchEntry model)
    {
        Model = model;
        FocusItems = model.Focus.Items.Select(i => new MetaEntityIconVm(i)).ToList();
        FocusSpells = model.Focus.Spells.Select(s => new MetaEntityIconVm(s)).ToList();
    }

    public string GameId => Model.GameId;
    public bool IsWin => string.Equals(Model.Result, "WIN", StringComparison.OrdinalIgnoreCase);
    public string ResultBadge => IsWin ? "胜利" : string.Equals(Model.Result, "LOSE", StringComparison.OrdinalIgnoreCase) ? "失败" : "重开";
    public Brush ResultBrush => IsWin ? MetaPaletteHelper.WinHighBrush : MetaPaletteHelper.WinLowBrush;
    public string ModeLabel => $"{Model.GameType} · {Math.Max(1, Model.DurationSec / 60)}m{Model.DurationSec % 60:D2}s · {Model.AverageTier}";
    public string ChampionKey => Model.Focus.ChampionKey;
    public string ChampionName => Model.Focus.ChampionNameZh;
    public string KdaLine => $"{Model.Focus.Kills} / {Model.Focus.Deaths} / {Model.Focus.Assists}";
    public string SubStatsLine => $"CS {Model.Focus.Cs} · 伤害 {Model.Focus.Damage:N0} · 经济 {Model.Focus.Gold:N0} · OP {Model.Focus.OpScore:F1} (#{Math.Max(1, Model.Focus.OpScoreRank)})";

    [ObservableProperty] private BitmapSource? _heroIcon;
    [ObservableProperty] private bool _isExpanded;
    [ObservableProperty] private bool _isDetailLoading;

    public ObservableCollection<MetaMatchParticipantVm> BlueTeam { get; } = new();
    public ObservableCollection<MetaMatchParticipantVm> RedTeam { get; } = new();

    public Task LoadIconsAsync(MetaImageCache cache)
    {
        var tasks = new List<Task>();
        if (HeroIcon is null && !string.IsNullOrWhiteSpace(Model.Focus.ChampionIconUrl))
            tasks.Add(LoadHeroAsync(cache));
        tasks.AddRange(FocusItems.Select(i => i.LoadIconAsync(cache)));
        tasks.AddRange(FocusSpells.Select(s => s.LoadIconAsync(cache)));
        return Task.WhenAll(tasks);
    }

    private async Task LoadHeroAsync(MetaImageCache cache)
    {
        HeroIcon = await cache.GetBitmapAsync(Model.Focus.ChampionIconUrl, 56);
    }
}
