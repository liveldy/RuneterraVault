using System.Collections.ObjectModel;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using RuneterraVault.Core.LoL;

namespace RuneterraVault.Modules.Lol.ViewModels;

public sealed partial class VoiceLineRowVm : ObservableObject
{
    private bool _suppressNoteCallback;

    public VoiceLineRowVm(MappedVoiceLine model)
    {
        Model = model;
    }

    public MappedVoiceLine Model { get; }

    public uint WemId => Model.WemId;
    public string PrimaryEventName => Model.PrimaryEventName;
    public string SemanticGroup => Model.SemanticGroup;
    public string AudioCategory => Model.AudioCategory;
    public string CodecName => Model.CodecName;
    public string SizeLabel => WadSummaryItem.FormatBytes(Model.SizeBytes);
    public string AllEventsTooltip => Model.EventSummary;

    [ObservableProperty] private string _transcript = "";
    [ObservableProperty] private string _detectedLanguage = "";
    [ObservableProperty] private string _transcriptStatus = "未转文字";
    [ObservableProperty] private string _note = "";
    [ObservableProperty] private bool _isSelectedForBatch;
    public bool HasNote => !string.IsNullOrWhiteSpace(Note);

    public Action<VoiceLineRowVm, string>? NoteEditedCallback { get; set; }

    public void SetNoteSilent(string note)
    {
        _suppressNoteCallback = true;
        try
        {
            Note = note;
            OnPropertyChanged(nameof(HasNote));
        }
        finally
        {
            _suppressNoteCallback = false;
        }
    }

    partial void OnNoteChanged(string value)
    {
        OnPropertyChanged(nameof(HasNote));
        if (!_suppressNoteCallback)
            NoteEditedCallback?.Invoke(this, value);
    }
}

public sealed partial class CatalogEntityRowVm : ObservableObject
{
    public CatalogEntityRowVm(ChampionCatalogItem champ)
    {
        Champion = champ;
        SecondaryBadge = champ.LocaleBadge;
    }

    public CatalogEntityRowVm(LittleLegendCatalogItem littleLegend)
    {
        LittleLegend = littleLegend;
        SecondaryBadge = $"{littleLegend.VariantCount} 形态";
    }

    public ChampionCatalogItem? Champion { get; }
    public LittleLegendCatalogItem? LittleLegend { get; }
    public string SecondaryBadge { get; }

    [ObservableProperty] private string _displayName = "";
    [ObservableProperty] private ImageSource? _avatarImage;

    public void RefreshName(bool showChinese)
    {
        DisplayName = Champion is not null
            ? Champion.GetDisplayName(showChinese)
            : LittleLegend!.GetDisplayName(showChinese);
    }
}

public sealed partial class SkinNodeRowVm : ObservableObject
{
    public SkinNodeRowVm(ChampionSkinNode node, string subStatsText)
    {
        Node = node;
        SubStatsText = subStatsText;
        IsChroma = node.IsChroma;
        IsMythicChroma = node.IsMythicChroma;
        BadgeText = node.IsMythicChroma ? "臻彩" : (node.IsChroma ? "炫彩" : "");
        ColorBrushes = ParseSwatches(node.ChromaColors);
    }

    public ChampionSkinNode Node { get; }
    public string SubStatsText { get; }
    public bool IsChroma { get; }
    public bool IsMythicChroma { get; }
    public string BadgeText { get; }
    public bool HasBadge => !string.IsNullOrEmpty(BadgeText);
    public IReadOnlyList<Brush> ColorBrushes { get; }

    [ObservableProperty] private string _displayName = "";
    [ObservableProperty] private ImageSource? _avatarImage;

    public void RefreshName(bool showChinese) => DisplayName = Node.GetDisplayLabel(showChinese);

