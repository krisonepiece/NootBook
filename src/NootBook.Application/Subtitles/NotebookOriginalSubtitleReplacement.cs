using NootBook.Application.Analysis;
using NootBook.Domain.Dialogues;
using NootBook.Domain.Notebooks;
using NootBook.Domain.Subtitles;

namespace NootBook.Application.Subtitles;

/// <summary>Compares and applies an original subtitle replacement without rebuilding the notebook from scratch.</summary>
public static class NotebookOriginalSubtitleReplacement
{
    /// <summary>Prepares a revision-bound replacement for the standalone notebook or the selected source.</summary>
    public static OriginalSubtitleReplacementPreview Preview(Notebook notebook, IReadOnlyList<SubtitleCue> original,
        Guid? sourceId = null, CancellationToken cancellationToken = default)
    {
        var source = ResolveSource(notebook, sourceId);
        var prior = notebook.Dialogues.Where(line => source?.DialogueOrigins.ContainsKey(line.Id) ?? true).ToArray();
        var cues = original.OrderBy(cue => cue.Start).ThenBy(cue => cue.End)
            .DistinctBy(cue => (cue.Start, cue.End, cue.Text))
            .Select((cue, index) => cue with { Sequence = index + 1 }).ToArray();
        var storedCues = source?.ReplacementOriginalCues ?? notebook.ReplacementOriginalCues;
        if (cues.Length > 0 && storedCues.SequenceEqual(cues))
            return new(notebook.NotebookId, notebook.Revision, source?.Id,
                prior.Select(line => new OriginalSubtitleReplacementChange(line, line, false)).ToArray(), 0, cues);

        var incoming = SubtitleAligner.Align(cues, null, cancellationToken).ToArray();
        Dialogue.EnsureValid(incoming);

        var oldByText = prior.GroupBy(line => NormalizeText(line.OriginalText), StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.OrderBy(line => line.Range.Center).ToArray(), StringComparer.Ordinal);
        var candidates = incoming.Select(line =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return oldByText.TryGetValue(NormalizeText(line.OriginalText), out var choices)
                ? TimelineMatches(line, choices) : [];
        }).ToArray();
        var uses = candidates.SelectMany(lines => lines).CountBy(line => line.Id).ToDictionary();
        var manual = notebook.ManualDialogueIds.ToHashSet();
        var changes = new List<OriginalSubtitleReplacementChange>();
        var replaced = new HashSet<Guid>();
        for (var index = 0; index < incoming.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var line = incoming[index];
            if (candidates[index] is [var previous] && uses[previous.Id] == 1)
            {
                replaced.Add(previous.Id);
                changes.Add(new(previous, KeepIdentity(previous, line, IsHumanEdited(previous, manual, notebook)), false));
            }
            else
            {
                changes.Add(new(null, line with { Id = Guid.NewGuid() }, false));
            }
        }

        foreach (var previous in prior.Where(line => !replaced.Contains(line.Id)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var preserve = IsHumanEdited(previous, manual, notebook);
            changes.Add(new(previous, preserve ? previous with { SourceCueSequences = [] } : null, preserve));
        }
        var ordered = changes.OrderBy(change => (change.After ?? change.Before!).Start)
            .ThenBy(change => (change.After ?? change.Before!).End).ToArray();
        var result = ReplaceTimeline(notebook, source, ordered);
        var oldPositions = Positions(notebook.Dialogues);
        var newPositions = Positions(result);
        var affected = notebook.PinCards.Where(card => SourceChanged(card.SourceIds, oldPositions, newPositions, notebook.Dialogues, result))
            .Select(card => card.Id);
        var affectedExpressions = notebook.Expressions.Where(expression => !newPositions.ContainsKey(expression.DialogueId) &&
            oldPositions.ContainsKey(expression.DialogueId)).Select(expression => expression.Id);
        return new(notebook.NotebookId, notebook.Revision, source?.Id, ordered, affected.Concat(affectedExpressions).Distinct().Count(), cues);
    }

