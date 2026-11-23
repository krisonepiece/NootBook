using NootBook.Domain.Dialogues;
using NootBook.Domain.Notebooks;

namespace NootBook.Application.Persistence;

/// <summary>
/// Committed notebook content (<c>notebook.db</c> in the work directory). Holds teaching content only:
/// no absolute paths, job state or personal learning records.
/// </summary>
public interface INotebookRepository
{
    /// <summary>Loads the notebook in <paramref name="directory"/>, or null when none was committed yet.</summary>
    Task<Notebook?> LoadAsync(string directory, CancellationToken cancellationToken = default);

    /// <summary>Replaces the committed notebook atomically.</summary>
    Task SaveAsync(string directory, Notebook notebook, CancellationToken cancellationToken = default);

    /// <summary>Updates one dialogue's editable fields (time, text, translation, status).</summary>
    /// <exception cref="KeyNotFoundException">The dialogue does not exist.</exception>
    Task UpdateDialogueAsync(string directory, Dialogue dialogue, CancellationToken cancellationToken = default);

    /// <summary>Atomically removes a dialogue and retains its deletion record for subsequent builds.</summary>
    /// <exception cref="KeyNotFoundException">The dialogue does not exist.</exception>
    /// <exception cref="IOException">Another writer holds the work directory lock.</exception>
    Task DeleteDialogueAsync(string directory, Guid dialogueId, CancellationToken cancellationToken = default);

    /// <summary>Atomically applies a domain edit, rejecting writes from an editor holding an older revision.</summary>
    /// <param name="directory">Notebook work directory.</param>
    /// <param name="expectedRevision">Revision displayed by the editor.</param>
    /// <param name="edit">Pure transformation of the latest committed notebook.</param>
    /// <param name="cancellationToken">Cancels before the atomic commit.</param>
    /// <returns>The committed notebook with its new revision.</returns>
    /// <exception cref="IOException">Another writer holds the lock or the editor revision is stale.</exception>
    Task<Notebook> EditAsync(string directory, long expectedRevision, Func<Notebook, Notebook> edit, CancellationToken cancellationToken = default);
}
