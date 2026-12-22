using System.Text;
using NootBook.Application.Subtitles;
using NootBook.Desktop.Services;
using NootBook.Domain.Dialogues;
using NootBook.Domain.Notebooks;
using NootBook.Domain.Subtitles;
using NootBook.Infrastructure.Subtitles;

namespace NootBook.Desktop.ViewModels;

public partial class NotebookViewModel
{
    private const int MaxSubtitleImportBytes = 16 * 1024 * 1024;

    /// <summary>Whether any source timeline can receive an imported translation.</summary>
    public bool CanImportTranslationFile => HasDialogues;

    internal IReadOnlyList<NotebookEditorSource> EditorSources => notebook.Sources.Count == 0
        ? [new(Guid.Empty, notebook.Title, HasDialogues, HasDialogues)]
        : notebook.Sources.Select(source => new NotebookEditorSource(source.Id, source.Title, true,
            source.DialogueOrigins.Count > 0)).ToArray();

    /// <summary>Whether the notebook contains translated dialogue.</summary>
    public bool HasTranslation => notebook.Dialogues.Any(dialogue => !string.IsNullOrWhiteSpace(dialogue.Translation));

    internal async Task<NotebookEditorMaterials> LoadEditorMaterialsAsync(CancellationToken cancellationToken = default)
        => await LoadEditorMaterialsAsync(null, cancellationToken);

    internal async Task<NotebookEditorMaterials> LoadEditorMaterialsAsync(Guid? sourceId, CancellationToken cancellationToken)
    {
        var source = sourceId is null && notebook.Sources.Count > 1 ? notebook.Sources[0] : ResolveEditorSource(notebook, sourceId);
        var request = source is null ? (await workStore.LoadAsync(Directory, cancellationToken))?.Request : null;
        var link = OperatingSystem.IsWindows() ? LocalVideoLinks.Find(notebook.NotebookId, source?.Id ?? Guid.Empty) : null;
        var position = link is null || learning is null ? null :
            await learning.LoadVideoPositionAsync(notebook.NotebookId, link.SourceId, link.Sha256, cancellationToken);
        return new(link?.Path ?? request?.MediaPath, source?.OriginalSubtitleFileName ??
            (source is null ? notebook.OriginalSubtitleFileName ?? request?.Source.Path : null),
            source?.TranslationSubtitleFileName ?? (notebook.Sources.Count <= 1 ? notebook.ImportedTranslationFileName ?? request?.Target?.Path : null),
            notebook.Dialogues.Any(dialogue => (source is null || source.DialogueOrigins.ContainsKey(dialogue.Id)) &&
                !string.IsNullOrWhiteSpace(dialogue.Translation)), position);
    }

    private static NotebookSource? ResolveEditorSource(Notebook snapshot, Guid? sourceId)
    {
        if (sourceId is null || sourceId == Guid.Empty)
            return snapshot.Sources.Count <= 1 ? snapshot.Sources.SingleOrDefault() : throw new UiException("UiNotebookSingleSourceTranslation");
        return snapshot.Sources.FirstOrDefault(source => source.Id == sourceId) ?? throw new UiException("UiNotebookChanged");
    }

    private IEnumerable<SubtitleCue> TranslationCuesFor(NotebookSource? source)
    {
        var root = notebook.Sources.Count <= 1 ? (subtitleSources?.Translations ?? []).Concat(notebook.ImportedTranslationCues) : [];
        return source is null ? root : root.Concat(source.ImportedTranslationCues);
    }

    private void EnsureSubtitleImportReady()
    {
        if (IsBusy)
            throw new UiException("UiNotebookBusy");
        if (HasUnsavedChanges() || Expressions.HasUnsavedChanges || Expressions.IsBusy)
            throw new UiException("UiSubtitleRepairUnsaved");
    }

    private static async Task<IReadOnlyList<SubtitleCue>> ReadSubtitleFileAsync(string path, CancellationToken token)
    {
        await using var file = File.OpenRead(path);
        if (file.Length is 0 or > MaxSubtitleImportBytes)
            throw new InvalidDataException("The subtitle file must contain UTF-8 text and be at most 16 MiB.");
        var data = new byte[checked((int)file.Length)];
        await file.ReadExactlyAsync(data, token);
        var content = new UTF8Encoding(false, true).GetString(data);
        return new SrtSubtitleParser().Parse(content);
    }

