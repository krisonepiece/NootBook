using NootBook.Domain.Dialogues;
using NootBook.Domain.Notebooks;

namespace NootBook.Application.Library;

/// <summary>
/// Content of a shelf notebook that a newer or older copy of the same notebook does not contain. Notebooks do not record
/// who made a card or an edit, so this only states the differences.
/// </summary>
/// <param name="MissingCards">Text of cards the other copy does not have.</param>
/// <param name="ChangedCards">Text of cards whose saved content differs.</param>
/// <param name="Lines">Lines whose text, translation or timing differs, and lines the other copy does not have.</param>
/// <param name="Explanations">Text of lines whose explanation is absent or differs.</param>
/// <param name="Audio">Text of lines and cards that would lose their original audio.</param>
/// <param name="DetailsDiffer">Whether the title, languages, type or series details differ.</param>
public sealed record NotebookUpdateLosses(IReadOnlyList<string> MissingCards, IReadOnlyList<string> ChangedCards,
    IReadOnlyList<string> Lines, IReadOnlyList<string> Explanations, IReadOnlyList<string> Audio, bool DetailsDiffer)
{
    /// <summary>Lines with a private note, pin or practice mark whose ID the other copy does not have, so the record would match no line.</summary>
    public IReadOnlyList<string> PersonalRecords { get; init; } = [];

    /// <summary>Whether anything on the shelf would disappear.</summary>
    public bool Any => DetailsDiffer || PersonalRecords.Count + MissingCards.Count + ChangedCards.Count + Lines.Count + Explanations.Count + Audio.Count > 0;

    /// <summary>
    /// Lists what <paramref name="shelf"/> has and <paramref name="replacement"/> lacks. <paramref name="personalIds"/> are
    /// the items of this notebook that private learning records refer to.
    /// </summary>
    public static NotebookUpdateLosses Compare(Notebook shelf, Notebook replacement, IReadOnlySet<Guid>? personalIds = null)
    {
        var newCards = Cards(replacement).ToDictionary(card => card.Id);
        var newLines = replacement.Dialogues.ToDictionary(line => line.Id);
        // Realigned subtitles get new IDs; the same sentence with the same translation has not disappeared.
        var newTexts = replacement.Dialogues.Select(line => (line.OriginalText, line.Translation)).ToHashSet();
        var newOriginals = replacement.Dialogues.Select(line => line.OriginalText).ToHashSet();

        List<string> missingCards = [], changedCards = [], lines = [], explanations = [], audio = [];
        foreach (var card in Cards(shelf))
        {
            if (!newCards.TryGetValue(card.Id, out var other))
            {
                missingCards.Add(card.Text);
                continue;
            }
            if (!SameContent(card, other))
                changedCards.Add(card.Text);
            if (card.Audio is not null && other.Audio is null)
                audio.Add(card.Text);
        }
        foreach (var line in shelf.Dialogues)
        {
            var other = newLines.GetValueOrDefault(line.Id);
            if (other is null)
            {
                if (line.Translation is null ? !newOriginals.Contains(line.OriginalText) : !newTexts.Contains((line.OriginalText, line.Translation)))
                    lines.Add(line.Translation ?? line.OriginalText);
            }
            // Auto-saved edits leave no mark on a line, so any difference may be the user's; a translation the shelf lacks is a gain.
            else if ((line.OriginalText, line.Start, line.End) != (other.OriginalText, other.Start, other.End) ||
                (line.Translation is not null && line.Translation != other.Translation))
            {
                lines.Add(line.OriginalText != other.OriginalText ? line.OriginalText : line.Translation ?? line.OriginalText);
            }

            var approved = shelf.FinalExplanations.GetValueOrDefault(line.Id);
            if ((approved is not null && approved != replacement.FinalExplanations.GetValueOrDefault(line.Id)) ||
                (line.Analysis is not null && !SameAnalysis(line.Analysis, other?.Analysis)))
                explanations.Add(line.OriginalText);
            if (line.Audio is not null && other?.Audio is null)
                audio.Add(line.OriginalText);
        }

        return new(missingCards, changedCards, lines, explanations, audio,
            (shelf.Title, shelf.SourceLanguage, shelf.TargetLanguage, shelf.Kind, shelf.MediaDetails) !=
            (replacement.Title, replacement.SourceLanguage, replacement.TargetLanguage, replacement.Kind, replacement.MediaDetails))
        {
            PersonalRecords = personalIds is null ? [] : shelf.Dialogues
                .Where(line => personalIds.Contains(line.Id) && !newLines.ContainsKey(line.Id)).Select(line => line.OriginalText).ToArray(),
        };
    }

    // Adopted expressions are shown as cards until they are saved as one.
    private static IEnumerable<PinCard> Cards(Notebook notebook)
    {
        var saved = notebook.PinCards.Select(card => card.Id).ToHashSet();
        return notebook.PinCards.Concat(notebook.Expressions.Where(expression => !saved.Contains(expression.Id))
            .Select(expression => new PinCard(expression.Id, expression.Quote)
            {
                DictionaryForm = expression.DictionaryForm, Meaning = expression.Meaning, SourceIds = [expression.DialogueId],
            }));
    }

    private static bool SameAnalysis(AnalysisDraft first, AnalysisDraft? second) =>
        second is not null && first.Explanation == second.Explanation && first.Expressions.SequenceEqual(second.Expressions);

    private static bool SameContent(PinCard first, PinCard second) =>
        first.SourceIds.SequenceEqual(second.SourceIds) &&
        first with { SourceIds = [], Audio = null, SourceFingerprint = null } == second with { SourceIds = [], Audio = null, SourceFingerprint = null };
}
