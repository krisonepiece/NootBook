using System.IO.Compression;
using NootBook.Application.Library;
using NootBook.Desktop.Services;
using NootBook.Desktop.ViewModels;
using NootBook.Domain.Media;
using NootBook.Domain.Notebooks;
using NootBook.Infrastructure.Persistence;
using NootBook.Package.Readers;
using NootBook.Package.Sqlite;
using NootBook.Tests.Fakes;

namespace NootBook.Tests.Desktop;

public sealed class LibraryOrganizationTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nootbook-library-test-");

    [Fact]
    public async Task Cover_SurvivesReopeningOrganizationAndPackageReplacement_AndCanBeRemoved()
    {
        var store = new JsonLibraryStore(Path.Combine(root.FullName, "library.json"));
        var entry = new LibraryEntry(Guid.NewGuid(), "Book", Path.Combine(root.FullName, "book"), "en", "zh-Hant", DateTimeOffset.UtcNow);
        await store.UpsertAsync(entry);
        var cover = Path.Combine(root.FullName, "cover.png");
        await store.UpdateCoverAsync(entry, cover);
        await store.UpdateOrganizationAsync(entry with { Category = "Stories", Title = "Renamed" });
        await store.UpsertAsync(entry with { Title = "Renamed" });
        var saved = Assert.Single(await new JsonLibraryStore(Path.Combine(root.FullName, "library.json")).ListAsync());
        Assert.Equal(cover, saved.CoverPath);
        Assert.Equal("Stories", saved.Category);
        var replacement = entry with { Directory = Path.Combine(root.FullName, "replacement") };
        await store.ReplaceAsync(entry.Directory, replacement);
        Assert.Equal(cover, Assert.Single(await store.ListAsync()).CoverPath);
        await Assert.ThrowsAsync<IOException>(() => store.UpdateCoverAsync(entry, null));
        await store.UpdateCoverAsync(replacement, null);
        Assert.Null(Assert.Single(await store.ListAsync()).CoverPath);
        Assert.Equal("Stories", Assert.Single(await store.ListAsync()).Category);
    }

    [Fact]
    public async Task MarkOpened_UpdatesRecencyWithoutReplacingOrganizationOrRecreatingRemovedEntries()
    {
        var store = new JsonLibraryStore(Path.Combine(root.FullName, "library.json"));
        var firstOpened = DateTimeOffset.UtcNow.AddDays(-1);
        var entry = new LibraryEntry(Guid.NewGuid(), "Book", Path.Combine(root.FullName, "book"), "en", "zh-Hant", firstOpened);
        await store.UpsertAsync(entry);
        await store.UpdateOrganizationAsync(entry with { Title = "Renamed", Category = "Series" });
        await store.UpdateCoverAsync(entry, "cover.png");

        var opened = firstOpened.AddHours(1);
        await store.MarkOpenedAsync(entry, opened);
        await store.MarkOpenedAsync(entry, firstOpened);
        var recent = Assert.Single(await store.ListAsync());
        Assert.Equal(opened, recent.LastOpenedAt);
        Assert.Equal("Renamed", recent.Title);
        Assert.Equal("Series", recent.Category);
        Assert.Equal("cover.png", recent.CoverPath);

        await store.RemoveAsync(entry.Directory);
        await store.MarkOpenedAsync(entry, opened.AddHours(1));
        Assert.Empty(await store.ListAsync());
    }

    [Fact]
    public async Task Shelf_GroupsCategoriesAndUncategorizedBooks_AndKeepsFilters()
    {
        var store = new JsonLibraryStore(Path.Combine(root.FullName, "library.json"));
        foreach (var (title, category) in new[] { ("A", "Stories"), ("B", "stories"), ("C", (string?)null) })
            await store.UpsertAsync(new LibraryEntry(Guid.NewGuid(), title, Path.Combine(root.FullName, title), "en", "zh-Hant", DateTimeOffset.UtcNow, category));
        using var services = new AppServices(new MemoryAiConfigurationStore(), store);
        var shell = new MainWindowViewModel(services);
        await shell.LoadAsync();
        Assert.Equal(2, shell.ShelfGroups.Count);
        Assert.Equal(2, shell.ShelfGroups[0].Notebooks.Count);
        Assert.Null(shell.ShelfGroups[1].Category);
        shell.ShelfCategory = shell.LibraryFolders.First(folder => folder.Category is not null);
        Assert.Equal(2, Assert.Single(shell.ShelfGroups).Notebooks.Count);
        shell.ShelfQuery = "B";
        Assert.Equal("B", Assert.Single(Assert.Single(shell.ShelfGroups).Notebooks).Title);
        shell.ResetShelfFiltersCommand.Execute(null);
        Assert.Equal(3, shell.ShelfBooks.Count);
        Assert.Equal(2, shell.ShelfGroups.Count);
    }

    [Fact]
    public async Task EditingFromShelf_RefreshesMetadataWithoutTakingOverNavigation()
    {
        var store = new JsonLibraryStore(Path.Combine(root.FullName, "library.json"));
        using var services = new AppServices(new MemoryAiConfigurationStore(), store,
            new SqliteLearningStore(Path.Combine(root.FullName, "learning.db")));
        var shell = new MainWindowViewModel(services);
        var directory = Path.Combine(root.FullName, "book");
        Directory.CreateDirectory(directory);
        var notebook = new Notebook(Guid.NewGuid(), "Episode", "en", "zh-Hant", [], DateTimeOffset.UtcNow);
        await services.Notebooks.SaveAsync(directory, notebook);
        var entry = new LibraryEntry(notebook.NotebookId, notebook.Title, directory, "en", "zh-Hant", DateTimeOffset.UtcNow);
        await store.UpsertAsync(entry);
        await shell.LoadAsync();

        var editor = await shell.LoadNotebookEditorAsync(entry);
        await shell.SaveNotebookMetadataAsync(editor, editor.Snapshot.Revision, "Episode 1", "ja", "en", MediaKind.Series, "Stories");

        Assert.Null(shell.CurrentPage);
        Assert.Null(shell.LibrarySelection);
        var recent = Assert.IsType<LibraryEntry>(shell.RecentNotebook);
        Assert.Equal(("Episode 1", "ja", "en", "Stories"), (recent.Title, recent.SourceLanguage, recent.TargetLanguage, recent.Category));
        await shell.OpenFolderAsync(directory);
        var reopened = Assert.IsType<NotebookViewModel>(shell.CurrentPage).Snapshot;
        Assert.Equal((notebook.NotebookId, MediaKind.Series), (reopened.NotebookId, reopened.Kind));
    }

    [Fact]
    public async Task BookShelf_RenameAndCategorySurviveOpeningAndExportRoundTrip()
    {
        var store = new JsonLibraryStore(Path.Combine(root.FullName, "library.json"));
        using var services = new AppServices(new MemoryAiConfigurationStore(), store);
        var shell = new MainWindowViewModel(services);
        var first = await AddNotebookAsync("Episode 1", withCard: true);
        var second = await AddNotebookAsync("Episode 2", withCard: true);
        _ = await AddNotebookAsync("Empty", withCard: false);

        foreach (var entry in shell.Notebooks.ToArray())
            await shell.OrganizeNotebookAsync(entry, entry.NotebookId == first.NotebookId ? "Episode 01" : entry.Title, "Series");

        await shell.OpenFolderAsync(second.Directory);
        await shell.OpenFolderAsync(first.Directory);

        var reopened = new MainWindowViewModel(services);
        await reopened.LoadAsync();
        var folder = Assert.Single(reopened.LibraryFolders);
        Assert.Equal("Series", folder.Name);
        Assert.Equal(["Empty", "Episode 01", "Episode 2"], folder.Notebooks.Select(entry => entry.Title));
        Assert.Equal("Episode 01", (await services.Notebooks.LoadAsync(first.Directory))!.Title);

        var archive = Path.Combine(root.FullName, "Series.zip");
        await reopened.ExportFolderAsync(folder, archive);
        using var zip = ZipFile.OpenRead(archive);
        Assert.Equal(2, zip.Entries.Count);
        var importedIds = new List<Guid>();
        foreach (var entry in zip.Entries)
        {
            var packagePath = Path.Combine(root.FullName, entry.Name);
            entry.ExtractToFile(packagePath);
            using var staged = await new PinPackReader().OpenAsync(packagePath, Path.Combine(root.FullName, "imports"));
            Assert.Equal("text-only", staged.Manifest.ExportMode);
            importedIds.Add(Assert.Single(staged.Notebook.PinCards).Id);
        }
        Assert.Equal(new[] { first.CardId, second.CardId }.Order(), importedIds.Order());

        async Task<(Guid NotebookId, string Directory, Guid CardId)> AddNotebookAsync(string title, bool withCard)
        {
            var directory = Path.Combine(root.FullName, title);
            Directory.CreateDirectory(directory);
            var card = new PinCard(Guid.NewGuid(), title);
            var notebook = new Notebook(Guid.NewGuid(), title, "en", "zh-Hant", [], DateTimeOffset.UtcNow)
            {
                PinCards = withCard ? [card] : [],
            };
            await services.Notebooks.SaveAsync(directory, notebook);
            await shell.OpenFolderAsync(directory);
            var editor = Assert.IsType<NotebookViewModel>(shell.CurrentPage);
            Assert.Equal(NotebookViewModel.PinCardsTabIndex, editor.SelectedTab);
            Assert.False(editor.HasDialogues);
            Assert.False(editor.HasAiSuggestions);
            Assert.True(editor.CanAddSubtitleSource);
            return (notebook.NotebookId, directory, card.Id);
        }
    }

    public void Dispose() => TestDirectory.Delete(root.FullName);
}