    private static IReadOnlyList<Brush> ParseSwatches(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return Array.Empty<Brush>();
        var list = new List<Brush>();
        foreach (var hex in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                if (ColorConverter.ConvertFromString(hex) is Color c)
                {
                    var b = new SolidColorBrush(c);
                    b.Freeze();
                    list.Add(b);
                }
            }
            catch { }
        }
        return list;
    }
}

public sealed record WadNodeRow(
    WadSummaryItem Summary,
    string DisplayLabel,
    string SubLabel);

public sealed record WadEntryRow(
    WadEntryItem Entry,
    string DisplayPath,
    string ExtensionLabel,
    string SizeLabel,
    string CategoryLabel);

public sealed record EncyclopediaCategoryTab(string Key, string Label);

public sealed partial class EncyclopediaRowVm : ObservableObject
{
    public EncyclopediaRowVm(ClientEncyclopediaRecord record, BgmTrackRecord? bgmTrack = null)
    {
        Record = record;
        BgmTrack = bgmTrack;
    }

    public ClientEncyclopediaRecord Record { get; }
    public BgmTrackRecord? BgmTrack { get; }
    public bool IsBgm => BgmTrack is not null;

    public string Id => Record.Id;
    public string Name => Record.Name;
    public string SubTitle => Record.SubTitle;
    public string Description => Record.Description;

    public string TooltipText => BgmTrack is not null
        ? $"{BgmTrack.Title}\n分类: {BgmTrack.CategoryTag} · 大小: {BgmTrack.SizeLabel}\n使用时机: {BgmTrack.UsageScenario}"
        : (string.IsNullOrWhiteSpace(SubTitle) ? $"{Name} (ID: {Id})" : $"{Name} (ID: {Id})\n{SubTitle}");

    public string BgmTileTag => BgmTrack?.CategoryTag ?? "";
    public string BgmBadgeCode => BgmTrack?.CategoryTag switch
    {
        "排队大厅" => "QUEUE",
        "选人 BP" => "DRAFT",
        "云顶之弈" => "TFT",
        "大厅与活动" => "HUB",
        "对局 · 峡谷" => "RIFT",
        "对局 · 大乱斗" => "ARAM",
        "对局 · 云顶" => "BOARD",
        "对局 · 竞技场" => "ARENA",
        _ => "BGM"
    };

    [ObservableProperty] private ImageSource? _thumbImage;
    public bool ThumbRequested { get; set; }
}

public sealed partial class ChampionSpellDetailVm : ObservableObject
{
    public ChampionSpellDetailVm(ClientSpellInfo info) => Info = info;
    public ClientSpellInfo Info { get; }
    public string SlotKey => Info.SlotKey;
    public string Name => Info.Name;
    public string Description => Info.Description;
    public string MetaLine => string.IsNullOrWhiteSpace(Info.CooldownText)
        ? ""
        : (string.IsNullOrWhiteSpace(Info.CostText) ? $"冷却: {Info.CooldownText}" : $"冷却: {Info.CooldownText} · 消耗: {Info.CostText}");

    [ObservableProperty] private ImageSource? _iconImage;
}

public sealed partial class ChampionChromaDetailVm : ObservableObject
{
    public ChampionChromaDetailVm(ClientSkinChromaMeta meta)
    {
        Meta = meta;
        IsMythic = meta.IsMythicChroma;
        Badge = meta.IsMythicChroma ? "臻彩" : "炫彩";
        var brushes = new List<Brush>();
        foreach (var hex in meta.Colors)
        {
            try
            {
                if (ColorConverter.ConvertFromString(hex) is Color c)
                {
                    var b = new SolidColorBrush(c);
                    b.Freeze();
                    brushes.Add(b);
                }
            }
            catch { }
        }
        ColorBrushes = brushes;
    }

    public ClientSkinChromaMeta Meta { get; }
    public bool IsMythic { get; }
    public string Badge { get; }
    public string Name => Meta.Name;
    public string Description => string.IsNullOrWhiteSpace(Meta.Description) ? Meta.RaritySummary : Meta.Description;
    public IReadOnlyList<Brush> ColorBrushes { get; }

