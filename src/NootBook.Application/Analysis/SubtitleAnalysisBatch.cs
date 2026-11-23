using NootBook.Domain.Dialogues;

namespace NootBook.Application.Analysis;

/// <summary>
/// One batch sent to an AI analyzer. Only subtitle text crosses this boundary:
/// no media paths, audio, timeline, secrets or learning records.
/// </summary>
/// <param name="SourceLanguage">BCP 47 tag of <see cref="SubtitleAnalysisItem.OriginalText"/>.</param>
/// <param name="TargetLanguage">BCP 47 tag of translations and of the explanation to write.</param>
/// <param name="Items">Core dialogues to analyze.</param>
/// <param name="Before">Read-only context preceding the batch.</param>
/// <param name="After">Read-only context following the batch.</param>
public sealed record SubtitleAnalysisBatch(
    string SourceLanguage,
    string TargetLanguage,
    IReadOnlyList<SubtitleAnalysisItem> Items,
    IReadOnlyList<SubtitleContext> Before,
    IReadOnlyList<SubtitleContext> After)
{
    /// <summary>Optional comma-separated card types requested for this analysis.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? CardKinds { get; init; }

    /// <summary>Uses the entire input to draft a single manually entered study card.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsStudyCardDraft { get; init; }
}

/// <summary>A dialogue to analyze.</summary>
/// <param name="DialogueId">ID the result must echo back.</param>
/// <param name="OriginalText">Original text.</param>
/// <param name="Translation">Aligned translation, if any.</param>
public sealed record SubtitleAnalysisItem(Guid DialogueId, string OriginalText, string? Translation);

/// <summary>Neighbouring line used only as context.</summary>
/// <param name="Text">Original text.</param>
/// <param name="Translation">Aligned translation, if any.</param>
public sealed record SubtitleContext(string Text, string? Translation);

/// <summary>Analyzer output for one dialogue.</summary>
/// <param name="DialogueId">ID from the request.</param>
/// <param name="Analysis">Draft analysis.</param>
public sealed record DialogueAnalysisResult(Guid DialogueId, AnalysisDraft Analysis)
{
    /// <summary>Sentence cards omitted because their quotes could not be verified against the subtitles.</summary>
    public int SkippedSentenceCards { get; init; }
}
