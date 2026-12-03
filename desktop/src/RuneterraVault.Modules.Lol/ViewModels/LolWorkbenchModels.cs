using CommunityToolkit.Mvvm.ComponentModel;
using RuneterraVault.Core.LoL;

namespace RuneterraVault.Modules.Lol.ViewModels;

public sealed partial class VoiceLineRowVm : ObservableObject
{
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
    [ObservableProperty] private string _transcriptStatus = "未转写";
    [ObservableProperty] private bool _isSelectedForBatch;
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
