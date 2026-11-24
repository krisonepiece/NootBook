using NootBook.Application.Learning;
using NootBook.Application.Library;
using NootBook.Desktop.Services;
using NootBook.Desktop.ViewModels;
using NootBook.Domain.Notebooks;
using NootBook.Infrastructure.Persistence;
using NootBook.Package.Sqlite;

namespace NootBook.Tests.Desktop;

public sealed class PracticeExperienceTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "nootbook-practice-" + Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData(3, 3)]
    [InlineData(5, 5)]
    [InlineData(10, 7)]
    public async Task ShortRounds_EndAtSelectedSize_AndQuickFlipsNeverCountAsCorrect(int requested, int expected)
    {
        using var services = await CreateServicesAsync();
        var model = await OpenAsync(services);
        model.RoundSize = requested;
        model.ActiveAnswering = false;
        await model.StartPracticeCommand.ExecuteAsync(null);
        for (var i = 0; i < expected; i++)
        {
            Assert.NotNull(model.Session);
            await model.NextPracticeCommand.ExecuteAsync(null);
            Assert.NotNull(model.Session); // Cannot skip unrevealed cards.
            await model.RevealPracticeAnswerCommand.ExecuteAsync(null);
            await model.NextPracticeCommand.ExecuteAsync(null);
        }
        Assert.Null(model.Session);
        Assert.True(model.PracticeComplete);
        var attempts = await services.Learning.LoadPracticeAttemptsAsync();
        Assert.Equal(expected, attempts.Count);
        Assert.All(attempts, a => Assert.Equal(PracticeOutcome.Viewed, a.Outcome));
        Assert.Empty(await services.Learning.LoadReviewsAsync());
    }

    [Fact]
    public async Task AnswerAndHint_AreResumable_BackupRestoresResults_AndRetryContainsOnlyUnfamiliarCards()
    {
        using var services = await CreateServicesAsync();
        var model = await OpenAsync(services);
        model.RoundSize = 3;
        model.PracticeMode = model.PracticeModes.Single(m => m.Kind == PracticeKind.Cloze);
        await model.StartPracticeCommand.ExecuteAsync(null);
        model.PracticeResponse = "word 0";
        await model.UsePracticeHintCommand.ExecuteAsync(null);
        Assert.True(model.ShowPracticeHint);
        Assert.True(model.PracticeUsedHint);
        Assert.False(model.CanAssessIndependently);
        await model.RevealPracticeAnswerCommand.ExecuteAsync(null);
        Assert.False(model.ShowPracticeHint);
        await model.AssessPracticeCommand.ExecuteAsync("Independent");
        Assert.Equal(PracticeOutcome.WithHelp, model.Outcome);
        await model.NextPracticeCommand.ExecuteAsync(null);
        model.Leave();

        var resumed = await OpenAsync(services);
        Assert.True(resumed.CanResumePractice);
        await resumed.ResumePracticeCommand.ExecuteAsync(null);
        Assert.Contains("2", resumed.PracticeProgress);
        Assert.Equal(PracticeKind.Cloze, resumed.Session!.Question.Kind);
        Assert.False(resumed.PracticeAnswerShown);
        Assert.True(resumed.CanAssessIndependently);
        await resumed.RevealPracticeAnswerCommand.ExecuteAsync(null);
        await resumed.AssessPracticeCommand.ExecuteAsync("Independent");
        Assert.Equal(PracticeOutcome.NotYet, resumed.Outcome); // Blank input is never correct.
        await resumed.NextPracticeCommand.ExecuteAsync(null);
        resumed.PracticeResponse = resumed.Session!.Card.Entry.Text;
        await resumed.RevealPracticeAnswerCommand.ExecuteAsync(null);
        await resumed.AssessPracticeCommand.ExecuteAsync("Independent");
        await resumed.NextPracticeCommand.ExecuteAsync(null);
        Assert.True(resumed.PracticeComplete);
        var results = await services.Learning.LoadPracticeAttemptsAsync();
        Assert.Equal(new[] { PracticeOutcome.WithHelp, PracticeOutcome.NotYet, PracticeOutcome.Independent }, results.Select(a => a.Outcome));

        var backup = Path.Combine(root, "learning.nootbackup");
        await services.Learning.BackupAsync(backup);
        await resumed.RetryUnfamiliarCommand.ExecuteAsync(null);
        Assert.Equal(2, (await services.Learning.LoadPracticeRoundAsync("practice"))!.Items.Length);
        await services.Learning.RestoreAsync(backup);
        Assert.Equal(results, await services.Learning.LoadPracticeAttemptsAsync());
        Assert.True((await services.Learning.LoadPracticeRoundAsync("practice"))!.Complete);
        Assert.Empty(await services.Learning.LoadReviewsAsync());
    }

    [Fact]
    public async Task ClozeShowsMeaning_HintsStepUpToChoices_AndRatingMovesOn()
    {
        using var services = await CreateServicesAsync();
        var model = await OpenAsync(services);
        model.RoundSize = 3;
        model.PracticeMode = model.PracticeModes.Single(m => m.Kind == PracticeKind.Cloze);
        await model.StartPracticeCommand.ExecuteAsync(null);
        Assert.Contains(model.Session!.Card.Entry.Explanation, model.PracticeMeaningCue);
        Assert.Equal("Use ____ ____ here.", model.PracticePrompt);

        while (model.CanUsePracticeHint)
            await model.UsePracticeHintCommand.ExecuteAsync(null);
        Assert.True(model.ShowPracticeChoices);
        Assert.Equal(4, model.PracticeChoices.Count);
        await model.ChoosePracticeAnswerCommand.ExecuteAsync(model.Session.Card.Entry.Text);
        Assert.True(model.PracticeAnswerShown);
        Assert.NotNull(model.PracticeFeedback);
        Assert.False(model.CanAssessIndependently);

        await model.RatePracticeCommand.ExecuteAsync("Independent");
        Assert.Contains("2", model.PracticeProgress);
        Assert.False(model.PracticeAnswerShown);
        Assert.Equal(0, model.PracticeHintLevel);
        Assert.Equal(PracticeOutcome.WithHelp, Assert.Single(await services.Learning.LoadPracticeAttemptsAsync()).Outcome);
    }

    [Fact]
    public async Task MissingAudio_HasNoListeningTasks_AndChangedNotebookCannotResume()
    {
        using var services = await CreateServicesAsync();
        var model = await OpenAsync(services);
        model.PracticeMode = model.PracticeModes.Single(m => m.Kind == PracticeKind.Listening);
        Assert.False(model.CanStartPractice);
        await model.StartPracticeCommand.ExecuteAsync(null);
        Assert.Null(model.Session);

        model.PracticeMode = model.PracticeModes[0];
        await model.StartPracticeCommand.ExecuteAsync(null);
        var entry = Assert.Single(await services.Library.ListAsync());
        var book = (await services.Notebooks.LoadAsync(entry.Directory))!;
        await services.Notebooks.SaveAsync(entry.Directory, book with { Revision = book.Revision + 1 });
        model.Leave();
        var next = await OpenAsync(services);
        await next.ResumePracticeCommand.ExecuteAsync(null);
        Assert.Null(next.Session);
        Assert.True(next.IsChoosingPractice);
        Assert.NotNull(next.Status);
        Assert.Empty(await services.Learning.LoadPracticeAttemptsAsync());
    }

    [Theory]
    [InlineData("Hello, WORLD!", "hello world", true)]
    [InlineData("", "hello", false)]
    [InlineData("wrong", "hello", false)]
    [InlineData("café", "cafe", false)]
    public void Comparison_IgnoresFormattingButRetainsSpelling(string response, string reference, bool match) =>
        Assert.Equal(match, PracticeAnswerComparison.Matches(response, reference));

    [Fact]
    public async Task Practice_IncludesDifficultSentencesOnlyWhileTheirSourceStillMatches()
    {
        using var services = await CreateServicesAsync();
        var entry = Assert.Single(await services.Library.ListAsync());
        var book = (await services.Notebooks.LoadAsync(entry.Directory))!;
        var line = new NootBook.Domain.Dialogues.Dialogue(Guid.NewGuid(), TimeSpan.Zero,
            TimeSpan.FromSeconds(2), "Please say that again.", "請再說一次。");
        await services.Notebooks.SaveAsync(entry.Directory, book with { Dialogues = [line] });
        await services.Learning.SaveDifficultDialogueAsync(new(book.NotebookId, Guid.Empty, line.Id,
            NootBook.Application.Analysis.LearningCardSources.Fingerprint([line])));

        var practice = await OpenAsync(services);
        Assert.Contains(practice.PracticeCards, card => card.Entry.ItemId == line.Id);

        await services.Notebooks.SaveAsync(entry.Directory, book with
        { Dialogues = [line with { OriginalText = "Different subtitle." }], Revision = book.Revision + 1 });
        var changed = await OpenAsync(services);
        Assert.DoesNotContain(changed.PracticeCards, card => card.Entry.ItemId == line.Id);
        Assert.Single(await services.Learning.LoadDifficultDialoguesAsync());
        Assert.Empty(await services.Learning.LoadReviewsAsync());
    }

    [Fact]
    public void PartialListening_TracksMissingRepeatedWords() =>
        Assert.Equal(new[] { "very", "good" }, PracticeAnswerComparison.MissingWords("very", "Very very good."));

    [Theory]
    [InlineData(PracticeKind.Recall, "my own explanation", false)]
    [InlineData(PracticeKind.Reverse, "another way to express it", false)]
    [InlineData(PracticeKind.Cloze, "", false)]
    [InlineData(PracticeKind.Cloze, "WORD 0!", false)]
    [InlineData(PracticeKind.Cloze, "different words", true)]
    public async Task Feedback_OnlyShowsWrittenDifferences(PracticeKind kind, string response, bool hasFeedback)
    {
        using var services = await CreateServicesAsync();
        var model = await OpenAsync(services);
        model.PracticeMode = model.PracticeModes.Single(mode => mode.Kind == kind);
        await model.StartPracticeCommand.ExecuteAsync(null);
        model.PracticeResponse = response;
        await model.RevealPracticeAnswerCommand.ExecuteAsync(null);
        Assert.Equal(hasFeedback, !string.IsNullOrEmpty(model.PracticeFeedback));
    }

    private async Task<AppServices> CreateServicesAsync()
    {
        var library = new JsonLibraryStore(Path.Combine(root, "library.json"));
        var learning = new SqliteLearningStore(Path.Combine(root, "learning.db"));
        var services = new AppServices(library: library, learning: learning);
        var directory = Path.Combine(root, "book");
        Directory.CreateDirectory(directory);
        var book = new Notebook(Guid.NewGuid(), "Practice", "en", "zh-Hant", [], DateTimeOffset.UtcNow)
        {
            PinCards = Enumerable.Range(0, 7).Select(i => new PinCard(Guid.NewGuid(), $"word {i}")
            { Meaning = $"meaning {i}", Example = $"Use word {i} here." }).ToArray(),
        };
        await services.Notebooks.SaveAsync(directory, book);
        await library.UpsertAsync(new LibraryEntry(book.NotebookId, book.Title, directory, "en", "zh-Hant", DateTimeOffset.UtcNow));
        return services;
    }

    private static async Task<StudyLibraryViewModel> OpenAsync(AppServices services)
    {
        var model = new StudyLibraryViewModel(services, _ => Task.CompletedTask) { Page = StudyPage.Practice };
        await model.LoadAsync();
        return model;
    }

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }
}
