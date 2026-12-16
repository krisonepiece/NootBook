using NootBook.Application.Learning;
using NootBook.Application.Library;
using NootBook.Desktop.Services;
using NootBook.Desktop.ViewModels;
using NootBook.Domain.Notebooks;
using NootBook.Infrastructure.Persistence;
using NootBook.Package.Readers;
using NootBook.Package.Sqlite;
using NootBook.Package.Writers;
using Microsoft.Data.Sqlite;

namespace NootBook.Tests.Package;

public sealed class StudyLibraryTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), $"nootbook-study-{Guid.NewGuid():N}");

    [Fact]
    public async Task DifficultDialogue_RemovingOneSourceLeavesOtherSourcesAndNotebooksIntact()
    {
        var store = new SqliteLearningStore(Path.Combine(root, "learning.db"));
        var notebook = Guid.NewGuid();
        var line = Guid.NewGuid();
        var first = new DifficultDialogue(notebook, Guid.NewGuid(), line, "first");
        var second = new DifficultDialogue(notebook, Guid.NewGuid(), line, "second");
        var unrelated = first with { NotebookId = Guid.NewGuid() };
        await store.SaveDifficultDialogueAsync(first);
        await store.SaveDifficultDialogueAsync(second);
        await store.SaveDifficultDialogueAsync(unrelated);

        await store.RemoveDifficultDialogueAsync(first.NotebookId, first.SourceId, first.DialogueId);
        await store.RemoveDifficultDialogueAsync(first.NotebookId, first.SourceId, first.DialogueId);

        Assert.Equal(second, Assert.Single(await store.LoadDifficultDialoguesAsync(notebook)));
        Assert.Equal(unrelated, Assert.Single(await store.LoadDifficultDialoguesAsync(unrelated.NotebookId)));
    }

    [Fact]
    public async Task CardCatalog_ListsSavedCardsWithCurrentRevisionFromRegisteredNotebooks()
    {
        var repository = new SqliteNotebookRepository();
        var a = new Notebook(Guid.NewGuid(), "Film", "en", "zh-Hant",
            [new(Guid.NewGuid(), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(3), "Walk home", "一起走回家吧")], DateTimeOffset.UnixEpoch);
        var card = new PinCard(Guid.NewGuid(), "walk home") { Meaning = "步行回家", Usage = "After school", Level = "A2" };
        var b = new Notebook(Guid.NewGuid(), "Course", "en", "zh-Hant", [], DateTimeOffset.UnixEpoch) { PinCards = [card] };
        var film = await Save(a, "Stories");
        var course = await Save(b, "Practice");
        var catalog = new StudyCardCatalog(repository);

        var saved = Assert.Single(await catalog.ListAsync([film, course]));
        Assert.Equal(card.Id, saved.ItemId);
        Assert.Equal(course.NotebookId, saved.NotebookId);
        Assert.Equal("Practice", saved.Category);
        Assert.Equal(b.Revision, saved.Revision);
        Assert.Equal(card.Usage, saved.Card!.Usage);
        Assert.Equal(card.Level, saved.Card.Level);

        await repository.SaveAsync(course.Directory, b with { Revision = 1, PinCards = [card with { Meaning = "Go home on foot" }] });
        saved = Assert.Single(await catalog.ListAsync([film, course]));
        Assert.Equal(1, saved.Revision);
        Assert.Equal("Go home on foot", saved.Explanation);

        Assert.Empty(await catalog.ListAsync([film]));
        Assert.Empty(await catalog.ListAsync([course with { NotebookId = a.NotebookId }]));

        async Task<LibraryEntry> Save(Notebook notebook, string category)
        {
            var directory = Directory.CreateDirectory(Path.Combine(root, notebook.Title)).FullName;
            await repository.SaveAsync(directory, notebook);
            return new(notebook.NotebookId, notebook.Title, directory, notebook.SourceLanguage, notebook.TargetLanguage, DateTimeOffset.UnixEpoch, category);
        }
    }

    [Fact]
    public async Task Ratings_UseLocalDayAndRejectStaleSubmissions_AndBackupRestoresPrivateData()
    {
        Directory.CreateDirectory(root);
        var learning = new SqliteLearningStore(Path.Combine(root, "learning.db"));
        var notebook = Guid.NewGuid();
        var card = Guid.NewGuid();
        var id = Guid.NewGuid();
        var now = new DateTimeOffset(2026, 11, 15, 16, 1, 0, TimeSpan.Zero);
        var zone = TimeZoneInfo.CreateCustomTimeZone("UTC+08", TimeSpan.FromHours(8), "UTC+08", "UTC+08");
        await Assert.ThrowsAsync<InvalidOperationException>(() => learning.RateAsync(notebook, card, id, null, now, ReviewRating.Good));
        await learning.SetCardPinnedAsync(notebook, card, true);
        var first = await learning.RateAsync(notebook, card, id, null, now, ReviewRating.Good);
        Assert.Equal(new DateOnly(2026, 11, 17), ReviewScheduler.DueDay(first, zone));
        Assert.Equal(new DateOnly(2026, 11, 16), ReviewScheduler.DueDay(first, TimeZoneInfo.Utc));
        Assert.Equal(first, await learning.RateAsync(notebook, card, id, null, now, ReviewRating.Good));
        await Assert.ThrowsAsync<InvalidOperationException>(() => learning.RateAsync(notebook, card, Guid.NewGuid(), null, now, ReviewRating.Easy));
        Assert.Single(await learning.LoadReviewsAsync());

        await learning.SaveCardNoteAsync(notebook, card, "Keep this note");
        await learning.SaveVideoPositionAsync(notebook, Guid.Empty, "source", 2140);
        var backup = Path.Combine(root, "private # backup.nootbackup");
        await learning.BackupAsync(backup);
        var again = await learning.RateAsync(notebook, card, Guid.NewGuid(), id, now.AddDays(1), ReviewRating.Again);
        Assert.Equal(0, again.IntervalDays);
        await learning.SetCardPinnedAsync(notebook, card, false);
        Assert.Equal(new LearningNote(false, "Keep this note"), await learning.LoadCardNoteAsync(notebook, card));
        await Assert.ThrowsAsync<InvalidOperationException>(() => learning.RateAsync(notebook, card, Guid.NewGuid(), again.Id, now, ReviewRating.Good));
        await learning.SaveCardNoteAsync(notebook, card, "Discarded");
        await learning.RestoreAsync(backup);
        Assert.Equal(first, Assert.Single(await learning.LoadReviewsAsync()));
        Assert.Equal(new LearningNote(true, "Keep this note"), await learning.LoadCardNoteAsync(notebook, card));
        Assert.Equal(2140, await learning.LoadVideoPositionAsync(notebook, Guid.Empty, "source"));
    }

    [Fact]
    public async Task LegacyLiveDatabaseMigratesButOldBackupSchemaIsRejected()
    {
        Directory.CreateDirectory(root);
        var notebook = Guid.NewGuid();
        var card = Guid.NewGuid();
        var path = Path.Combine(root, "learning.db");
        var backup = Path.Combine(root, "old-schema.nootbackup");
        var learning = new SqliteLearningStore(path);
        await learning.SetCardPinnedAsync(notebook, card, true);
        Assert.NotNull(Assert.Single(await learning.LoadMyPinsAsync([notebook])).PinnedAt);
        await learning.SaveCardNoteAsync(notebook, card, "Private note");
        var review = await learning.RateAsync(notebook, card, Guid.NewGuid(), null, DateTimeOffset.UnixEpoch, ReviewRating.Good);
        await learning.BackupAsync(backup);
        var renamed = Path.ChangeExtension(backup, ".bak");
        File.Copy(backup, renamed);
        await Assert.ThrowsAsync<ArgumentException>(() => learning.RestoreAsync(renamed));

        await using (var database = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = backup, Pooling = false,
        }.ToString()))
        {
            await database.OpenAsync();
            await using var command = database.CreateCommand();
            command.CommandText = """
                ALTER TABLE learning ADD COLUMN favorite INTEGER NOT NULL DEFAULT 0 CHECK (favorite IN (0, 1));
                UPDATE learning SET favorite = 1 WHERE EXISTS (
                    SELECT 1 FROM my_pin WHERE scope_id = learning.notebook_id AND item_id = learning.dialogue_id
                );
                DROP TABLE my_pin;
                PRAGMA user_version = 0;
                """;
            await command.ExecuteNonQueryAsync();
        }

        var legacyPath = Path.Combine(root, "old-live.db");
        File.Copy(backup, legacyPath);
        var upgraded = new SqliteLearningStore(legacyPath);
        Assert.Equal(new MyPin(notebook, card, null), Assert.Single(await upgraded.LoadMyPinsAsync([notebook])));
        Assert.Equal(new LearningNote(true, "Private note"), await upgraded.LoadCardNoteAsync(notebook, card));
        Assert.Equal(review, Assert.Single(await upgraded.LoadReviewsAsync()));
        await upgraded.SetCardPinnedAsync(notebook, card, false);
        Assert.Empty(await upgraded.LoadMyPinsAsync([notebook]));
        Assert.Equal(new LearningNote(false, "Private note"), await upgraded.LoadCardNoteAsync(notebook, card));

        await Assert.ThrowsAsync<InvalidDataException>(() => learning.RestoreAsync(backup));
        Assert.NotNull(Assert.Single(await learning.LoadMyPinsAsync([notebook])).PinnedAt);
        Assert.Equal(new LearningNote(true, "Private note"), await learning.LoadCardNoteAsync(notebook, card));
        Assert.Equal(review, Assert.Single(await learning.LoadReviewsAsync()));
    }

    [Fact]
    public async Task ReviewSchedule_DefaultsToScheduled_SurvivesUnpinAndBackup_AndOldBackupsScheduleEverything()
    {
        Directory.CreateDirectory(root);
        var learning = new SqliteLearningStore(Path.Combine(root, "learning.db"));
        var notebook = Guid.NewGuid();
        var card = Guid.NewGuid();
        var other = Guid.NewGuid();
        await learning.SetCardPinnedAsync(notebook, card, true);
        await learning.SetCardPinnedAsync(notebook, other, true);
        Assert.All(await learning.LoadMyPinsAsync([notebook]), pin => Assert.True(pin.IsReviewScheduled));

        await learning.SetCardReviewScheduledAsync(notebook, card, false);
        await learning.SetCardReviewScheduledAsync(notebook, card, false);
        var pins = await learning.LoadMyPinsAsync([notebook]);
        Assert.False(Assert.Single(pins, pin => pin.CardId == card).IsReviewScheduled);
        Assert.True(Assert.Single(pins, pin => pin.CardId == other).IsReviewScheduled);

        await learning.SetCardPinnedAsync(notebook, card, false);
        await learning.SetCardPinnedAsync(notebook, card, true);
        Assert.False(Assert.Single(await learning.LoadMyPinsAsync([notebook]), pin => pin.CardId == card).IsReviewScheduled);

        var backup = Path.Combine(root, "schedule.nootbackup");
        await learning.BackupAsync(backup);
        await learning.SetCardReviewScheduledAsync(notebook, card, true);
        Assert.True(Assert.Single(await learning.LoadMyPinsAsync([notebook]), pin => pin.CardId == card).IsReviewScheduled);
        await learning.RestoreAsync(backup);
        Assert.False(Assert.Single(await learning.LoadMyPinsAsync([notebook]), pin => pin.CardId == card).IsReviewScheduled);

        // A backup from a version without the review switch has no table; restoring it schedules every pin.
        await using (var database = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = backup, Pooling = false }.ToString()))
        {
            await database.OpenAsync();
            await using var command = database.CreateCommand();
            command.CommandText = "DROP TABLE review_exclusion;";
            await command.ExecuteNonQueryAsync();
        }
        await learning.RestoreAsync(backup);
        Assert.All(await learning.LoadMyPinsAsync([notebook]), pin => Assert.True(pin.IsReviewScheduled));
    }

    [Fact]
    public async Task MyPins_ImportedCardsAreUnpinned_AndUnpinKeepsReviewHistory()
    {
        Directory.CreateDirectory(root);
        var card = new PinCard(Guid.NewGuid(), "on purpose") { Meaning = "故意", Example = "I did it on purpose." };
        var other = new PinCard(Guid.NewGuid(), "break the ice") { Meaning = "Make people feel more comfortable" };
        var notebook = new Notebook(Guid.NewGuid(), "Shared source", "en", "zh-Hant", [], DateTimeOffset.UtcNow)
        { PinCards = [card, other] };
        var publisher = new SqliteLearningStore(Path.Combine(root, "publisher.db"));
        await publisher.SetCardPinnedAsync(notebook.NotebookId, card.Id, true);
        var pack = Path.Combine(root, "shared.pinpack");
        await new PinPackWriter().WriteAsync(notebook, pack);
        using var staged = await new PinPackReader().OpenAsync(pack, Path.Combine(root, "library"));
        var imported = staged.Commit();
        var library = new JsonLibraryStore(Path.Combine(root, "library.json"));
        await library.UpsertAsync(new(notebook.NotebookId, notebook.Title, imported, "en", "zh-Hant", DateTimeOffset.UtcNow));
        var learning = new SqliteLearningStore(Path.Combine(root, "recipient.db"));
        await learning.SaveAsync(notebook.NotebookId, other.Id, new(true, "A dialogue pin in a separate scope"));
        var repository = new SqliteNotebookRepository();
        using var services = new AppServices(library: library, learning: learning);
        var study = new StudyLibraryViewModel(services, _ => Task.CompletedTask) { Page = StudyPage.Review };
        await study.LoadAsync();
        Assert.Empty(study.MyPins);
        Assert.Null(study.ReviewCard);
        Assert.Equal(2, (await repository.LoadAsync(imported))!.PinCards.Count);

        var practice = new StudyLibraryViewModel(services, _ => Task.CompletedTask) { Page = StudyPage.Practice };
        await practice.LoadAsync();
        practice.ActiveAnswering = false;
        practice.PracticeCard = Assert.Single(practice.PracticeCards, item => item.Entry.ItemId == card.Id);
        practice.PracticeMode = Assert.Single(practice.PracticeModes, mode => mode.Kind == PracticeKind.Cloze);
        await practice.StartPracticeCommand.ExecuteAsync(null);
        Assert.Equal("I did it ____ ____.", practice.PracticePrompt); // One blank per word of "on purpose".
        Assert.False(practice.IsChoosingPractice);
        Assert.False(practice.PracticeAnswerShown);
        await practice.RevealPracticeAnswerCommand.ExecuteAsync(null);
        Assert.Equal(card.Text, practice.PracticeAnswer);
        await practice.NextPracticeCommand.ExecuteAsync(null);
        Assert.True(practice.PracticeComplete);

        practice.PracticeMode = Assert.Single(practice.PracticeModes, mode => mode.Kind == PracticeKind.Recall);
        await practice.StartPracticeCommand.ExecuteAsync(null);
        Assert.Equal(card.Text, practice.PracticePrompt);
        await practice.NextPracticeCommand.ExecuteAsync(null);
        Assert.Equal(card.Text, practice.PracticePrompt);
        await practice.RevealPracticeAnswerCommand.ExecuteAsync(null);
        await practice.NextPracticeCommand.ExecuteAsync(null);
        Assert.Equal(other.Text, practice.PracticePrompt);
        Assert.False(practice.PracticeAnswerShown);
        await practice.RevealPracticeAnswerCommand.ExecuteAsync(null);
        await practice.NextPracticeCommand.ExecuteAsync(null);
        Assert.True(practice.PracticeComplete);
        Assert.Empty(await learning.LoadReviewsAsync());

        await learning.SetCardPinnedAsync(notebook.NotebookId, card.Id, true);
        var sourceOpens = 0;
        var pins = new StudyLibraryViewModel(services, _ => { sourceOpens++; return Task.CompletedTask; }) { Page = StudyPage.Pins };
        await pins.LoadAsync();
        Assert.Equal(card.Id, Assert.Single(pins.MyPins).Entry.ItemId);
        Assert.Equal(card.Example, pins.SelectedPin!.Entry.Card!.Example);
        Assert.Equal(0, sourceOpens);
        await pins.OpenPinSourceCommand.ExecuteAsync(null);
        Assert.Equal(1, sourceOpens);
        await learning.SetReviewPausedAsync(notebook.NotebookId, card.Id, true);
        var pausedBackup = Path.Combine(root, "paused.nootbackup");
        await learning.BackupAsync(pausedBackup);
        await learning.SetReviewPausedAsync(notebook.NotebookId, card.Id, false);
        Assert.Empty(await learning.LoadPausedReviewsAsync());
        await learning.RestoreAsync(pausedBackup);
        Assert.Contains((notebook.NotebookId, card.Id), await learning.LoadPausedReviewsAsync());

        await study.RefreshQueueCommand.ExecuteAsync(null);
        Assert.Equal(card.Id, Assert.Single(study.MyPins).Entry.ItemId);
        Assert.Equal(card.Id, study.ReviewCard?.Entry.ItemId);
        study.AnswerShown = true;
        await study.RateAsync(ReviewRating.Good);
        Assert.Null(study.ReviewCard);
        Assert.Single(study.MyPins);

        await study.UnpinCommand.ExecuteAsync(null);
        Assert.Empty(study.MyPins);
        Assert.Equal(card.Id, Assert.Single(await learning.LoadReviewsAsync()).CardId);
        Assert.Equal(2, (await repository.LoadAsync(imported))!.PinCards.Count);
        await learning.SetCardPinnedAsync(notebook.NotebookId, card.Id, true);
        await study.RefreshQueueCommand.ExecuteAsync(null);
        Assert.Single(study.MyPins);
        Assert.Null(study.ReviewCard);
    }

    [Fact]
    public async Task Theme_CanCopyOnlySelectedCardWithoutDialogue()
    {
        var chosen = new PinCard(Guid.NewGuid(), "on purpose");
        var original = new Notebook(Guid.NewGuid(), "Source", "en", "zh-Hant", [], DateTimeOffset.UnixEpoch)
        { PinCards = [chosen, new(Guid.NewGuid(), "accidentally")] };
        var destination = Path.Combine(root, "theme");
        await new ThemedNotebookWriter().WriteAsync("Selected", [new(original, root, [], new HashSet<Guid> { chosen.Id })], destination);
        var result = (await new SqliteNotebookRepository().LoadAsync(destination))!;
        Assert.Equal(chosen.Text, Assert.Single(result.PinCards).Text);
        Assert.Single(result.Sources);
    }

    [Fact]
    public async Task CardCatalog_InlineSourceText_IsShownOnlyWhileTheSourceStillMatches()
    {
        var directory = Path.Combine(root, "inline");
        Directory.CreateDirectory(directory);
        var repository = new SqliteNotebookRepository();
        var source = new NootBook.Domain.Dialogues.Dialogue(Guid.NewGuid(), TimeSpan.Zero, TimeSpan.FromSeconds(1), "I went home.", null);
        var card = new PinCard(Guid.NewGuid(), "went home")
        {
            SourceIds = [source.Id],
            SourceFingerprint = NootBook.Application.Analysis.LearningCardSources.Fingerprint([source]),
            DictionaryForm = "go home", Meaning = "回家", Usage = "Describe returning home", Pattern = "go + place",
            Example = "We went home early.",
        };
        var notebook = new Notebook(Guid.NewGuid(), "Source", "en", "zh-Hant", [source], DateTimeOffset.UnixEpoch) { PinCards = [card] };
        await repository.SaveAsync(directory, notebook);
        var entry = new LibraryEntry(notebook.NotebookId, notebook.Title, directory, "en", "zh-Hant", DateTimeOffset.UnixEpoch);
        var catalog = new StudyCardCatalog(repository);
        var current = Assert.Single(await catalog.ListAsync([entry]));
        Assert.Equal(source.OriginalText, current.SourceText);
        // The span lets listening practice cut audio from a linked video when the notebook has no clip.
        Assert.Equal(0, current.StartMs);
        Assert.Equal(1000, current.EndMs);
        Assert.Equal(Guid.Empty, current.MediaSourceId);
        Assert.Equal(card.Pattern, current.Card!.Pattern);
        Assert.Equal(card.DictionaryForm, current.Card.DictionaryForm);
        await repository.SaveAsync(directory, notebook with { Revision = 1, Dialogues = [source with { OriginalText = "I stayed home." }] });
        var changed = Assert.Single(await catalog.ListAsync([entry]));
        Assert.Null(changed.SourceText);
        Assert.Null(changed.EndMs);
        Assert.Equal(card.Usage, changed.Card!.Usage);
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
            Directory.Delete(root, recursive: true);
    }
}
