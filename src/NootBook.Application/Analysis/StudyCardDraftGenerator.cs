using NootBook.Domain.Dialogues;

namespace NootBook.Application.Analysis;

/// <summary>Generates editable field suggestions for one piece of text without saving any teaching content.</summary>
public static class StudyCardDraftGenerator
{
    /// <summary>Requests one card covering the entire original text.</summary>
    public static async Task<LearningCard?> GenerateAsync(IAiSubtitleAnalyzer analyzer, string original,
        string sourceLanguage, string targetLanguage, int? maxPromptTokens, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(original);
        var id = Guid.NewGuid();
        var batch = new SubtitleAnalysisBatch(sourceLanguage, targetLanguage, [new(id, original, null)], [], [])
        {
            IsStudyCardDraft = true,
        };
        if (maxPromptTokens is { } limit && SubtitlePromptBudget.Estimate(batch) > limit)
            throw new InvalidOperationException("The study card text exceeds the configured AI input budget.");

        var results = await analyzer.AnalyzeAsync(batch, cancellationToken);
        AnalysisResultValidator.Validate([id], results);
        var cards = results[0].Analysis.Cards;
        if (cards is not { Count: > 0 })
            return null;
        if (cards.Count != 1 || cards[0].FollowingCues != 0 ||
            !string.Equals(cards[0].Quote.Trim(), original, StringComparison.Ordinal))
            throw new InvalidDataException("The AI response must describe the entire original text in one study card.");

        var card = cards[0];
        if (card.Vocabulary?.PartOfSpeech is { } partOfSpeech &&
            !VocabularyDetails.PartOfSpeechOptions.Contains(partOfSpeech, StringComparer.Ordinal))
            throw new InvalidDataException("The AI response contains a part of speech outside the supported list.");

        return card;
    }
}
