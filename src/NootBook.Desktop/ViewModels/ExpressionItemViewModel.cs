using NootBook.Application.Notebooks.Expressions;
using NootBook.Desktop.Services;
using NootBook.Domain.Expressions;

namespace NootBook.Desktop.ViewModels;

/// <summary>Read-only row for either a human-adopted expression or an untrusted AI candidate.</summary>
/// <param name="Saved">Adopted entry, if any.</param>
/// <param name="Candidate">Unadopted candidate, if any.</param>
/// <param name="Source">Current source dialogue, if it still exists.</param>
public sealed record ExpressionItemViewModel(
    NotebookExpression? Saved, ExpressionCandidate? Candidate, DialogueItemViewModel? Source)
{
    /// <summary>Source/text identity.</summary>
    public ExpressionCandidateKey Key => Candidate?.Key ?? new(Saved!.DialogueId, Saved.Quote);

    /// <summary>Original excerpt or generated candidate text.</summary>
    public string Text => Saved?.Quote ?? Candidate!.Key.Text;

    /// <summary>Human-reviewed dictionary form.</summary>
    public string DictionaryForm => Saved?.DictionaryForm ?? "";

    /// <summary>Human-reviewed meaning or notes.</summary>
    public string Meaning => Saved?.Meaning ?? "";

    /// <summary>Current source, or the retained historical source for an adopted entry.</summary>
    public string SourceText => Source?.OriginalText ?? Saved?.SourceText ?? UiStrings.Get("UiExpressionMissingSource");

    /// <summary>Adoption and source-validation status.</summary>
    public string Status => Saved is not null
        ? Source?.OriginalText == Saved.SourceText ? UiStrings.Get("UiExpressionAdopted") : UiStrings.Get("UiExpressionAdoptedChanged")
        : Source is null ? UiStrings.Get("UiExpressionDraftMissingSource")
        : Candidate!.SourceChanged ? UiStrings.Get("UiExpressionDraftChanged")
        : Candidate.MatchesSource ? UiStrings.Get("UiExpressionUnadopted") : UiStrings.Get("UiExpressionDraftNotFound");

    /// <summary>Readable source position.</summary>
    public string SourceLabel => Source is null ? UiStrings.Get("UiExpressionNoCurrentSource") : string.Format(UiStrings.Get("UiExpressionSourcePosition"), Source.Number, Source.TimeText);

    /// <summary>Generated sentence explanation and provenance, never silently presented as a reviewed meaning.</summary>
    public string DraftDetails => Candidate is null ? UiStrings.Get("UiExpressionManualDetails")
        : string.Format(UiStrings.Get("UiExpressionDraftDetails"), OriginLabel, Candidate.Explanation);

    private string OriginLabel => Candidate?.Origin switch
    {
        ExpressionOrigin.Committed => UiStrings.Get("UiExpressionOriginCommitted"),
        _ => Candidate?.Provider ?? "",
    };
}
