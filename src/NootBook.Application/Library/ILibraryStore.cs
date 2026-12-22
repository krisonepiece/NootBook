using NootBook.Domain.Media;
using NootBook.Domain.Notebooks;

namespace NootBook.Application.Library;

/// <summary>A notebook registered in the user's local Library.</summary>
/// <param name="NotebookId">Notebook identifier.</param>
/// <param name="Title">Display title.</param>
/// <param name="Directory">Absolute work directory containing <c>notebook.db</c>.</param>
/// <param name="SourceLanguage">Language being learned.</param>
/// <param name="TargetLanguage">Translation language.</param>
/// <param name="LastOpenedAt">Last time the notebook was built or opened.</param>
/// <param name="Category">Optional local bookshelf category.</param>
public sealed record LibraryEntry(
    Guid NotebookId, string Title, string Directory, string SourceLanguage, string TargetLanguage, DateTimeOffset LastOpenedAt,
    string? Category = null)
{
    /// <summary>Optional local cover image, kept outside shared notebook content.</summary>
    public string? CoverPath { get; init; }

    /// <summary>Indexed material type.</summary>
    public MediaKind? Kind { get; init; }

    /// <summary>Indexed material details for grouping and sorting.</summary>
    public NotebookMediaDetails? MediaDetails { get; init; }

    /// <summary>Length of the material: the probed media duration, or the end of the last subtitle line.</summary>
    public long? DurationMs { get; init; }

    /// <summary>When a package update replaced this version and kept it on the shelf; null for a current notebook.</summary>
    /// <remarks>A kept version shares its <see cref="NotebookId"/>, and so its learning records, with the current one.</remarks>
    public DateTimeOffset? SupersededAt { get; init; }

    /// <summary>
    /// For a superseded version, the cards that no later version contained when it was installed. A card outside this list
    /// that is missing today was deleted by the user. Null when the version could not be read at the time of the update.
    /// </summary>
    public IReadOnlyList<Guid>? RetainedCardIds { get; init; }

    /// <summary>Indexes a notebook stored in <paramref name="directory"/>.</summary>
    public static LibraryEntry For(Notebook notebook, string directory, DateTimeOffset openedAt) =>
        new(notebook.NotebookId, notebook.Title, directory, notebook.SourceLanguage, notebook.TargetLanguage, openedAt)
        {
            Kind = notebook.Kind,
            MediaDetails = notebook.MediaDetails,
            DurationMs = notebook.Media is { DurationMs: > 0 } media ? media.DurationMs
                : notebook.Dialogues.Count > 0 ? (long)notebook.Dialogues.Max(line => line.End).TotalMilliseconds : null,
        };
}

/// <summary>The user's Library: all local notebooks. Lives in the app data folder and is never packaged.</summary>
public interface ILibraryStore
{
    /// <summary>Lists notebooks in stable category and title order, with superseded versions after all current ones.</summary>
    Task<IReadOnlyList<LibraryEntry>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>Adds or replaces the entry with the same directory.</summary>
    Task UpsertAsync(LibraryEntry entry, CancellationToken cancellationToken = default);

    /// <summary>Records when an existing notebook was opened, without replacing its metadata.</summary>
    Task MarkOpenedAsync(LibraryEntry entry, DateTimeOffset openedAt, CancellationToken cancellationToken = default);

    /// <summary>Updates a registered notebook's title and local category.</summary>
    Task UpdateOrganizationAsync(LibraryEntry entry, CancellationToken cancellationToken = default);

    /// <summary>Changes only the local cover of an existing library entry.</summary>
    Task UpdateCoverAsync(LibraryEntry entry, string? coverPath, CancellationToken cancellationToken = default);

    /// <summary>
    /// Registers the replacement in one write. The previous library entry is removed, or marked as superseded when
    /// <paramref name="keepPrevious"/> is set.
    /// </summary>
    /// <param name="previousDirectory">Directory of the entry to replace.</param>
    /// <param name="entry">The replacement.</param>
    /// <param name="keepPrevious">Whether the previous version stays on the shelf.</param>
    /// <param name="retainedCards">Cards only the previous version has; see <see cref="LibraryEntry.RetainedCardIds"/>.</param>
    /// <param name="cards">Cards of the replacement. Older versions no longer stand in for these.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    Task ReplaceAsync(string previousDirectory, LibraryEntry entry, bool keepPrevious = false, IReadOnlyList<Guid>? retainedCards = null,
        IReadOnlySet<Guid>? cards = null, CancellationToken cancellationToken = default);

    /// <summary>Undoes a replacement: removes the entry for <paramref name="directory"/> and puts back <paramref name="previous"/>.</summary>
    Task UndoReplaceAsync(string directory, IReadOnlyList<LibraryEntry> previous, CancellationToken cancellationToken = default);

    /// <summary>Local covers of series and courses, keyed by group ID. An episode without its own cover uses its group's.</summary>
    Task<IReadOnlyDictionary<Guid, string>> ListGroupCoversAsync(CancellationToken cancellationToken = default);

    /// <summary>Sets or clears the cover of a series or course.</summary>
    Task UpdateGroupCoverAsync(Guid groupId, string? coverPath, CancellationToken cancellationToken = default);

    /// <summary>Removes the entry for <paramref name="directory"/>; files on disk are kept.</summary>
    Task RemoveAsync(string directory, CancellationToken cancellationToken = default);
}