    /// <summary>Applies the preview only to its original snapshot and preserves saved learning material.</summary>
    public static Notebook Apply(Notebook notebook, OriginalSubtitleReplacementPreview preview)
    {
        if (notebook.NotebookId != preview.NotebookId || notebook.Revision != preview.Revision)
            throw new IOException("The notebook changed after the original subtitle preview.");
        var source = ResolveSource(notebook, preview.SourceId);
        if ((source?.ReplacementOriginalCues ?? notebook.ReplacementOriginalCues).SequenceEqual(preview.Cues))
            return notebook;
        var result = ReplaceTimeline(notebook, source, preview.Changes);
        Dialogue.EnsureValid(result);
        var oldPositions = Positions(notebook.Dialogues);
        var newPositions = Positions(result);
        var cards = notebook.PinCards.Select(card =>
        {
            if (card.Audio is not null || card.SourceIds is not [var sourceDialogueId] ||
                !oldPositions.TryGetValue(sourceDialogueId, out var index) || notebook.Dialogues[index].Audio is not { } oldAudio ||
                card.SourceFingerprint != LearningCardSources.Fingerprint([notebook.Dialogues[index]]) ||
                !SourceChanged(card.SourceIds, oldPositions, newPositions, notebook.Dialogues, result))
                return card;

            var retained = card with { Audio = oldAudio };
            try
            {
                retained.EnsureValid();
                return retained;
            }
            catch (InvalidDataException)
            {
                return card;
            }
        }).ToArray();

        if (source is not null)
        {
            var origins = preview.Changes.Where(change => change.After is not null).ToDictionary(change => change.After!.Id,
                change => change.Before is { } prior ? source.DialogueOrigins[prior.Id] : [change.After!.Id]);
            var updatedSource = source with { DialogueOrigins = origins, ReplacementOriginalCues = preview.Cues };
            return notebook with
            {
                Dialogues = result, PinCards = cards,
                Sources = notebook.Sources.Select(item => item.Id == source.Id ? updatedSource : item).ToArray(),
            };
        }
        return notebook with { Dialogues = result, PinCards = cards, ReplacementOriginalCues = preview.Cues };
    }

    private static NotebookSource? ResolveSource(Notebook notebook, Guid? sourceId)
    {
        if (sourceId is { } id && id != Guid.Empty)
            return notebook.Sources.FirstOrDefault(source => source.Id == id)
                ?? throw new ArgumentException("The selected subtitle source was not found.", nameof(sourceId));
        if (notebook.Sources.Count > 1)
            throw new ArgumentException("Select the source whose original subtitle track is being replaced.", nameof(sourceId));
        return notebook.Sources.FirstOrDefault();
    }

    private static Dialogue[] ReplaceTimeline(Notebook notebook, NotebookSource? source,
        IReadOnlyList<OriginalSubtitleReplacementChange> changes)
    {
        var replacement = changes.Select(change => change.After).OfType<Dialogue>().ToArray();
        if (source is null)
            return replacement;
        var first = notebook.Dialogues.TakeWhile(line => !source.DialogueOrigins.ContainsKey(line.Id)).Count();
        return [..notebook.Dialogues.Take(first), ..replacement,
            ..notebook.Dialogues.Skip(first).Where(line => !source.DialogueOrigins.ContainsKey(line.Id))];
    }

    private static bool IsHumanEdited(Dialogue line, HashSet<Guid> manual, Notebook notebook) =>
        line.AlignmentStatus == AlignmentStatus.Reviewed || manual.Contains(line.Id) || notebook.FinalExplanations.ContainsKey(line.Id);

    private static Dialogue KeepIdentity(Dialogue previous, Dialogue incoming, bool humanEdited)
    {
        if (humanEdited)
            return previous with { SourceCueSequences = incoming.SourceCueSequences };
        var rangeUnchanged = previous.Start == incoming.Start && previous.End == incoming.End;
        return previous with
        {
            Start = incoming.Start,
            End = incoming.End,
            OriginalText = incoming.OriginalText,
            SourceCueSequences = incoming.SourceCueSequences,
            Audio = rangeUnchanged ? previous.Audio : null,
            Analysis = rangeUnchanged && previous.OriginalText == incoming.OriginalText ? previous.Analysis : null,
        };
    }

