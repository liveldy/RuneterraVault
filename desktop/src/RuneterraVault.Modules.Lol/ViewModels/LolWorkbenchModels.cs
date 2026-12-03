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

    public Action<VoiceLineRowVm, string>? NoteEditedCallback { get; set; }

    public void SetNoteSilent(string note)
    {
        _suppressNoteCallback = true;
        try
        {
            Note = note;
        }
        finally
        {
            _suppressNoteCallback = false;
        }
    }

    partial void OnNoteChanged(string value)
    {
        if (!_suppressNoteCallback)
            NoteEditedCallback?.Invoke(this, value);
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

public sealed class EncyclopediaRowVm
{
    public EncyclopediaRowVm(ClientEncyclopediaRecord record) => Record = record;
    public ClientEncyclopediaRecord Record { get; }
    public string Id => Record.Id;
    public string Name => Record.Name;
    public string SubTitle => Record.SubTitle;
    public string Description => Record.Description;
}