    internal async Task<TranslationImportDraft> PreviewTranslationImportAsync(
        string path, int offsetMilliseconds, bool fillOnly, CancellationToken token = default, Guid? sourceId = null)
    {
        EnsureSubtitleImportReady();
        if (!CanImportTranslationFile)
            throw new UiException("UiSubtitleRepairNeedsSource");

        var snapshot = notebook;
        var source = ResolveEditorSource(snapshot, sourceId);
        var knownCues = TranslationCuesFor(source).ToArray();
        var originals = source is null ? snapshot.Dialogues :
            snapshot.Dialogues.Where(dialogue => source.DialogueOrigins.ContainsKey(dialogue.Id)).ToArray();
        if (originals.Count == 0)
            throw new UiException("UiSubtitleRepairNeedsSource");
        return await Task.Run(async () =>
        {
            var incoming = await ReadSubtitleFileAsync(path, token);
            return CreateTranslationImportDraft(snapshot, originals, source, knownCues, incoming, path, offsetMilliseconds, fillOnly, token);
        }, token);
    }

    private static TranslationImportDraft CreateTranslationImportDraft(Notebook snapshot, IReadOnlyList<Dialogue> sourceDialogues,
        NotebookSource? selectedSource, IReadOnlyList<SubtitleCue> knownCues,
        IReadOnlyList<SubtitleCue> incoming, string path, int offsetMilliseconds, bool fillOnly, CancellationToken token)
    {
        var storedCues = selectedSource?.ImportedTranslationCues ?? snapshot.ImportedTranslationCues;
        var previousLinks = snapshot.Dialogues.SelectMany(dialogue => dialogue.TranslationCueSequences);
        var lastSequence = knownCues.Select(cue => cue.Sequence).Concat(previousLinks)
            .Concat(snapshot.Sources.SelectMany(source => source.ImportedTranslationCues.Select(cue => cue.Sequence)))
            .DefaultIfEmpty().Max();
        var previousByContent = knownCues.ToLookup(cue => (cue.Start, cue.End, cue.Text));
        var imported = incoming.Select(cue => cue.Shift(offsetMilliseconds))
            .DistinctBy(cue => (cue.Start, cue.End, cue.Text))
            .Select(cue => previousByContent[(cue.Start, cue.End, cue.Text)].FirstOrDefault()
                ?? cue with { Sequence = checked(++lastSequence) }).ToArray();

        var originals = sourceDialogues.OrderBy(dialogue => dialogue.Start).ThenBy(dialogue => dialogue.End).ToArray();
        var source = originals.Select((dialogue, index) =>
            new SubtitleCue(index + 1, dialogue.Start, dialogue.End, dialogue.OriginalText)).ToArray();
        var aligned = SubtitleAligner.Align(source, imported, token);
        var changes = new List<TranslationImportChange>();
        var reviewLines = new List<Dialogue>();
        var retainedIds = new HashSet<int>();
        var preserved = 0;
        var unmatched = 0;
        for (var index = 0; index < originals.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var before = originals[index];
            var match = aligned[index];
            var protectedTranslation = before.AlignmentStatus is AlignmentStatus.Reviewed or
                AlignmentStatus.AiAligned or AlignmentStatus.AiSupplemented;
            if (before.Translation is not null && (protectedTranslation || fillOnly))
            {
                preserved++;
            }
            else if (match.AlignmentStatus is AlignmentStatus.Unmatched or AlignmentStatus.NeedsReview)
            {
                if (match.AlignmentStatus == AlignmentStatus.Unmatched)
                    unmatched++;
                reviewLines.Add(before);
            }
            else if (match.Translation != before.Translation)
            {
                var after = before with
                {
                    Translation = match.Translation,
                    AlignmentStatus = before.AlignmentStatus == AlignmentStatus.Reviewed
                        ? AlignmentStatus.Reviewed : AlignmentStatus.ImportedTranslation,
                    Analysis = null,
                    TranslationCueSequences = match.TranslationCueSequences,
                };
                changes.Add(new(before, after));
                continue;
            }
            retainedIds.UnionWith(before.TranslationCueSequences);
        }

        var legacySequences = knownCues.Select(cue => cue.Sequence)
            .Except(storedCues.Select(cue => cue.Sequence)).ToHashSet();
        var savedCues = storedCues.Where(cue => retainedIds.Contains(cue.Sequence))
            .Concat(imported.Where(cue => !legacySequences.Contains(cue.Sequence))).DistinctBy(cue => cue.Sequence).ToArray();
        var canSaveCandidates = reviewLines.Count > unmatched && !storedCues.SequenceEqual(savedCues);
        return new TranslationImportDraft(snapshot.NotebookId, snapshot.Revision, selectedSource?.Id, path, changes, preserved,
            unmatched, reviewLines, savedCues, canSaveCandidates);
    }

