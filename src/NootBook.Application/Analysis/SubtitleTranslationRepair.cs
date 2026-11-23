using System.Text.Json;
using NootBook.Domain.Dialogues;
using NootBook.Domain.Notebooks;
using NootBook.Domain.Subtitles;

namespace NootBook.Application.Analysis;

/// <summary>Prepares and validates a preview without committing notebook changes.</summary>
public static class SubtitleTranslationRepair
{
    private const int BatchLimit = 12;
    private static readonly TimeSpan SearchMargin = TimeSpan.FromMilliseconds(1500);

    /// <summary>Whether the line can be repaired, including original-only subtitles when supplementation is enabled.</summary>
    public static bool CanRepair(Dialogue dialogue, bool allowSupplement) =>
        dialogue.RequiresReview || (allowSupplement && dialogue.AlignmentStatus == AlignmentStatus.SourceOnly &&
            string.IsNullOrWhiteSpace(dialogue.Translation));

    /// <summary>Reviews only unresolved lines. Each accepted result changes translation data only.</summary>
    public static async Task<SubtitleTranslationPreview> PreviewAsync(Notebook notebook, IReadOnlyList<SubtitleCue> cues,
        ISubtitleTranslationProvider provider, bool allowSupplement, int? maxPromptTokens,
        IProgress<int>? progress, CancellationToken cancellationToken, IReadOnlySet<Guid>? selectedLines = null,
        bool directTranslation = false)
    {
        allowSupplement |= directTranslation;
        var lines = notebook.Dialogues.Select((dialogue, index) => (dialogue, index))
            .Where(item => CanRepair(item.dialogue, allowSupplement) && (selectedLines is null || selectedLines.Contains(item.dialogue.Id)))
            .Select(item => CreateLine(notebook.Dialogues, directTranslation ? [] : cues, item.dialogue, item.index))
            .ToArray();
        var updates = new List<SubtitleTranslationChange>();
        var suggestions = new List<SubtitleTranslationSuggestion>();
        var processed = 0;
        foreach (var window in CreateBatches(notebook, lines, allowSupplement, maxPromptTokens))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var batch = directTranslation ? window with { DirectTranslation = true } : window;
            var fixes = await RepairWithRetryAsync(provider, batch, cancellationToken);
            if (directTranslation)
                AddValidatedChanges(notebook, batch, fixes, updates, suggestions);
            else
                await ReviewBatchAsync(batch, fixes);

            processed += batch.Lines.Count;
            progress?.Report(processed);
        }

        return new SubtitleTranslationPreview(lines.Length,
            directTranslation ? updates : ExcludeOverlappingRealignments(notebook, updates, cues), suggestions);

