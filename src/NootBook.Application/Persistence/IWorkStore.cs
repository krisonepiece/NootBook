using NootBook.Application.Notebooks.BuildNotebook;
using NootBook.Application.Subtitles;
using NootBook.Domain.Dialogues;
using NootBook.Domain.Notebooks;
using NootBook.Domain.Subtitles;

namespace NootBook.Application.Persistence;

/// <summary>Persists the work directory: checkpoint, intermediate files and the committed notebook. Writes are atomic.</summary>
public interface IWorkStore
{
    /// <summary>Loads the checkpoint, or null when none exists.</summary>
    Task<WorkState?> LoadAsync(string directory, CancellationToken cancellationToken = default);

    /// <summary>Saves the checkpoint.</summary>
    Task SaveAsync(string directory, WorkState state, CancellationToken cancellationToken = default);

    /// <summary>Reads a manually edited alignment file.</summary>
    Task<IReadOnlyList<Dialogue>> ReadAlignmentAsync(string path, CancellationToken cancellationToken = default);

    /// <summary>Reads offset-corrected subtitle cues for the manual alignment editor.</summary>
    Task<SubtitleSources> ReadSubtitleSourcesAsync(string directory, CancellationToken cancellationToken = default);

    /// <summary>Writes the editable alignment file.</summary>
    Task WriteAlignmentAsync(string directory, IReadOnlyList<Dialogue> dialogues, CancellationToken cancellationToken = default);

    /// <summary>Writes parsed cues and the alignment review summary.</summary>
    Task WriteSubtitleSourcesAsync(
        string directory,
        IReadOnlyList<SubtitleCue> original,
        IReadOnlyList<SubtitleCue> translations,
        IReadOnlyList<Dialogue> dialogues,
        CancellationToken cancellationToken = default);

    /// <summary>Commits the notebook and its result summary.</summary>
    Task WriteNotebookAsync(string directory, Notebook notebook, BuildSummary summary, CancellationToken cancellationToken = default);
}
