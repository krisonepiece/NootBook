using NootBook.Application.Notebooks.BuildNotebook;
using NootBook.Application.Persistence;
using NootBook.Application.Subtitles;
using NootBook.Domain.Dialogues;
using NootBook.Domain.Notebooks;
using NootBook.Domain.Subtitles;

namespace NootBook.Infrastructure.Persistence;

/// <summary>V0 JSON work store. V1 replaces the checkpoint with a local jobs database.</summary>
public class JsonWorkStore : IWorkStore
{
    private const int SupportedVersion = 1;

    /// <inheritdoc />
    public virtual async Task<WorkState?> LoadAsync(string directory, CancellationToken cancellationToken = default)
    {
        var path = Path.Combine(directory, WorkDirectoryLayout.JobState);
        if (!File.Exists(path))
        {
            return null;
        }

        var state = await JsonFile.ReadAsync<WorkState>(path, cancellationToken);
        if (state.Version != SupportedVersion || state.Request is null || state.Analyses is null || state.Clips is null || state.AudioRanges is null)
        {
            throw new InvalidDataException("Invalid checkpoint or unsupported version.");
        }

        return state;
    }

    /// <inheritdoc />
    public virtual Task SaveAsync(string directory, WorkState state, CancellationToken cancellationToken = default) =>
        JsonFile.WriteAtomicAsync(Path.Combine(directory, WorkDirectoryLayout.JobState), state, cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<Dialogue>> ReadAlignmentAsync(string path, CancellationToken cancellationToken = default) =>
        await JsonFile.ReadAsync<Dialogue[]>(path, cancellationToken);

    /// <inheritdoc />
    public async Task<SubtitleSources> ReadSubtitleSourcesAsync(string directory, CancellationToken cancellationToken = default)
    {
        var sources = await JsonFile.ReadAsync<SubtitleSources>(Path.Combine(directory, WorkDirectoryLayout.SubtitleSources), cancellationToken);
        if (sources.Original is null || sources.Translations is null)
        {
            throw new InvalidDataException("Parsed subtitle sources are missing a track.");
        }

        return sources;
    }

    /// <inheritdoc />
    public Task WriteAlignmentAsync(string directory, IReadOnlyList<Dialogue> dialogues, CancellationToken cancellationToken = default) =>
        JsonFile.WriteAtomicAsync(Path.Combine(directory, WorkDirectoryLayout.AlignmentReview), dialogues, cancellationToken);

    /// <inheritdoc />
    public async Task WriteSubtitleSourcesAsync(
        string directory,
        IReadOnlyList<SubtitleCue> original,
        IReadOnlyList<SubtitleCue> translations,
        IReadOnlyList<Dialogue> dialogues,
        CancellationToken cancellationToken = default)
    {
        await JsonFile.WriteAtomicAsync(
            Path.Combine(directory, WorkDirectoryLayout.SubtitleSources), new SubtitleSources(original, translations), cancellationToken);

        var linked = dialogues.SelectMany(d => d.TranslationCueSequences).ToHashSet();
        var summary = new
        {
            dialogueCount = dialogues.Count,
            needsReview = dialogues.Where(d => d.RequiresReview).Select(d => new { d.Id, d.AlignmentStatus }),
            unusedTranslations = translations.Where(t => !linked.Contains(t.Sequence)),
        };
        await JsonFile.WriteAtomicAsync(Path.Combine(directory, WorkDirectoryLayout.AlignmentSummary), summary, cancellationToken);
    }

    /// <inheritdoc />
    public async Task WriteNotebookAsync(string directory, Notebook notebook, BuildSummary summary, CancellationToken cancellationToken = default)
    {
        await JsonFile.WriteAtomicAsync(Path.Combine(directory, WorkDirectoryLayout.Notebook), notebook, cancellationToken);
        await JsonFile.WriteAtomicAsync(Path.Combine(directory, WorkDirectoryLayout.BuildSummary), summary, cancellationToken);
    }
}