        async Task ReviewBatchAsync(SubtitleTranslationBatch batch, IReadOnlyList<SubtitleTranslationFix> fixes)
        {
            var proposedChanges = new List<SubtitleTranslationChange>();
            var proposedSuggestions = new List<SubtitleTranslationSuggestion>();
            AddValidatedChanges(notebook, batch, fixes, proposedChanges, proposedSuggestions);
            var eligible = proposedChanges.Select(change => change.Line)
                .Concat(proposedSuggestions.Select(suggestion => suggestion.Line)).ToHashSet();
            var verified = await VerifyAsync(batch, fixes.Where(fix => eligible.Contains(fix.Line)).ToArray(),
                provider, maxPromptTokens, cancellationToken);
            updates.AddRange(proposedChanges.Where(change => verified.Contains(change.Line)));
            suggestions.AddRange(proposedSuggestions.Where(suggestion => verified.Contains(suggestion.Line)));
            if (batch.AllowSupplement)
            {
                var rejected = proposedChanges.Where(change => !verified.Contains(change.Line))
                    .Select(change => change.Line).ToHashSet();
                if (rejected.Count > 0)
                    updates.AddRange(await RetryWithoutCandidatesAsync(notebook, batch, rejected, provider, maxPromptTokens, cancellationToken));
            }
        }
    }

    private static async Task<IReadOnlyList<SubtitleTranslationChange>> RetryWithoutCandidatesAsync(Notebook notebook,
        SubtitleTranslationBatch batch, HashSet<int> rejected, ISubtitleTranslationProvider provider, int? maxPromptTokens,
        CancellationToken cancellationToken)
    {
        var retry = batch with
        {
            Lines = batch.Lines.Where(line => rejected.Contains(line.Line)).Select(line => line with { Candidates = [] }).ToArray(),
        };
        var fixes = await RepairWithRetryAsync(provider, retry, cancellationToken);
        var changes = new List<SubtitleTranslationChange>();
        AddValidatedChanges(notebook, retry, fixes, changes, []);
        var valid = changes.Select(change => change.Line).ToHashSet();
        var verified = await VerifyAsync(retry, fixes.Where(fix => valid.Contains(fix.Line)).ToArray(),
            provider, maxPromptTokens, cancellationToken);
        return changes.Where(change => verified.Contains(change.Line)).ToArray();
    }

    private static async Task<HashSet<int>> VerifyAsync(SubtitleTranslationBatch batch, SubtitleTranslationFix[] proposals,
        ISubtitleTranslationProvider provider, int? maxPromptTokens, CancellationToken cancellationToken)
    {
        var approved = new HashSet<int>();
        var proposalsByLine = proposals.ToDictionary(fix => fix.Line);
        var lines = batch.Lines.Where(line => proposalsByLine.ContainsKey(line.Line))
            .Select(line => line with { Candidates = [] }).ToArray();
        var limit = maxPromptTokens ?? 12_000;
        var window = new List<SubtitleTranslationLine>();
        var tokens = 1200;
        foreach (var line in lines)
        {
            var estimate = (JsonSerializer.SerializeToUtf8Bytes(line).Length +
                JsonSerializer.SerializeToUtf8Bytes(proposalsByLine[line.Line]).Length + 2) / 3;
            if (estimate + 1200 > limit)
                continue;
            if (tokens + estimate > limit)
            {
                await VerifyWindowAsync();
                window.Clear();
                tokens = 1200;
            }
            window.Add(line);
            tokens += estimate;
        }

        if (window.Count > 0)
            await VerifyWindowAsync();
        return approved;

        async Task VerifyWindowAsync()
        {
            var submitted = window.ToDictionary(line => line.Line, line => proposalsByLine[line.Line]);
            var review = batch with { Lines = window.ToArray(), Verify = submitted.Values.ToArray() };
            var returned = await RepairWithRetryAsync(provider, review, cancellationToken);
            foreach (var result in returned)
            {
                // Returning a line approves it. Models often reformat the copied text slightly, which must not
                // silently turn an approval into a rejection; the original proposal is what gets applied.
                if (result is not null && submitted.TryGetValue(result.Line, out var proposal) &&
                    result.Kind == proposal.Kind && Normalize(result.Translation ?? "") == Normalize(proposal.Translation))
                    approved.Add(result.Line);
            }
        }
    }

    private static SubtitleTranslationLine CreateLine(IReadOnlyList<Dialogue> dialogues, IReadOnlyList<SubtitleCue> cues,
        Dialogue dialogue, int index)
    {
        var first = Math.Max(0, index - 2);
        var context = Enumerable.Range(first, Math.Min(dialogues.Count, index + 3) - first)
            .Where(position => position != index)
            .Select(position => $"[{position + 1}] {dialogues[position].OriginalText}").ToArray();
        var candidates = cues
            .Where(cue => dialogue.TranslationCueSequences.Contains(cue.Sequence) ||
                (cue.Start <= dialogue.End + SearchMargin && cue.End >= dialogue.Start - SearchMargin))
            .OrderByDescending(cue => dialogue.TranslationCueSequences.Contains(cue.Sequence))
            .ThenByDescending(cue => dialogue.Range.OverlapWith(cue.Range))
            .ThenBy(cue => (cue.Range.Center - dialogue.Range.Center).Duration())
            .Take(10)
            .OrderBy(cue => cue.Start)
            .ThenBy(cue => cue.End)
            .Select(cue => new SubtitleTranslationCue(cue.Sequence, cue.Text)).ToArray();
        return new(index + 1, dialogue.OriginalText, context, candidates);
    }

    private static IEnumerable<SubtitleTranslationBatch> CreateBatches(Notebook notebook, SubtitleTranslationLine[] lines,
        bool allowSupplement, int? maxPromptTokens)
    {
        var limit = maxPromptTokens ?? 12_000;
        var batch = new List<SubtitleTranslationLine>(BatchLimit);
        var tokens = 1200;
        foreach (var line in lines)
        {
            var lineTokens = (JsonSerializer.SerializeToUtf8Bytes(line).Length + 2) / 3;
            if (lineTokens + 1200 > limit)
                continue;
            if (batch.Count == BatchLimit || tokens + lineTokens > limit)
            {
                yield return new(notebook.SourceLanguage, notebook.TargetLanguage, allowSupplement, batch.ToArray());
                batch.Clear();
                tokens = 1200;
            }

            batch.Add(line);
            tokens += lineTokens;
        }

        if (batch.Count > 0)
            yield return new(notebook.SourceLanguage, notebook.TargetLanguage, allowSupplement, batch.ToArray());
    }

    private static void AddValidatedChanges(Notebook notebook, SubtitleTranslationBatch batch,
        IReadOnlyList<SubtitleTranslationFix> fixes, List<SubtitleTranslationChange> changes,
        List<SubtitleTranslationSuggestion> suggestions)
    {
        var linesByNumber = batch.Lines.ToDictionary(line => line.Line);
        var seen = new HashSet<int>();
        foreach (var fix in fixes)
        {
            if (fix is null || !linesByNumber.TryGetValue(fix.Line, out var line) || !seen.Add(fix.Line))
                continue; // Ignore stray or repeated lines instead of discarding the whole batch.

            if (string.IsNullOrWhiteSpace(fix.Translation) || fix.Translation.Length > 64_000 || fix.CueSequences is null)
                continue;
            var sequences = fix.CueSequences.ToHashSet();
            var referenced = line.Candidates.Where(cue => sequences.Contains(cue.Sequence)).ToArray();
            if (sequences.Count != fix.CueSequences.Length || !referenced.Select(cue => cue.Sequence).SequenceEqual(fix.CueSequences))
                continue;

            var text = fix.Translation.Trim();
            if (fix.Kind == "uncertain" && referenced.Length > 0 && IsExistingText(text, referenced))
                suggestions.Add(new(fix.Line, text));
            var status = fix.Kind switch
            {
                "realigned" when referenced.Length > 0 && IsExistingText(text, referenced) => AlignmentStatus.AiAligned,
                "supplemented" when batch.AllowSupplement => AlignmentStatus.AiSupplemented,
                _ => (AlignmentStatus?)null,
            };
            if (status is null)
                continue;

            var current = notebook.Dialogues[fix.Line - 1];
            var updated = current with
            {
                Translation = text,
                AlignmentStatus = status.Value,
                TranslationCueSequences = fix.CueSequences,
                Analysis = current.Translation == text ? current.Analysis : null,
            };
            updated.EnsureValid();
            changes.Add(new(fix.Line, current, updated));
        }
    }

    private static bool IsExistingText(string text, SubtitleTranslationCue[] referenced)
    {
        var fragment = WithoutWhitespace(text);
        // A new segment may trim a shared cue. It must still come verbatim from the cited range.
        var source = WithoutWhitespace(string.Join(' ', referenced.Select(cue => cue.Text)));
        return fragment.Length > 0 && source.Contains(fragment, StringComparison.Ordinal);
    }

    private static SubtitleTranslationChange[] ExcludeOverlappingRealignments(Notebook notebook, List<SubtitleTranslationChange> changes,
        IReadOnlyList<SubtitleCue> cues)
    {
        var cueText = cues.ToLookup(cue => cue.Sequence, cue => WithoutWhitespace(cue.Text));
        var byCue = changes.Select(change => (change.Line, Dialogue: change.After))
            .Concat(notebook.Dialogues.Select((dialogue, index) => (Line: index + 1, Dialogue: dialogue)))
            .Where(item => item.Dialogue.AlignmentStatus == AlignmentStatus.AiAligned &&
                item.Dialogue.Translation is { Length: > 0 } && item.Dialogue.TranslationCueSequences.All(cueText.Contains))
            .SelectMany(item => FindSpans(item.Line, item.Dialogue))
            .ToLookup(item => item.Sequence);
        var overlaps = new HashSet<int>();
        foreach (var cue in byCue)
        {
            var fragments = cue.ToArray();
            for (var left = 0; left < fragments.Length; left++)
            {
                for (var right = left + 1; right < fragments.Length; right++)
                {
                    var first = fragments[left];
                    var second = fragments[right];
                    if (first.Start < second.End && second.Start < first.End)
                    {
                        overlaps.Add(first.Line);
                        overlaps.Add(second.Line);
                    }
                }
            }
        }
        return changes.Where(change => !overlaps.Contains(change.Line)).ToArray();

        IEnumerable<(int Sequence, int Line, int Start, int End)> FindSpans(int line, Dialogue dialogue)
        {
            var pieces = dialogue.TranslationCueSequences.Select(sequence => (Sequence: sequence, Text: cueText[sequence].First())).ToArray();
            var fragment = WithoutWhitespace(dialogue.Translation!);
            var start = string.Concat(pieces.Select(piece => piece.Text)).IndexOf(fragment, StringComparison.Ordinal);
            if (start < 0)
                yield break;
            var end = start + fragment.Length;
            var offset = 0;
            foreach (var (sequence, text) in pieces)
            {
                var localStart = Math.Max(0, start - offset);
                var localEnd = Math.Min(text.Length, end - offset);
                if (localStart < localEnd)
                    yield return (sequence, line, localStart, localEnd);
                offset += text.Length;
            }
        }
    }

    private static string WithoutWhitespace(string value) => string.Concat(value.Where(character => !char.IsWhiteSpace(character)));

    // Ignores spacing and punctuation differences between a proposal and its echoed approval.
    private static string Normalize(string value) => string.Concat(value.Where(char.IsLetterOrDigit));

    // One invalid response is retried once before the preview fails.
    private static async Task<IReadOnlyList<SubtitleTranslationFix>> RepairWithRetryAsync(ISubtitleTranslationProvider provider,
        SubtitleTranslationBatch batch, CancellationToken cancellationToken)
    {
        try
        {
            return await provider.RepairAsync(batch, cancellationToken);
        }
        catch (InvalidDataException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return await provider.RepairAsync(batch, cancellationToken);
        }
    }
}

/// <summary>A reviewable set of proposed changes and its original scope.</summary>
public sealed record SubtitleTranslationPreview(int Requested, IReadOnlyList<SubtitleTranslationChange> Changes,
    IReadOnlyList<SubtitleTranslationSuggestion> Suggestions);

/// <summary>A proposed replacement for one original subtitle line.</summary>
public sealed record SubtitleTranslationChange(int Line, Dialogue Before, Dialogue After);

/// <summary>An uncertain candidate shown in the preview without changing the notebook.</summary>
public sealed record SubtitleTranslationSuggestion(int Line, string Translation);