    private static Dialogue[] TimelineMatches(Dialogue incoming, Dialogue[] candidates)
    {
        var minimumCenter = incoming.Range.Center - SubtitleAligner.MaxCenterDistance;
        var maximumCenter = incoming.Range.Center + SubtitleAligner.MaxCenterDistance;
        var low = 0;
        var high = candidates.Length;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (candidates[middle].Range.Center < minimumCenter)
                low = middle + 1;
            else
                high = middle;
        }
        return candidates.Skip(low).TakeWhile(line => line.Range.Center <= maximumCenter).Where(line =>
        {
            var overlap = line.Range.OverlapWith(incoming.Range);
            var shorter = Math.Min(line.Range.Duration.Ticks, incoming.Range.Duration.Ticks);
            return overlap.Ticks >= shorter * SubtitleAligner.MinOverlapRatio;
        }).ToArray();
    }

    private static string NormalizeText(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Normalize();

    private static Dictionary<Guid, int> Positions(IReadOnlyList<Dialogue> lines) =>
        lines.Select((line, index) => (line.Id, index)).ToDictionary(entry => entry.Id, entry => entry.index);

    private static bool SourceChanged(IReadOnlyList<Guid> ids, IReadOnlyDictionary<Guid, int> oldPositions,
        IReadOnlyDictionary<Guid, int> newPositions, IReadOnlyList<Dialogue> oldTimeline, IReadOnlyList<Dialogue> newTimeline)
    {
        if (ids.Count == 0 || !oldPositions.TryGetValue(ids[0], out var oldStart) ||
            ids.Count > oldTimeline.Count - oldStart ||
            !oldTimeline.Skip(oldStart).Take(ids.Count).Select(line => line.Id).SequenceEqual(ids))
            return false;
        if (!newPositions.TryGetValue(ids[0], out var newStart) || ids.Count > newTimeline.Count - newStart)
            return true;
        return Enumerable.Range(0, ids.Count).Any(offset =>
        {
            var prior = oldTimeline[oldStart + offset];
            var current = newTimeline[newStart + offset];
            return current.Id != prior.Id || current.Start != prior.Start || current.End != prior.End ||
                current.OriginalText != prior.OriginalText || current.Translation != prior.Translation;
        });
    }
}

/// <summary>A before and after row in a subtitle replacement preview.</summary>
/// <param name="Before">Existing line, when applicable.</param>
/// <param name="After">Resulting line, when applicable.</param>
/// <param name="PreservedManualEdit">Whether a manual line was retained despite the absence of a confident match.</param>
public sealed record OriginalSubtitleReplacementChange(Dialogue? Before, Dialogue? After, bool PreservedManualEdit);

/// <summary>A revision-bound snapshot of an original subtitle replacement.</summary>
public sealed class OriginalSubtitleReplacementPreview
{
    internal OriginalSubtitleReplacementPreview(Guid notebookId, long revision, Guid? sourceId,
        OriginalSubtitleReplacementChange[] changes, int affectedCardCount, SubtitleCue[] cues)
    {
        NotebookId = notebookId;
        Revision = revision;
        SourceId = sourceId;
        Changes = Array.AsReadOnly(changes);
        AffectedCardCount = affectedCardCount;
        Cues = Array.AsReadOnly(cues);
    }

    /// <summary>Notebook whose subtitles were previewed.</summary>
    public Guid NotebookId { get; }
    /// <summary>Committed revision against which the preview was calculated.</summary>
    public long Revision { get; }
    /// <summary>Selected source, if the notebook tabulates individual sources.</summary>
    public Guid? SourceId { get; }
    /// <summary>Rows describing retained, added, and displaced lines.</summary>
    public IReadOnlyList<OriginalSubtitleReplacementChange> Changes { get; }
    /// <summary>Number of saved cards whose current original source needs checking.</summary>
    public int AffectedCardCount { get; }
    /// <summary>Number of retained dialogue identities, including manual edits.</summary>
    public int RetainedCount => Changes.Count(change => change is { Before: not null, After: not null });
    /// <summary>Number of added lines.</summary>
    public int AddedCount => Changes.Count(change => change.Before is null);
    /// <summary>Number of displaced lines.</summary>
    public int RemovedCount => Changes.Count(change => change.After is null);
    /// <summary>Committed original cues after the replacement, prior to manual edits.</summary>
    public IReadOnlyList<SubtitleCue> Cues { get; }
}
