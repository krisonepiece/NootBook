using Microsoft.Data.Sqlite;
using NootBook.Application.Learning;
using NootBook.Application.Library;
using NootBook.Desktop.Services;
using NootBook.Desktop.ViewModels;
using NootBook.Domain.Dialogues;
using NootBook.Domain.Media;
using NootBook.Domain.Notebooks;
using NootBook.Infrastructure.Persistence;
using NootBook.Package.Sqlite;
using NootBook.Package.Writers;
using NootBook.Tests.Fakes;

namespace NootBook.Tests.Desktop;

public sealed class PackageUpdateTests : IDisposable
{
    private static readonly PinCard PackCard = new(Guid.NewGuid(), "set sail") { Meaning = "啟航" };
    private static readonly Dialogue Line = new(Guid.NewGuid(), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), "We set sail at dawn.", "我們黎明啟航。");

    private readonly string root = Directory.CreateTempSubdirectory("nootbook-update-test-").FullName;
    private readonly FailingLibraryStore library;
    private readonly AppServices services;
    private readonly MainWindowViewModel shell;
    private readonly Notebook original = new(Guid.NewGuid(), "Harbor", "en", "zh-Hant", [Line], DateTimeOffset.UnixEpoch)
    {
        PinCards = [PackCard], Revision = 3,
    };

    public PackageUpdateTests()
    {
        library = new FailingLibraryStore(new JsonLibraryStore(Path.Combine(root, "library.json")));
        services = new AppServices(new MemoryAiConfigurationStore(), library, new SqliteLearningStore(Path.Combine(root, "learning.db")));
        shell = new MainWindowViewModel(services) { ImportRoot = Path.Combine(root, "Imported") };
    }

    [Fact]
    public async Task SameContent_UpdatesInPlaceWithoutWarning()
    {
        await AddToShelfAsync(original);
        await shell.PreviewPackageAsync(await PackAsync(original with { Revision = 4 }));

        Assert.True(shell.CanReplacePackage);
        Assert.Null(shell.PackageOlderWarning);
        Assert.Null(shell.PackageUpdateNotes);
        await shell.ReplacePackageCommand.ExecuteAsync(null);

        var entry = Assert.Single(await library.ListAsync());
        Assert.Null(entry.SupersededAt);
        Assert.Equal(4, (await services.Notebooks.LoadAsync(entry.Directory))!.Revision);
    }

    [Fact]
    public async Task DifferencesNoListNames_KeepThePreviousVersion()
    {
        // The user deleted a card that the package brings back, or the author added one: notebooks do not record which.
        var before = await AddToShelfAsync(original);
        await shell.PreviewPackageAsync(await PackAsync(original with { Revision = 4, PinCards = [PackCard, new PinCard(Guid.NewGuid(), "at dawn")] }));

        Assert.StartsWith(UiStrings.Get("UiPackOtherDifferences"), shell.PackageUpdateNotes, StringComparison.Ordinal);
        await shell.ReplacePackageCommand.ExecuteAsync(null);
        Assert.Equal(before.Directory, Assert.Single(await library.ListAsync(), entry => entry.SupersededAt is not null).Directory);
    }

    [Fact]
    public async Task DeletedCard_StaysGone_AlthoughTheRetainedVersionHasIt()
    {
        var extra = new PinCard(Guid.NewGuid(), "my own card");
        var first = await AddToShelfAsync(original with { PinCards = [PackCard, extra] });
        await UpdateAsync(original with { Revision = 4 });
        Assert.Equal(["my own card", "set sail"], await CardsAsync());

        await DeleteCardsAsync();
        Assert.Equal(["my own card"], await CardsAsync());

        // A later package brings the user's card along, so from then on its version decides.
        await UpdateAsync(original with { Revision = 9, PinCards = [PackCard, extra] });
        Assert.Equal(["my own card", "set sail"], await CardsAsync());
        await DeleteCardsAsync();
        Assert.Empty(await CardsAsync());

        // With the later versions off the shelf, the newest one left counts as current again and offers all its cards.
        foreach (var later in (await library.ListAsync()).Where(entry => entry.Directory != first.Directory))
            await library.RemoveAsync(later.Directory);
        Assert.Equal(["my own card", "set sail"], await CardsAsync());
    }

    [Fact]
    public async Task RemovingANewerVersion_BringsBackTheCardsOnlyOlderOnesHave()
    {
        var extra = new PinCard(Guid.NewGuid(), "my own card");
        var both = original with { PinCards = [PackCard, extra] };
        await AddToShelfAsync(both);
        await UpdateAsync(both with { Revision = 4, Title = "Second" });
        await UpdateAsync(original with { Revision = 5 });
        Assert.Equal(["my own card", "set sail"], await CardsAsync());
        await library.RemoveAsync(Assert.Single(await library.ListAsync(), entry => entry.Title == "Second").Directory);
        Assert.Equal(["my own card", "set sail"], await CardsAsync());

        // Removing the version that had brought the card back leaves the older one to offer it.
        await UpdateAsync(both with { Revision = 6, Title = "Fourth" });
        await library.RemoveAsync(Assert.Single(await library.ListAsync(), entry => entry.Title == "Fourth").Directory);
        Assert.Equal(["my own card", "set sail"], await CardsAsync());
    }

    [Fact]
    public async Task ImportingACopyBesideAKeptVersion_HonoursDeletedCards()
    {
        await AddToShelfAsync(original with { Revision = 7 });
        await UpdateAsync(original);
        await library.RemoveAsync(Assert.Single(await library.ListAsync(), entry => entry.SupersededAt is null).Directory);
        await shell.PreviewPackageAsync(await PackAsync(original with { Revision = 8 }));
        await shell.ConfirmPackageCommand.ExecuteAsync(null);
        Assert.Equal(["set sail"], await CardsAsync());

        await DeleteCardsAsync();
        Assert.Empty(await CardsAsync());
    }

    [Fact]
    public async Task DeletionsSurviveAnUpdateThatKeepsNoVersion()
    {
        var extra = new PinCard(Guid.NewGuid(), "my own card");
        await AddToShelfAsync(original with { PinCards = [PackCard, extra] });
        await UpdateAsync(original with { Revision = 4, Title = "Second" });
        await DeleteCardsAsync();
        await UpdateAsync(original with { Revision = 9, Title = "Second", PinCards = [] });

        Assert.Equal(2, (await library.ListAsync()).Count);
        Assert.Equal(["my own card"], await CardsAsync());
    }

    [Fact]
    public async Task VersionThatWasOutOfReachDuringTheUpdate_OffersItsCardsAgain_AndADamagedOneIsSkipped()
    {
        var extra = new PinCard(Guid.NewGuid(), "my own card");
        var before = await AddToShelfAsync(original with { PinCards = [PackCard, extra] });
        Directory.Move(before.Directory, before.Directory + "-away");
        await UpdateAsync(original with { Revision = 4 });
        Assert.Equal(["set sail"], await CardsAsync());
        Directory.Move(before.Directory + "-away", before.Directory);
        Assert.Equal(["my own card", "set sail"], await CardsAsync());

        await File.WriteAllTextAsync(Path.Combine(before.Directory, "notebook.db"), "damaged");
        Assert.Equal(["set sail"], await CardsAsync());
    }

    [Fact]
    public async Task ResumingARound_WaitsForAKeptVersionThatIsOutOfReach_ButSkipsDeletedCards()
    {
        var extra = new PinCard(Guid.NewGuid(), "my own card") { Meaning = "自己加的" };
        var both = original with { PinCards = [PackCard, extra] };
        var first = await AddToShelfAsync(both);
        await UpdateAsync(both with { Revision = 4, Title = "Second" });
        await library.RemoveAsync(first.Directory);
        await UpdateAsync(original with { Revision = 5 });
        var second = Assert.Single(await library.ListAsync(), entry => entry.SupersededAt is not null);
        var model = await PracticeAsync();
        await model.StartPracticeCommand.ExecuteAsync(null);
        Assert.Equal(2, model.PracticeTotalCount);
        model.Leave();

        Directory.Move(second.Directory, second.Directory + "-away");
        var resumed = await PracticeAsync();
        await resumed.ResumePracticeCommand.ExecuteAsync(null);
        Assert.Null(resumed.Session);
        Assert.Equal(string.Format(UiStrings.Get("UiPracticeNotebookUnavailable"), "舊版：Second"), resumed.Status);

        // The current version was installed with this card, so the version out of reach has no say about it.
        Directory.Move(second.Directory + "-away", second.Directory);
        await UpdateAsync(both with { Revision = 6 });
        await DeleteCardsAsync();
        Directory.Move(second.Directory, second.Directory + "-away");
        var again = await PracticeAsync();
        await again.ResumePracticeCommand.ExecuteAsync(null);
        Assert.Equal(string.Format(UiStrings.Get("UiPracticeCardsSkipped"), 2), again.Status);

        async Task<StudyLibraryViewModel> PracticeAsync()
        {
            var page = new StudyLibraryViewModel(services, _ => Task.CompletedTask) { Page = StudyPage.Practice };
            await page.LoadAsync();
            return page;
        }
    }

    private async Task<string[]> CardsAsync() =>
        (await new StudyCardCatalog(services.Notebooks).ListAsync(await library.ListAsync())).Select(card => card.Text).Order().ToArray();

    private async Task DeleteCardsAsync()
    {
        var current = Assert.Single(await library.ListAsync(), entry => entry.SupersededAt is null);
        var notebook = (await services.Notebooks.LoadAsync(current.Directory))!;
        await services.Notebooks.SaveAsync(current.Directory, notebook with { PinCards = [], Revision = notebook.Revision + 1 });
    }

    [Fact]
    public async Task DamagedPageFoundLater_IsNamedOnTheStudyPage()
    {
        await AddToShelfAsync(original);
        await services.Learning.SetCardPinnedAsync(original.NotebookId, PackCard.Id, true);
        var path = Path.Combine(root, "learning.db");
        long page, size;
        await using (var db = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            await db.OpenAsync();
            await using var command = db.CreateCommand();
            command.CommandText = "SELECT rootpage FROM sqlite_schema WHERE name = 'my_pin'";
            page = (long)(await command.ExecuteScalarAsync())!;
            command.CommandText = "PRAGMA page_size";
            size = (long)(await command.ExecuteScalarAsync())!;
        }
        var bytes = await File.ReadAllBytesAsync(path);
        Array.Fill(bytes, (byte)0xA5, (int)((page - 1) * size), (int)size);
        await File.WriteAllBytesAsync(path, bytes);

        var review = new StudyLibraryViewModel(services, _ => Task.CompletedTask) { Page = StudyPage.Review };
        await review.LoadAsync();

        Assert.Equal(UiStrings.Get("UiLearningDataCorrupt"), review.Status);
    }

    [Fact]
    public async Task FailedSecondUpdate_KeepsOfferingTheRetainedCards()
    {
        var extra = new PinCard(Guid.NewGuid(), "my own card");
        await AddToShelfAsync(original with { PinCards = [PackCard, extra] });
        await UpdateAsync(original with { Revision = 4 });
        await shell.PreviewPackageAsync(await PackAsync(original with { Revision = 9, PinCards = [PackCard, extra] }));
        library.FailListAfterReplace = true;

        await shell.ReplacePackageCommand.ExecuteAsync(null);

        Assert.True(library.Failed);
        var entries = await library.ListAsync();
        Assert.Equal(2, entries.Count);
        Assert.Equal(["my own card", "set sail"], await CardsAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DamagedLearningData_ShowsTheShelf_AndBlocksNoImport(bool replace)
    {
        await AddToShelfAsync(original);
        await File.WriteAllTextAsync(Path.Combine(root, "learning.db"), "this is not a database, but it is all the user has");

        await shell.LoadAsync();
        Assert.Single(shell.Notebooks);
        Assert.True(shell.LearningDataDamaged);

        await shell.PreviewPackageAsync(await PackAsync(original with { Revision = 4 }));
        Assert.Contains(UiStrings.Get("UiPackPersonalUnreadable"), shell.PackageUpdateNotes, StringComparison.Ordinal);
        await (replace ? shell.ReplacePackageCommand : shell.ConfirmPackageCommand).ExecuteAsync(null);

        Assert.Equal(2, (await library.ListAsync()).Count);
        Assert.Equal(replace ? 1 : 0, (await library.ListAsync()).Count(entry => entry.SupersededAt is not null));
        Assert.IsType<NotebookViewModel>(shell.CurrentPage);

        Assert.True(shell.LearningDataDamaged);
        File.Delete(Path.Combine(root, "learning.db"));
        await shell.LoadAsync();
        Assert.False(shell.LearningDataDamaged);
    }

    [Fact]
    public async Task UserContent_IsListedInThePreview_AndThePreviousVersionStaysOpenable()
    {
        var extra = new PinCard(Guid.NewGuid(), "my own card") { Meaning = "自己加的" };
        var corrected = Line.Edit(Line.Start, Line.End, Line.OriginalText, "我們天亮就出海。");
        var before = await AddToShelfAsync(original with { PinCards = [PackCard, extra], Dialogues = [corrected] }, "Stories");
        await shell.PreviewPackageAsync(await PackAsync(original with { Revision = 4 }));

        Assert.Null(shell.PackageOlderWarning);
        Assert.Contains("1 張", shell.PackageUpdateNotes, StringComparison.Ordinal);
        Assert.Contains("my own card", shell.PackageUpdateNotes, StringComparison.Ordinal);
        Assert.Contains("我們天亮就出海。", shell.PackageUpdateNotes, StringComparison.Ordinal);
        await shell.ReplacePackageCommand.ExecuteAsync(null);

        var entries = await library.ListAsync();
        Assert.Equal(2, entries.Count);
        var current = Assert.Single(entries, entry => entry.SupersededAt is null);
        var previous = Assert.Single(entries, entry => entry.SupersededAt is not null);
        Assert.Equal((before.Directory, "Stories"), (previous.Directory, previous.Category));
        Assert.Equal("Stories", current.Category);
        Assert.Equal(current.Directory, Assert.IsType<NotebookViewModel>(shell.CurrentPage).Directory);

        var titles = shell.ShelfDisplays.SelectMany(folder => folder.Cards).Select(card => card.Title).ToArray();
        Assert.Contains("Harbor", titles);
        Assert.Contains("舊版：Harbor", titles);

        await shell.OpenGroupMemberAsync(previous);
        var opened = Assert.IsType<NotebookViewModel>(shell.CurrentPage).Snapshot;
        Assert.Contains(opened.PinCards, card => card.Id == extra.Id);
        Assert.Equal("我們天亮就出海。", Assert.Single(opened.Dialogues).Translation);
        // Registering the folder again must not turn the old version back into a current one.
        await shell.OpenFolderAsync(previous.Directory);
        Assert.Single(await library.ListAsync(), entry => entry.SupersededAt is not null);
    }

    [Fact]
    public async Task OlderPack_HasItsOwnWarning_AndKeepsTheNewerVersion()
    {
        var before = await AddToShelfAsync(original with { Revision = 7 });
        await shell.PreviewPackageAsync(await PackAsync(original));

        Assert.Contains("3", shell.PackageOlderWarning, StringComparison.Ordinal);
        Assert.Contains("7", shell.PackageOlderWarning, StringComparison.Ordinal);
        await shell.ReplacePackageCommand.ExecuteAsync(null);

        Assert.Equal(before.Directory, Assert.Single(await library.ListAsync(), entry => entry.SupersededAt is not null).Directory);
    }

    [Fact]
    public async Task UnreadableShelfVersion_CanStillBeUpdated_AndIsKept()
    {
        var before = await AddToShelfAsync(original);
        await File.WriteAllTextAsync(Path.Combine(before.Directory, "notebook.db"), "damaged");
        await shell.PreviewPackageAsync(await PackAsync(original with { Revision = 4 }));

        Assert.True(shell.CanReplacePackage);
        Assert.NotNull(shell.PackageUpdateNotes);
        await shell.ReplacePackageCommand.ExecuteAsync(null);
        Assert.Equal(before.Directory, Assert.Single(await library.ListAsync(), entry => entry.SupersededAt is not null).Directory);
    }

    [Fact]
    public async Task LaterImport_UpdatesTheCurrentVersion_NotTheRetainedOne()
    {
        var retained = await AddToShelfAsync(original with { Revision = 7 });
        await UpdateAsync(original);
        var current = Assert.Single(await library.ListAsync(), entry => entry.SupersededAt is null);

        await shell.PreviewPackageAsync(await PackAsync(original with { Revision = 4 }));
        Assert.True(shell.CanReplacePackage);
        Assert.Null(shell.PackageOlderWarning);
        await shell.ReplacePackageCommand.ExecuteAsync(null);

        var entries = await library.ListAsync();
        Assert.Equal(2, entries.Count);
        Assert.Contains(entries, entry => entry.Directory == retained.Directory && entry.SupersededAt is not null);
        Assert.DoesNotContain(entries, entry => entry.Directory == current.Directory);
    }

    [Fact]
    public async Task RetainedEpisode_StandsOutsideItsSeries()
    {
        var details = new NotebookMediaDetails(Guid.NewGuid(), "Sea stories", 1, 1);
        var episode = original with { Kind = MediaKind.Series, MediaDetails = details };
        await AddToShelfAsync(episode with { Revision = 7 });
        await UpdateAsync(episode);

        var cards = shell.ShelfDisplays.SelectMany(folder => folder.Cards).ToArray();
        Assert.Equal(2, cards.Length);
        Assert.Single(Assert.Single(cards, card => card.Group is not null).Group!.Members);
        Assert.Equal("舊版：Harbor", Assert.Single(cards, card => card.Entry is not null).Title);
    }

    [Fact]
    public async Task PinsAndReviews_KeepWorkingForCardsOnlyInTheRetainedVersion()
    {
        var extra = new PinCard(Guid.NewGuid(), "my own card");
        // The old title sorts first, so card order alone would prefer the retained version.
        await AddToShelfAsync(original with { Title = "A harbor", PinCards = [PackCard with { Meaning = "舊的解釋" }, extra] });
        var learning = services.Learning;
        foreach (var card in new[] { PackCard, extra })
            await learning.SetCardPinnedAsync(original.NotebookId, card.Id, true);
        await UpdateAsync(original with { Revision = 4 });

        var page = new StudyLibraryViewModel(services, _ => Task.CompletedTask) { Page = StudyPage.Review };
        await page.LoadAsync();
        Assert.Equal(2, page.RemainingDueCount);
        Assert.Equal(new[] { PackCard.Id, extra.Id }.Order(), page.MyPins.Select(pin => pin.Entry.ItemId).Order());
        Assert.Equal("啟航", Assert.Single(page.MyPins, pin => pin.Entry.ItemId == PackCard.Id).Entry.Explanation);

        await learning.RateAsync(original.NotebookId, extra.Id, Guid.NewGuid(), null, DateTimeOffset.UtcNow, ReviewRating.Good);
        await page.LoadAsync();
        Assert.Equal(1, page.RemainingDueCount);

        var practice = new StudyLibraryViewModel(services, _ => Task.CompletedTask) { Page = StudyPage.Practice };
        await practice.LoadAsync();
        Assert.Equal(2, practice.PracticeCards.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FailedUpdate_LeavesTheShelfAsItWas(bool afterReplacing)
    {
        var before = await AddToShelfAsync(original with { Revision = 7 }, "Stories");
        await shell.OpenFolderAsync(before.Directory);
        var page = shell.CurrentPage;
        var expected = Assert.Single(await library.ListAsync());
        await shell.PreviewPackageAsync(await PackAsync(original));
        library.FailReplace = !afterReplacing;
        library.FailListAfterReplace = afterReplacing;

        await shell.ReplacePackageCommand.ExecuteAsync(null);

        Assert.True(library.Failed);
        Assert.Equal(expected, Assert.Single(await library.ListAsync()));
        Assert.Equal(expected, Assert.Single(shell.Notebooks));
        Assert.Same(page, shell.CurrentPage);
        Assert.Empty(Directory.GetDirectories(Path.Combine(root, "Imported")));
    }

    [Fact]
    public async Task NoteOnALineThePackRetimed_KeepsThePreviousVersion()
    {
        var shelf = original with { PinCards = [] };
        await AddToShelfAsync(shelf);
        await services.Learning.SaveAsync(shelf.NotebookId, Line.Id, new LearningNote(false, "my note"));

        await shell.PreviewPackageAsync(await PackAsync(shelf with { Revision = 4, Dialogues = [Line with { Id = Guid.NewGuid() }] }));

        Assert.Contains(string.Format(UiStrings.Get("UiPackLossPersonal"), 1, "「We set sail at dawn.」"), shell.PackageUpdateNotes, StringComparison.Ordinal);
        await shell.ReplacePackageCommand.ExecuteAsync(null);
        Assert.Single(await library.ListAsync(), entry => entry.SupersededAt is not null);
    }

    [Fact]
    public async Task CategoryExport_LeavesOutTheRetainedVersion()
    {
        var extra = new PinCard(Guid.NewGuid(), "my own card");
        await AddToShelfAsync(original with { PinCards = [PackCard, extra] }, "Stories");
        await UpdateAsync(original with { Revision = 4 });
        var zip = Path.Combine(root, "stories.zip");
        var folder = new LibraryFolder("Stories", "Stories", (await library.ListAsync()).ToArray());
        Assert.Equal(2, folder.Notebooks.Count);

        await shell.ExportFolderAsync(folder, zip);

        using var archive = System.IO.Compression.ZipFile.OpenRead(zip);
        Assert.Single(archive.Entries);
    }

    private async Task UpdateAsync(Notebook packed)
    {
        await shell.PreviewPackageAsync(await PackAsync(packed));
        await shell.ReplacePackageCommand.ExecuteAsync(null);
    }

    private async Task<LibraryEntry> AddToShelfAsync(Notebook notebook, string? category = null)
    {
        var directory = Directory.CreateDirectory(Path.Combine(root, "shelf")).FullName;
        await services.Notebooks.SaveAsync(directory, notebook);
        var entry = LibraryEntry.For(notebook, directory, DateTimeOffset.UtcNow.AddDays(-1)) with { Category = category };
        await library.UpsertAsync(entry);
        await shell.LoadAsync();
        return entry;
    }

    private async Task<string> PackAsync(Notebook notebook)
    {
        var path = Path.Combine(root, $"{Guid.NewGuid():N}.pinpack");
        await new PinPackWriter().WriteAsync(notebook, path);
        return path;
    }

    public void Dispose()
    {
        services.Dispose();
        // Leaving a notebook page counts the due reviews in the background, which may still be reading learning.db.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Directory.Delete(root, recursive: true);
                return;
            }
            catch (IOException) when (attempt < 50)
            {
                Thread.Sleep(100);
            }
        }
    }

    /// <summary>Fails one library operation during an update, as a full disk or a locked file would.</summary>
    private sealed class FailingLibraryStore(ILibraryStore inner) : ILibraryStore
    {
        public bool FailReplace { get; set; }
        public bool FailListAfterReplace { get; set; }
        public bool Failed { get; private set; }
        private bool replaced;

        public Task<IReadOnlyList<LibraryEntry>> ListAsync(CancellationToken cancellationToken = default)
        {
            if (FailListAfterReplace && replaced && !Failed)
                throw Fail();
            return inner.ListAsync(cancellationToken);
        }

        public Task ReplaceAsync(string previousDirectory, LibraryEntry entry, bool keepPrevious = false, CancellationToken cancellationToken = default)
        {
            if (FailReplace)
                throw Fail();
            replaced = true;
            return inner.ReplaceAsync(previousDirectory, entry, keepPrevious, cancellationToken);
        }

        public Task UndoReplaceAsync(string directory, IReadOnlyList<LibraryEntry> previous, CancellationToken cancellationToken = default) =>
            inner.UndoReplaceAsync(directory, previous, cancellationToken);

        private IOException Fail()
        {
            Failed = true;
            return new IOException("Simulated failure.");
        }

        public Task UpsertAsync(LibraryEntry entry, CancellationToken cancellationToken = default) => inner.UpsertAsync(entry, cancellationToken);
        public Task MarkOpenedAsync(LibraryEntry entry, DateTimeOffset openedAt, CancellationToken cancellationToken = default) => inner.MarkOpenedAsync(entry, openedAt, cancellationToken);
        public Task UpdateOrganizationAsync(LibraryEntry entry, CancellationToken cancellationToken = default) => inner.UpdateOrganizationAsync(entry, cancellationToken);
        public Task UpdateCoverAsync(LibraryEntry entry, string? coverPath, CancellationToken cancellationToken = default) => inner.UpdateCoverAsync(entry, coverPath, cancellationToken);
        public Task<IReadOnlyDictionary<Guid, string>> ListGroupCoversAsync(CancellationToken cancellationToken = default) => inner.ListGroupCoversAsync(cancellationToken);
        public Task UpdateGroupCoverAsync(Guid groupId, string? coverPath, CancellationToken cancellationToken = default) => inner.UpdateGroupCoverAsync(groupId, coverPath, cancellationToken);
        public Task RemoveAsync(string directory, CancellationToken cancellationToken = default) => inner.RemoveAsync(directory, cancellationToken);
    }
}
