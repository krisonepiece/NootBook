using NootBook.Application.Persistence;
using NootBook.Domain.Dialogues;
using NootBook.Domain.Notebooks;

namespace NootBook.Package.Sqlite;

/// <summary>Stores the committed notebook as <c>notebook.db</c> in the work directory.</summary>
public sealed class SqliteNotebookRepository : INotebookRepository
{
    /// <inheritdoc />
    public async Task<Notebook?> LoadAsync(string directory, CancellationToken cancellationToken = default)
    {
        var path = DatabasePath(directory);
        return File.Exists(path) ? await NotebookDatabase.ReadAsync(path, cancellationToken) : null;
    }

    /// <inheritdoc />
    public async Task SaveAsync(string directory, Notebook notebook, CancellationToken cancellationToken = default)
    {
        // Build a fresh file and swap it in, so a failed save keeps the previous notebook intact.
        var path = DatabasePath(directory);
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            await NotebookDatabase.CreateAsync(temporary, notebook, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    /// <inheritdoc />
    public async Task UpdateDialogueAsync(string directory, Dialogue dialogue, CancellationToken cancellationToken = default) =>
        _ = await CommitEditAsync(directory, null, notebook => notebook.UpdateDialogue(dialogue), cancellationToken);

    /// <inheritdoc />
    public async Task DeleteDialogueAsync(string directory, Guid dialogueId, CancellationToken cancellationToken = default) =>
        _ = await CommitEditAsync(directory, null, notebook => notebook.RemoveDialogue(dialogueId), cancellationToken);

    /// <inheritdoc />
    public Task<Notebook> EditAsync(string directory, long expectedRevision, Func<Notebook, Notebook> edit, CancellationToken cancellationToken = default) =>
        CommitEditAsync(directory, expectedRevision, edit, cancellationToken);

    private async Task<Notebook> CommitEditAsync(
        string directory, long? expectedRevision, Func<Notebook, Notebook> edit, CancellationToken cancellationToken)
    {
        await using var workLock = new FileStream(
            Path.Combine(directory, WorkDirectoryLayout.Lock), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var notebook = await LoadAsync(directory, cancellationToken)
            ?? throw new FileNotFoundException("The notebook has not been built yet.", DatabasePath(directory));
        if (expectedRevision is { } revision && revision != notebook.Revision)
        {
            throw new IOException("The notebook changed in another window or job. Reopen it before editing.");
        }

        var updated = edit(notebook) with { Revision = checked(notebook.Revision + 1) };
        if (updated.NotebookId != notebook.NotebookId)
        {
            throw new InvalidDataException("An edit cannot change notebook identity.");
        }

        await SaveAsync(directory, updated, cancellationToken);
        return updated;
    }

    private static string DatabasePath(string directory) => Path.Combine(directory, WorkDirectoryLayout.NotebookDatabase);
}
