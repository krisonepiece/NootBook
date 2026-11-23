using System.Diagnostics.CodeAnalysis;
using NootBook.Domain.Dialogues;

namespace NootBook.Application.Analysis;

/// <summary>Shared validation for provider output and cached results before they can become Notebook data.</summary>
public static class AnalysisResultValidator
{
    /// <summary>Rejects missing, duplicate, unknown IDs and invalid analysis fields.</summary>
    /// <param name="expectedIds">Exactly the core dialogue IDs, not context IDs.</param>
    /// <param name="results">Untrusted provider or checkpoint data.</param>
    public static void Validate(IReadOnlyCollection<Guid> expectedIds, [NotNull] IReadOnlyList<DialogueAnalysisResult>? results)
    {
        if (results is null)
        {
            throw new InvalidDataException("The AI response is missing the result list.");
        }

        var expected = expectedIds.ToHashSet();
        var nonNull = results.Where(r => r is not null).ToArray();
        var actual = nonNull.Select(r => r.DialogueId).ToHashSet();
        var missing = expected.Count(id => !actual.Contains(id));
        var duplicates = nonNull.Length - actual.Count;
        var unknown = nonNull.Count(r => !expected.Contains(r.DialogueId));
        var empty = results.Count - nonNull.Length;
        if (results.Count != expectedIds.Count || actual.Count != expectedIds.Count || missing > 0 || unknown > 0 || empty > 0)
        {
            throw new InvalidDataException(
                $"The AI response is incomplete: expected {expectedIds.Count} results, received {results.Count}. " +
                $"{missing} missing, {duplicates} duplicate, {unknown} unknown IDs, and {empty} empty results.");
        }

        var byId = nonNull.ToDictionary(r => r.DialogueId);
        var position = 0;
        foreach (var id in expectedIds)
        {
            position++;
            var result = byId[id];
            var analysis = result.Analysis;
            var reason = InvalidField(analysis);
            if (reason is null && (result.SkippedSentenceCards is < 0 or > 3 ||
                (analysis?.Cards?.Count ?? 0) + result.SkippedSentenceCards > 3))
            {
                reason = "The dialogue line exceeds the card limit";
            }
            if (reason is not null)
            {
                throw new InvalidDataException($"AI result {position} in this batch: {reason}.");
            }
        }
    }

    private static string? InvalidField(AnalysisDraft? analysis)
    {
        if (analysis is null)
        {
            return "missing analysis object";
        }

        if (analysis.Explanation is null || (analysis.Cards is null && string.IsNullOrWhiteSpace(analysis.Explanation)))
        {
            return "explanation is missing or blank";
        }

        if (analysis.Explanation.Length > 64_000)
        {
            return "explanation exceeds 64,000 characters";
        }

        if (analysis.Expressions is not { } expressions)
        {
            return "expressions is missing; use an empty array when there are no expressions";
        }

        if (expressions.Count > 100)
        {
            return "expressions contains more than 100 entries";
        }

        if (expressions.Any(string.IsNullOrWhiteSpace))
        {
            return "expressions contains a blank entry; use an empty array when there are no expressions";
        }

        if (expressions.Any(e => e.Length > 4000))
        {
            return "an expression exceeds 4,000 characters";
        }

        if (analysis.Cards is not { } cards)
            return null;

        if (cards.Count > 3)
            return "more than three cards refer to the same dialogue line";

        if (cards.Any(card => card is null || card.Kind is not ("word" or "phrase" or "sentence") ||
                !ValidCardText(card.Quote) || !ValidCardText(card.Meaning) || !ValidCardText(card.Usage) || !ValidCardText(card.Example) ||
                (card.Pattern is not null && !ValidCardText(card.Pattern)) ||
                (card.CefrLevel is not null && !LearningCard.CefrLevels.Contains(card.CefrLevel, StringComparer.Ordinal)) ||
                card.FollowingCues is < 0 or > LearningCard.MaxFollowingCues ||
                card.DictionaryForm?.Length > 4000 || card.Vocabulary?.IsValid(4000) == false ||
                (card.Kind != "sentence" && card.FollowingCues != 0)))
            return "a card has invalid fields or an invalid subtitle span";

        if (cards.Select(card => (card.Kind, card.Quote, card.FollowingCues)).Distinct().Count() != cards.Count)
            return "duplicate cards refer to the same dialogue line";

        return null;
    }

    private static bool ValidCardText(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 4000;
}