    [ObservableProperty] private ImageSource? _previewImage;
}

public sealed partial class ChampionSkinDetailVm : ObservableObject
{
    public ChampionSkinDetailVm(ClientSkinMeta meta)
    {
        Meta = meta;
        foreach (var ch in meta.Chromas)
            Chromas.Add(new ChampionChromaDetailVm(ch));
        var extraParts = new List<string>();
        if (meta.IsLegacy) extraParts.Add("限定 / 下架");
        if (meta.Chromas.Count > 0)
        {
            var mythicCount = meta.Chromas.Count(c => c.IsMythicChroma);
            extraParts.Add(mythicCount > 0
                ? $"含 {meta.Chromas.Count} 款炫彩（其中 {mythicCount} 款臻彩）"
                : $"含 {meta.Chromas.Count} 款炫彩");
        }
        if (meta.QuestTiers.Count > 0) extraParts.Add($"多阶形态 {meta.QuestTiers.Count} 阶");
        ExtraSummary = string.Join(" · ", extraParts);
    }

    public ClientSkinMeta Meta { get; }
    public string Name => $"{Meta.Name} (#{Meta.SkinIndex})";
    public string RarityLabel => Meta.RarityLabel;
    public bool IsSpecial => Meta.IsMythicOrSpecial;
    public string ExtraSummary { get; }
    public string Description => string.IsNullOrWhiteSpace(Meta.Description) ? (string.IsNullOrWhiteSpace(Meta.FeaturesText) ? "暂无皮肤背景描述" : Meta.FeaturesText) : Meta.Description;
    public ObservableCollection<ChampionChromaDetailVm> Chromas { get; } = new();
    public bool HasChromas => Chromas.Count > 0;

    [ObservableProperty] private ImageSource? _verticalPortrait;
}

public sealed partial class ChampionDetailVm : ObservableObject
{
    public ChampionDetailVm(RichChampionProfile profile)
    {
        Profile = profile;
        foreach (var sp in profile.Spells)
            Spells.Add(new ChampionSpellDetailVm(sp));
        if (profile.Passive is not null)
            Passive = new ChampionSpellDetailVm(profile.Passive);
        foreach (var sk in profile.Skins)
            Skins.Add(new ChampionSkinDetailVm(sk));
        RolesText = profile.Roles.Count > 0 ? string.Join(" / ", profile.Roles) : "-";
        CombatSummary = $"{profile.AttackType} · {profile.DamageType} · 难度 {profile.DifficultyScore}/3 · 物理/法系 {profile.DamageScore}/3 · 生存 {profile.DurabilityScore}/3 · 控制 {profile.CrowdControlScore}/3 · 机动 {profile.MobilityScore}/3 · 功能 {profile.UtilityScore}/3";
        int totalChroma = profile.Skins.Sum(s => s.Chromas.Count);
        int mythicChroma = profile.Skins.Sum(s => s.Chromas.Count(c => c.IsMythicChroma));
        SkinStatsLine = $"共 {profile.Skins.Count} 款皮肤 · {totalChroma} 款炫彩（含 {mythicChroma} 款臻彩）";
    }

    public RichChampionProfile Profile { get; }
    public string HeaderTitle => $"{Profile.Name} · {Profile.Title} ({Profile.Alias} · ID {Profile.ChampionId})";
    public string RolesText { get; }
    public string CombatSummary { get; }
    public string SkinStatsLine { get; }
    public string ShortBio => string.IsNullOrWhiteSpace(Profile.ShortBio) ? "暂无背景传记" : Profile.ShortBio;
    public ChampionSpellDetailVm? Passive { get; }
    public ObservableCollection<ChampionSpellDetailVm> Spells { get; } = new();
    public ObservableCollection<ChampionSkinDetailVm> Skins { get; } = new();
    [ObservableProperty] private ImageSource? _portraitImage;
}
