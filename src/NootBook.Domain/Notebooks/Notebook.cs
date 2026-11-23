using NootBook.Domain.Common;
using NootBook.Domain.Dialogues;
using NootBook.Domain.Expressions;
using NootBook.Domain.Media;
using NootBook.Domain.Subtitles;

namespace NootBook.Domain.Notebooks;

/// <summary>
/// Aggregate root: a learning notebook for one movie, episode, video or themed collection.
/// Holds dialogues with their AI drafts today; user-written notes are a planned extension (V1+).
/// A user's <c>Library</c> contains many notebooks; a notebook is shared as a PinPack (<c>.pinpack</c>).
/// </summary>
/// <param name="NotebookId">Stable notebook identifier, kept across rebuilds of the same work directory.</param>
/// <param name="Title">Display title.</param>
/// <param name="SourceLanguage">BCP 47 tag of the language being learned (e.g. <c>en</c>, <c>ja</c>).</param>
/// <param name="TargetLanguage">BCP 47 tag of explanations and optional translation subtitles (e.g. <c>zh-Hant</c>).</param>
/// <param name="Dialogues">Ordered dialogues.</param>
/// <param name="CreatedAt">Creation time (UTC).</param>
public sealed record Notebook(
    Guid NotebookId,
    string Title,
    string SourceLanguage,
    string TargetLanguage,
    IReadOnlyList<Dialogue> Dialogues,
    DateTimeOffset CreatedAt)
{
    /// <summary>Cache key of the analyzer used to produce the stored teaching suggestions.</summary>
    public string AnalysisProvider { get; init; } = "none";

    /// <summary>Local media source, if audio was extracted.</summary>
    public MediaItem? Media { get; init; }

    private readonly MediaKind? kind;

    /// <summary>How the notebook is organized, independently of its attached media.</summary>
    public MediaKind Kind
    {
        get => kind ?? Media?.Kind ?? (Sources.Count > 0 ? MediaKind.Mixed : MediaKind.Video);
        init => kind = value;
    }

    /// <summary>Optional film year, series season and episode, or course chapter and lesson.</summary>
    public NotebookMediaDetails? MediaDetails { get; init; }

    /// <summary>Base filename of the most recently replaced original subtitle track.</summary>
    public string? OriginalSubtitleFileName { get; init; }

    /// <summary>Committed original replacement track used for review and future rebuilds.</summary>
    public IReadOnlyList<SubtitleCue> ReplacementOriginalCues { get; init; } = [];

    /// <summary>Translation cues committed through the notebook editor, with stable cue sequence identifiers.</summary>
    public IReadOnlyList<SubtitleCue> ImportedTranslationCues { get; init; } = [];

    /// <summary>Base filename of the last translation file imported through the notebook editor.</summary>
    public string? ImportedTranslationFileName { get; init; }

    /// <summary>Source-derived dialogue IDs excluded by the user, retained across rebuilds.</summary>
    public IReadOnlyList<Guid> DeletedDialogueIds { get; init; } = [];

    /// <summary>IDs created by manual split/merge operations, retained independently of automatic alignment.</summary>
    public IReadOnlyList<Guid> ManualDialogueIds { get; init; } = [];

    /// <summary>Monotonic committed revision used to reject stale editor writes.</summary>
    public long Revision { get; init; }

    /// <summary>Human-adopted expressions, independent of regenerated AI drafts.</summary>
    public IReadOnlyList<NotebookExpression> Expressions { get; init; } = [];

    /// <summary>Dismissed AI candidates, retained across rebuilds.</summary>
    public IReadOnlyList<ExpressionCandidateKey> DismissedExpressions { get; init; } = [];

    /// <summary>Human-approved explanations keyed by stable dialogue ID.</summary>
    public IReadOnlyDictionary<Guid, string> FinalExplanations { get; init; } = new Dictionary<Guid, string>();

    /// <summary>Saved learning cards, independent of AI suggestions.</summary>
    public IReadOnlyList<PinCard> PinCards { get; init; } = [];

    /// <summary>Sources copied into a themed collection, with independent local dialogue IDs.</summary>
    public IReadOnlyList<NotebookSource> Sources { get; init; } = [];

    /// <summary>Validates and updates the notebook's editable metadata without replacing learning content.</summary>
    public Notebook UpdateMetadata(string title, string sourceLanguage, string targetLanguage, MediaKind kind) =>
        UpdateMetadata(title, sourceLanguage, targetLanguage, kind, kind == Kind ? MediaDetails : null);

    /// <summary>Validates and updates the notebook's editable metadata and type-specific details.</summary>
    public Notebook UpdateMetadata(string title, string sourceLanguage, string targetLanguage, MediaKind kind, NotebookMediaDetails? details)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        if (!Enum.IsDefined(kind))
            throw new ArgumentOutOfRangeException(nameof(kind));
        if (Sources.Count > 1 && kind != MediaKind.Mixed)
            throw new InvalidOperationException("A notebook with several sources must remain a themed collection.");

        return this with
        {
            Title = title.Trim(),
            SourceLanguage = LanguageTag.Normalize(sourceLanguage),
            TargetLanguage = LanguageTag.Normalize(targetLanguage),
            Kind = kind,
            MediaDetails = NotebookMediaDetails.Normalize(kind, details),
        };
    }

    /// <summary>Validates and updates type-specific details without modifying the notebook's other fields.</summary>
    public Notebook WithMediaDetails(NotebookMediaDetails? details) =>
        this with { MediaDetails = NotebookMediaDetails.Normalize(Kind, details) };

    /// <summary>Adds or updates an expression using a current dialogue as verifiable source evidence.</summary>
    /// <param name="id">Existing expression ID, or null to add one.</param>
    /// <param name="dialogueId">Current source dialogue.</param>
    /// <param name="quote">Verbatim source excerpt.</param>
    /// <param name="dictionaryForm">Optional dictionary form.</param>
    /// <param name="meaning">Optional meaning or notes.</param>
    /// <returns>The notebook with the human-reviewed expression.</returns>
    public Notebook SaveExpression(Guid? id, Guid dialogueId, string quote, string? dictionaryForm, string? meaning)
    {
        var source = FindDialogue(dialogueId);
        if (id is { } existing && !Expressions.Any(e => e.Id == existing))
        {
            throw new KeyNotFoundException("The expression to edit was not found. Reload the notebook.");
        }

        var expression = new NotebookExpression(id ?? Guid.NewGuid(), dialogueId, source.OriginalText,
            quote.Trim(), NormalizeTranslation(dictionaryForm), NormalizeTranslation(meaning));
        expression.EnsureValid();
        if (Expressions.Any(e => e.Id != expression.Id && e.DialogueId == dialogueId && e.Quote == expression.Quote))
        {
            throw new InvalidDataException("This quote has already been adopted from the same line. Edit the existing expression.");
        }

        return this with { Expressions = Expressions.Where(e => e.Id != expression.Id).Append(expression).ToArray() };
    }

    /// <summary>Dismisses a generated candidate without changing the immutable AI cache.</summary>
    /// <param name="key">Generated text and its source identifier.</param>
    /// <returns>The notebook with a persistent dismissal.</returns>
    public Notebook DismissExpression(ExpressionCandidateKey key)
    {
        if (key.DialogueId == Guid.Empty || string.IsNullOrWhiteSpace(key.Text) || key.Text.Length > 4000)
        {
            throw new InvalidDataException("The expression candidate identifier is invalid.");
        }

        return this with { DismissedExpressions = DismissedExpressions.Append(key).Distinct().ToArray() };
    }

    /// <summary>Removes an adopted expression and dismisses its original quote as an AI candidate.</summary>
    /// <param name="id">Adopted expression identifier.</param>
    /// <returns>The notebook without the expression.</returns>
    public Notebook RemoveExpression(Guid id)
    {
        var expression = Expressions.FirstOrDefault(e => e.Id == id) ?? throw new KeyNotFoundException("The expression to delete was not found.");
        return (this with { Expressions = Expressions.Where(e => e.Id != id).ToArray() })
            .DismissExpression(new(expression.DialogueId, expression.Quote));
    }

    /// <summary>Removes a dialogue and records its ID so rebuilding does not restore it.</summary>
    /// <param name="dialogueId">The dialogue to remove.</param>
    /// <returns>A notebook without the dialogue, including its deletion record.</returns>
    /// <exception cref="KeyNotFoundException">The dialogue does not exist.</exception>
    public Notebook RemoveDialogue(Guid dialogueId)
    {
        if (!Dialogues.Any(d => d.Id == dialogueId))
        {
            throw new KeyNotFoundException($"Dialogue {dialogueId} not found.");
        }

        return this with
        {
            Dialogues = Dialogues.Where(d => d.Id != dialogueId).ToArray(),
            Sources = Sources.Select(source => source with { DialogueOrigins = source.DialogueOrigins
                .Where(pair => pair.Key != dialogueId).ToDictionary() }).Where(source =>
                    source.DialogueOrigins.Count > 0 || source.CardIds is { Count: > 0 }).ToArray(),
            DeletedDialogueIds = DeletedDialogueIds.Append(dialogueId).Distinct().ToArray(),
            ManualDialogueIds = ManualDialogueIds.Where(id => id != dialogueId).ToArray(),
        };
    }

    /// <summary>Replaces an existing dialogue after validating its domain invariants.</summary>
    /// <param name="dialogue">Edited dialogue with the same stable ID.</param>
    /// <returns>The notebook containing the edit.</returns>
    /// <exception cref="KeyNotFoundException">The dialogue does not exist.</exception>
    public Notebook UpdateDialogue(Dialogue dialogue)
    {
        _ = FindDialogue(dialogue.Id);
        dialogue.EnsureValid();
        return this with { Dialogues = Dialogues.Select(d => d.Id == dialogue.Id ? dialogue : d).ToArray() };
    }

    /// <summary>Links explicitly chosen translation cues without imposing automatic time-match thresholds.</summary>
    /// <param name="dialogueId">Dialogue to align.</param>
    /// <param name="translations">One or more cues chosen by the user.</param>
    /// <returns>The notebook with reviewed translation text and source links.</returns>
    public Notebook AlignDialogue(Guid dialogueId, IReadOnlyList<SubtitleCue> translations)
    {
        if (translations.Count == 0 || translations.Select(c => c.Sequence).Distinct().Count() != translations.Count)
        {
            throw new InvalidDataException("Choose one or more distinct translation cues.");
        }

        var current = FindDialogue(dialogueId);
        var ordered = translations.OrderBy(c => c.Start).ThenBy(c => c.End).ToArray();
        var edited = current.Edit(current.Start, current.End, current.OriginalText, string.Join(' ', ordered.Select(c => c.Text))) with
        {
            TranslationCueSequences = ordered.Select(c => c.Sequence).ToArray(),
            Analysis = null,
        };
        return UpdateDialogue(edited);
    }

    /// <summary>Splits one dialogue at an explicit time; both new lines require review and fresh derived data.</summary>
    /// <param name="dialogueId">Saved dialogue to split.</param>
    /// <param name="splitTime">User-confirmed time strictly inside the original interval, in whole milliseconds.</param>
    /// <param name="firstText">Original text for the first half.</param>
    /// <param name="secondText">Original text for the second half.</param>
    /// <param name="firstTranslation">Optional manually allocated translation for the first half.</param>
    /// <param name="secondTranslation">Optional manually allocated translation for the second half.</param>
    /// <returns>The notebook with two new stable IDs and the old ID excluded from rebuilds.</returns>
    public Notebook SplitDialogue(
        Guid dialogueId, TimeSpan splitTime, string firstText, string secondText, string? firstTranslation, string? secondTranslation)
    {
        var current = FindDialogue(dialogueId);
        if (splitTime <= current.Start || splitTime >= current.End)
        {
            throw new InvalidDataException("Split time must be strictly inside the selected dialogue.");
        }

        var first = new Dialogue(Guid.NewGuid(), current.Start, splitTime, firstText.Trim(), NormalizeTranslation(firstTranslation))
        {
            AlignmentStatus = AlignmentStatus.NeedsReview,
            SourceCueSequences = current.SourceCueSequences,
        };
        var second = new Dialogue(Guid.NewGuid(), splitTime, current.End, secondText.Trim(), NormalizeTranslation(secondTranslation))
        {
            AlignmentStatus = AlignmentStatus.NeedsReview,
            SourceCueSequences = current.SourceCueSequences,
        };
        first.EnsureValid();
        second.EnsureValid();
        return ReplaceWithManual([dialogueId], [first, second]);
    }

    /// <summary>Merges a dialogue with its actual next neighbour, preserving source links and requiring review.</summary>
    /// <param name="dialogueId">First of the two consecutive dialogues.</param>
    /// <returns>The notebook with a new merged ID and both original IDs excluded from rebuilds.</returns>
    public Notebook MergeWithNext(Guid dialogueId)
    {
        var current = FindDialogue(dialogueId);
        var index = Dialogues.ToList().FindIndex(d => d.Id == dialogueId);
        if (index + 1 >= Dialogues.Count)
        {
            throw new InvalidDataException("There is no following dialogue to merge.");
        }

        var next = Dialogues[index + 1];
        if (Sources.FirstOrDefault(source => source.DialogueOrigins.ContainsKey(current.Id))?.Id !=
            Sources.FirstOrDefault(source => source.DialogueOrigins.ContainsKey(next.Id))?.Id)
            throw new InvalidDataException("Dialogue lines from different sources cannot be merged.");
        var translations = new[] { current.Translation, next.Translation }.OfType<string>().Distinct().ToArray();
        var merged = new Dialogue(
            Guid.NewGuid(), current.Start < next.Start ? current.Start : next.Start, current.End > next.End ? current.End : next.End,
            $"{current.OriginalText} {next.OriginalText}", translations.Length == 0 ? null : string.Join(' ', translations))
        {
            AlignmentStatus = AlignmentStatus.NeedsReview,
            SourceCueSequences = current.SourceCueSequences.Concat(next.SourceCueSequences).Distinct().ToArray(),
            TranslationCueSequences = current.TranslationCueSequences.Concat(next.TranslationCueSequences).Distinct().ToArray(),
        };
        merged.EnsureValid();
        return ReplaceWithManual([current.Id, next.Id], [merged]);
    }

    /// <summary>Applies reviewed edits, deletions and manually created lines to newly aligned source cues.</summary>
    /// <param name="aligned">New automatic or imported alignment.</param>
    /// <returns>Edited dialogues in timeline order, without obsolete derived data.</returns>
    public Dialogue[] ApplyEditsTo(IReadOnlyList<Dialogue> aligned)
    {
        var excluded = DeletedDialogueIds.Concat(ManualDialogueIds).ToHashSet();
        var manual = ManualDialogueIds.ToHashSet();
        return Dialogue.PreserveReviewed(aligned, Dialogues)
            .Where(d => !excluded.Contains(d.Id))
            .Concat(Dialogues.Where(d => manual.Contains(d.Id)).Select(d => d.WithoutDerivedData()))
            .OrderBy(d => d.Start).ThenBy(d => d.End).ToArray();
    }

    private Dialogue FindDialogue(Guid id) =>
        Dialogues.FirstOrDefault(d => d.Id == id) ?? throw new KeyNotFoundException($"Dialogue {id} not found.");

    private Notebook ReplaceWithManual(Guid[] removedIds, Dialogue[] added)
    {
        var first = Dialogues.ToList().FindIndex(d => d.Id == removedIds[0]);
        var remaining = Dialogues.Where(d => !removedIds.Contains(d.Id)).ToList();
        remaining.InsertRange(first, added);
        return this with
        {
            Dialogues = remaining,
            Sources = Sources.Select(source =>
            {
                var origins = source.DialogueOrigins.Where(pair => removedIds.Contains(pair.Key))
                    .SelectMany(pair => pair.Value).Distinct().ToArray();
                if (origins.Length == 0)
                    return source;
                var links = source.DialogueOrigins.Where(pair => !removedIds.Contains(pair.Key)).ToDictionary();
                foreach (var dialogue in added)
                    links.Add(dialogue.Id, origins);
                return source with { DialogueOrigins = links };
            }).ToArray(),
            DeletedDialogueIds = DeletedDialogueIds.Concat(removedIds).Distinct().ToArray(),
            ManualDialogueIds = ManualDialogueIds.Except(removedIds).Concat(added.Select(d => d.Id)).ToArray(),
        };
    }

    private static string? NormalizeTranslation(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
