using CommunityToolkit.Mvvm.ComponentModel;
using NootBook.Domain.Subtitles;

namespace NootBook.Desktop.ViewModels;

/// <summary>One source subtitle candidate for explicit manual alignment.</summary>
/// <param name="cue">Offset-corrected cue.</param>
public partial class SubtitleCueItemViewModel(SubtitleCue cue) : ViewModelBase
{
    /// <summary>Source cue including its original sequence number.</summary>
    public SubtitleCue Cue { get; } = cue;

    /// <summary>Sequence number, time range and normalized text shown to the user.</summary>
    public string Label => $"#{Cue.Sequence}  {DialogueItemViewModel.FormatTime(Cue.Start)} – {DialogueItemViewModel.FormatTime(Cue.End)}\n{Cue.Text}";

    /// <summary>Whether this translation cue should be linked.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}