    internal async Task<bool> ApplyTranslationImportAsync(TranslationImportDraft draft)
    {
        if (IsBusy || !draft.CanApply)
            return false;
        if (notebook.NotebookId != draft.NotebookId || notebook.Revision != draft.Revision)
            throw new UiException("UiSubtitleRepairStale");
        if (HasUnsavedChanges())
            throw new UiException("UiSubtitleRepairUnsaved");

        var replacements = draft.Changes.ToDictionary(change => change.Before.Id, change => change.After);
        return await CommitEditAsync(current =>
        {
            if (current.NotebookId != draft.NotebookId)
                throw new UiException("UiSubtitleRepairStale");
            var updated = current with
            {
                Dialogues = current.Dialogues.Select(dialogue => replacements.GetValueOrDefault(dialogue.Id, dialogue)).ToArray(),
            };
            var fileName = Path.GetFileName(draft.Path);
            return draft.SourceId is { } sourceId ? updated with
            {
                Sources = updated.Sources.Select(source => source.Id == sourceId
                    ? source with { ImportedTranslationCues = draft.Cues, TranslationSubtitleFileName = fileName } : source).ToArray(),
            } : updated with
            {
                ImportedTranslationCues = draft.Cues,
                ImportedTranslationFileName = fileName,
            };
        }, UiStrings.Get("UiSubtitleRepairApplied"), UiStrings.Get("UiSubtitleRepairApplyFailed"));
    }

    internal async Task<OriginalSubtitleReplacementPreview> PreviewOriginalSubtitleReplacementAsync(
        string path, int offsetMilliseconds, Guid? sourceId = null, CancellationToken token = default)
    {
        EnsureSubtitleImportReady();
        var snapshot = notebook;
        return await Task.Run(async () =>
        {
            var cues = await ReadSubtitleFileAsync(path, token);
            return NotebookOriginalSubtitleReplacement.Preview(snapshot, cues.Select(cue => cue.Shift(offsetMilliseconds)).ToArray(),
                sourceId, token);
        }, token);
    }

    internal Task<bool> ApplyOriginalSubtitleReplacementAsync(OriginalSubtitleReplacementPreview preview, string? originalPath = null)
    {
        EnsureSubtitleImportReady();
        if (preview.Revision != notebook.Revision || preview.NotebookId != notebook.NotebookId)
            throw new UiException("UiSubtitleRepairStale");
        var name = Path.GetFileName(originalPath);
        return CommitEditAsync(current =>
        {
            var updated = NotebookOriginalSubtitleReplacement.Apply(current, preview);
            if (name is null)
                return updated;
            return preview.SourceId is { } id && id != Guid.Empty ? updated with
            {
                Sources = updated.Sources.Select(source => source.Id == id ? source with { OriginalSubtitleFileName = name } : source).ToArray(),
            } : updated with { OriginalSubtitleFileName = name };
        }, UiStrings.Get("UiNotebookChangesSaved"), UiStrings.Get("UiNotebookOriginalSubtitles"));
    }
}

internal sealed record NotebookEditorMaterials(string? VideoPath, string? OriginalPath, string? TranslationPath, bool HasTranslation,
    long? PlaybackPositionMs);

internal sealed record NotebookEditorSource(Guid Id, string Title, bool CanReplaceOriginal, bool CanImportTranslation)
{
    public override string ToString() => Title;
}

internal sealed record TranslationImportChange(Dialogue Before, Dialogue After);

internal sealed record TranslationImportDraft(Guid NotebookId, long Revision, Guid? SourceId, string Path, IReadOnlyList<TranslationImportChange> Changes,
    int PreservedCount, int UnmatchedCount, IReadOnlyList<Dialogue> ReviewLines, IReadOnlyList<SubtitleCue> Cues, bool CanSaveCandidates)
{
    internal int ReviewCount => ReviewLines.Count;
    internal bool CanApply => Changes.Count > 0 || CanSaveCandidates;
}
