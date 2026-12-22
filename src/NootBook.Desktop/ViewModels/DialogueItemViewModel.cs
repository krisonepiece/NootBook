using NootBook.Desktop.Services;
using NootBook.Domain.Dialogues;

namespace NootBook.Desktop.ViewModels;

/// <summary>Read-only row for one dialogue; replaced as a whole after an edit.</summary>
/// <param name="dialogue">The dialogue shown.</param>
/// <param name="number">1-based position in the notebook.</param>
public sealed class DialogueItemViewModel(Dialogue dialogue, int number)
{
    /// <summary>Underlying dialogue.</summary>
    public Dialogue Dialogue { get; } = dialogue;

    /// <summary>1-based position.</summary>
    public int Number { get; } = number;

    /// <summary>Start time for display.</summary>
    public string TimeText => FormatTime(Dialogue.Start);

    /// <summary>Original text.</summary>
    public string OriginalText => Dialogue.OriginalText;

    /// <summary>Translation, or a placeholder when unmatched.</summary>
    public string TranslationText => Dialogue.Translation ?? UiStrings.Get("UiDialogueNoTranslation");

    /// <summary>Localized alignment status.</summary>
    public string StatusText => Dialogue.AlignmentStatus switch
    {
        AlignmentStatus.Matched => UiStrings.Get("UiAlignmentMatched"),
        AlignmentStatus.NeedsReview => UiStrings.Get("UiAlignmentNeedsReview"),
        AlignmentStatus.Unmatched => UiStrings.Get("UiAlignmentUnmatched"),
        AlignmentStatus.Reviewed => UiStrings.Get("UiAlignmentReviewed"),
        AlignmentStatus.SourceOnly => UiStrings.Get("UiAlignmentSourceOnly"),
        AlignmentStatus.ImportedTranslation => UiStrings.Get("UiAlignmentMatched"),
        AlignmentStatus.AiAligned => UiStrings.Get("UiSubtitleAiAligned"),
        AlignmentStatus.AiSupplemented => UiStrings.Get("UiSubtitleAiSupplemented"),
        _ => Dialogue.AlignmentStatus.ToString(),
    };

    /// <summary>True when a person should check this line.</summary>
    public bool RequiresReview => Dialogue.RequiresReview;

    /// <summary>Shows a pending review marker or the provenance of an accepted AI translation.</summary>
    public bool ShowAlignmentStatus => RequiresReview ||
        Dialogue.AlignmentStatus is AlignmentStatus.AiAligned or AlignmentStatus.AiSupplemented;

    /// <summary>True when an audio clip exists.</summary>
    public bool HasAudio => Dialogue.Audio is not null;

    /// <summary>AI draft explanation plus expressions.</summary>
    public string AnalysisText => Dialogue.Analysis is { Cards.Count: 0 }
        ? UiStrings.Get("UiLineNotInStudyCards")
        : Dialogue.Analysis is { } analysis
        ? analysis.Expressions.Count > 0
            ? string.Format(UiStrings.Get("UiDialogueAnalysisExpressions"), analysis.Explanation, string.Join(UiStrings.Get("UiExpressionListSeparator"), analysis.Expressions))
            : analysis.Explanation
        : UiStrings.Get("UiDialogueNotAnalyzed");

    // List items use this as their accessible name.
    /// <inheritdoc />
    public override string ToString() => $"{OriginalText} · {TranslationText}";

    /// <summary>Formats a timeline value as <c>hh:mm:ss.fff</c>, the format accepted by the editor.</summary>
    public static string FormatTime(TimeSpan value) => value.ToString(@"hh\:mm\:ss\.fff", System.Globalization.CultureInfo.InvariantCulture);
}
