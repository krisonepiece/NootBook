using NootBook.Application.Common;
using NootBook.Application.Library;

namespace NootBook.Infrastructure.Persistence;

/// <summary>Library stored as <c>library.json</c> in the user's local app data folder.</summary>
/// <param name="path">Library file; defaults to <c>%LOCALAPPDATA%/NootBook/library.json</c>.</param>
public sealed class JsonLibraryStore(string? path = null) : ILibraryStore
{
    private readonly string path = path ?? LocalApplicationStorage.GetPath("library.json");
    private string GroupCoversPath => Path.Combine(Path.GetDirectoryName(this.path)!, "library-group-covers.json");
    private static readonly SemaphoreSlim WriteGate = new(1);

    /// <inheritdoc />
    public async Task<IReadOnlyList<LibraryEntry>> ListAsync(CancellationToken cancellationToken = default) =>
        (await ReadAsync(cancellationToken))
            .OrderBy(e => e.SupersededAt is not null)
            .ThenBy(e => e.Category is null)
            .ThenBy(e => e.Category, StringComparer.OrdinalIgnoreCase)
            .ThenBy(e => e.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(e => e.Directory, StringComparer.OrdinalIgnoreCase).ToArray();

    /// <inheritdoc />
    public Task UpsertAsync(LibraryEntry entry, CancellationToken cancellationToken = default) =>
        WriteAsync(entries =>
        {
            var previous = entries.FirstOrDefault(e => SameDirectory(e.Directory, entry.Directory));
            return entries.Where(e => !SameDirectory(e.Directory, entry.Directory))
                .Append(previous?.NotebookId == entry.NotebookId ? entry with
                {
                    Category = previous.Category, CoverPath = previous.CoverPath,
                    SupersededAt = previous.SupersededAt, RetainedCardIds = previous.RetainedCardIds,
                } : entry).ToArray();
        }, cancellationToken);

    /// <inheritdoc />
    public Task MarkOpenedAsync(LibraryEntry entry, DateTimeOffset openedAt, CancellationToken cancellationToken = default) =>
        WriteAsync(entries => entries.Select(current =>
            current.NotebookId == entry.NotebookId && SameDirectory(current.Directory, entry.Directory) && current.LastOpenedAt < openedAt
                ? current with { LastOpenedAt = openedAt }
                : current).ToArray(), cancellationToken);

    /// <inheritdoc />
    public Task UpdateOrganizationAsync(LibraryEntry entry, CancellationToken cancellationToken = default) =>
        WriteAsync(entries =>
        {
            var index = Array.FindIndex(entries, e => SameDirectory(e.Directory, entry.Directory) && e.NotebookId == entry.NotebookId);
            if (index < 0)
                throw new IOException("The notebook on the shelf has changed. Select it again.");
            var category = entry.Category?.Trim();
            category = entries.FirstOrDefault(e => string.Equals(e.Category, category, StringComparison.OrdinalIgnoreCase))?.Category ?? category;
            entries[index] = entries[index] with
            {
                Title = entry.Title, Category = string.IsNullOrWhiteSpace(category) ? null : category,
                SourceLanguage = entry.SourceLanguage, TargetLanguage = entry.TargetLanguage,
                Kind = entry.Kind, MediaDetails = entry.MediaDetails,
            };
            return entries;
        }, cancellationToken);

    /// <inheritdoc />
    public Task UpdateCoverAsync(LibraryEntry entry, string? coverPath, CancellationToken cancellationToken = default) =>
        WriteAsync(entries =>
        {
            var index = Array.FindIndex(entries, e => SameDirectory(e.Directory, entry.Directory) && e.NotebookId == entry.NotebookId);
            if (index < 0)
                throw new IOException("The notebook on the shelf has changed. Select it again.");
            entries[index] = entries[index] with { CoverPath = coverPath };
            return entries;
        }, cancellationToken);

    /// <inheritdoc />
    public Task ReplaceAsync(string previousDirectory, LibraryEntry entry, bool keepPrevious = false, IReadOnlyList<Guid>? retainedCards = null,
        IReadOnlySet<Guid>? cards = null, CancellationToken cancellationToken = default) =>
        WriteAsync(entries =>
        {
            var previous = entries.FirstOrDefault(e => SameDirectory(e.Directory, previousDirectory) && e.NotebookId == entry.NotebookId)
                ?? throw new IOException("The notebook on the shelf has changed. Preview the study package again.");
            var others = entries.Where(e => !SameDirectory(e.Directory, previousDirectory) && !SameDirectory(e.Directory, entry.Directory))
                .Select(e => cards is not null && e.NotebookId == entry.NotebookId && e.RetainedCardIds is { } retained
                    ? e with { RetainedCardIds = retained.Where(id => !cards.Contains(id)).ToArray() } : e);
            if (keepPrevious)
                others = others.Append(previous with
                {
                    SupersededAt = previous.SupersededAt ?? DateTimeOffset.UtcNow, RetainedCardIds = retainedCards,
                });
            return others.Append(entry with { Category = previous.Category, CoverPath = previous.CoverPath }).ToArray();
        }, cancellationToken);

    /// <inheritdoc />
    public Task UndoReplaceAsync(string directory, IReadOnlyList<LibraryEntry> previous, CancellationToken cancellationToken = default) =>
        WriteAsync(entries => entries.Where(e => !SameDirectory(e.Directory, directory) &&
            !previous.Any(item => SameDirectory(item.Directory, e.Directory))).Concat(previous).ToArray(), cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<Guid, string>> ListGroupCoversAsync(CancellationToken cancellationToken = default) =>
        File.Exists(GroupCoversPath) ? await JsonFile.ReadAsync<Dictionary<Guid, string>>(GroupCoversPath, cancellationToken) : [];

    /// <inheritdoc />
    public async Task UpdateGroupCoverAsync(Guid groupId, string? coverPath, CancellationToken cancellationToken = default)
    {
        await WriteGate.WaitAsync(cancellationToken);
        try
        {
            var covers = new Dictionary<Guid, string>(await ListGroupCoversAsync(cancellationToken));
            if (coverPath is null)
                covers.Remove(groupId);
            else
                covers[groupId] = coverPath;
            await JsonFile.WriteAtomicAsync(GroupCoversPath, covers, cancellationToken);
        }
        finally
        {
            WriteGate.Release();
        }
    }

    /// <inheritdoc />
    public Task RemoveAsync(string directory, CancellationToken cancellationToken = default) =>
        WriteAsync(entries => entries.Where(e => !SameDirectory(e.Directory, directory)).ToArray(), cancellationToken);

    private async Task WriteAsync(Func<LibraryEntry[], LibraryEntry[]> update, CancellationToken cancellationToken)
    {
        await WriteGate.WaitAsync(cancellationToken);
        try
        {
            var entries = await ReadAsync(cancellationToken);
            await JsonFile.WriteAtomicAsync(path, update(entries), cancellationToken);
        }
        finally
        {
            WriteGate.Release();
        }
    }

    private async Task<LibraryEntry[]> ReadAsync(CancellationToken cancellationToken) =>
        File.Exists(path) ? await JsonFile.ReadAsync<LibraryEntry[]>(path, cancellationToken) : [];

    private static bool SameDirectory(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar), Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
}
