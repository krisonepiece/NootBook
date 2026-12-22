using NootBook.Domain.Dialogues;
using NootBook.Domain.Notebooks;

namespace NootBook.Application.Library;

/// <summary>
/// Content of a shelf notebook that a newer or older copy of the same notebook does not contain. Notebooks do not record
/// who made a card or an edit, so this only states the differences.
/// </summary>
/// <param name="MissingCards">Text of cards the other copy does not have.</param>
/// <param name="ChangedCards">Text of cards whose saved content differs.</param>
/// <param name="Lines">Edited or translated lines that differ, and lines the other copy does not have.</param>
/// <param name="Explanations">Text of lines whose explanation is absent or whose approved explanation differs.</param>
/// <param name="Audio">Text of lines and cards that would lose their original audio.</param>
/// <param name="DetailsDiffer">Whether the title, languages, type or series details differ.</param>
public sealed record NotebookUpdateLosses(IReadOnlyList<string> MissingCards, IReadOnlyList<string> ChangedCards,
    IReadOnlyList<string> Lines, IReadOnlyList<string> Explanations, IReadOnlyList<string> Audio, bool DetailsDiffer)
{
    /// <summary>Whether anything on the shelf would disappear.</summary>
    public bool Any => DetailsDiffer || MissingCards.Count + ChangedCards.Count + Lines.Count + Explanations.Count + Audio.Count > 0;

    /// <summary>Lists what <paramref name="shelf"/> has and <paramref name="replacement"/> lacks.</summary>
    public static NotebookUpdateLosses Compare(Notebook shelf, Notebook replacement)
    {
        var newCards = Cards(replacement).ToDictionary(card => card.Id);
        var newLines = replacement.Dialogues.ToDictionary(line => line.Id);
        // Realigned subtitles get new IDs; the same sentence with the same translation has not disappeared.
        var newTexts = replacement.Dialogues.Select(line => (line.OriginalText, line.Translation)).ToHashSet();
        var newOriginals = replacement.Dialogues.Select(line => line.OriginalText).ToHashSet();
        var manual = shelf.ManualDialogueIds.ToHashSet();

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
            else if ((line.Translation is not null && other.Translation is null) ||
                ((IsEdited(line) || manual.Contains(line.Id)) && (line.OriginalText, line.Translation, line.Start, line.End) !=
                    (other.OriginalText, other.Translation, other.Start, other.End)))
            {
                lines.Add(line.OriginalText != other.OriginalText ? line.OriginalText : line.Translation ?? line.OriginalText);
            }

            var approved = shelf.FinalExplanations.GetValueOrDefault(line.Id);
            if ((approved is not null && approved != replacement.FinalExplanations.GetValueOrDefault(line.Id)) ||
                (line.Analysis is not null && other?.Analysis is null))
                explanations.Add(line.OriginalText);
            if (line.Audio is not null && other?.Audio is null)
                audio.Add(line.OriginalText);
        }

        return new(missingCards, changedCards, lines, explanations, audio,
            (shelf.Title, shelf.SourceLanguage, shelf.TargetLanguage, shelf.Kind, shelf.MediaDetails) !=
            (replacement.Title, replacement.SourceLanguage, replacement.TargetLanguage, replacement.Kind, replacement.MediaDetails));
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

    private static bool SameContent(PinCard first, PinCard second) =>
        first.SourceIds.SequenceEqual(second.SourceIds) &&
        first with { SourceIds = [], Audio = null, SourceFingerprint = null } == second with { SourceIds = [], Audio = null, SourceFingerprint = null };

    // The states a rebuild also preserves: confirmed or corrected by a person, or a translation they accepted.
    private static bool IsEdited(Dialogue line) => line.AlignmentStatus is AlignmentStatus.Reviewed or
        AlignmentStatus.AiAligned or AlignmentStatus.AiSupplemented or AlignmentStatus.ImportedTranslation;
}
