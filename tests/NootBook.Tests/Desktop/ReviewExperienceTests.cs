using NootBook.Application.Learning;
using NootBook.Application.Library;
using NootBook.Desktop.Services;
using NootBook.Desktop.ViewModels;
using NootBook.Domain.Notebooks;
using NootBook.Infrastructure.Persistence;
using NootBook.Package.Sqlite;

namespace NootBook.Tests.Desktop;

public sealed class ReviewExperienceTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "nootbook-review-ui-" + Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData(ReviewRating.Good, 2)]
    [InlineData(ReviewRating.Again, 7)]
    public async Task SmallRound_StopsAfterFiveRatings_AndKeepsOutstandingDueCount(ReviewRating rating, int expectedDue)
    {
        using var services = await CreateServicesAsync(7);
        var model = await OpenAsync(services);
        await model.SmallReviewCommand.ExecuteAsync(null);
        Assert.Equal(7, model.RemainingDueCount);
        for (var i = 0; i < 5; i++)
        {
            Assert.NotNull(model.ReviewCard);
            Assert.False(model.AnswerShown);
            Assert.Contains((i + 1).ToString(), model.ReviewRoundProgress);
            model.RevealAnswerCommand.Execute(null);
            await model.RateAsync(rating);
        }
        Assert.Null(model.ReviewCard);
        Assert.True(model.SmallReviewComplete);
        Assert.True(model.CanContinueReview);
        Assert.Equal(expectedDue, model.RemainingDueCount);
        Assert.Equal(UiStrings.Get("UiReviewRoundCompleteTitle"), model.ReviewEmptyTitle);
        Assert.Contains(expectedDue.ToString(), model.ReviewEmptyMessage);
        Assert.Equal(5, (await services.Learning.LoadReviewsAsync()).Count);

        // Refresh explicitly returns to the outstanding queue rather than keeping the old round closed.
        await model.RefreshQueueCommand.ExecuteAsync(null);
        Assert.NotNull(model.ReviewCard);
        Assert.False(model.SmallReviewComplete);
    }

    [Fact]
    public async Task FewerThanFiveCards_UsesActualRoundSize_AndFinishesWithoutAnotherRoundAction()
    {
        using var services = await CreateServicesAsync(2);
        var model = await OpenAsync(services);
        await model.SmallReviewCommand.ExecuteAsync(null);
        Assert.Contains("2", model.ReviewRoundProgress);
        for (var i = 0; i < 2; i++)
        {
            model.RevealAnswerCommand.Execute(null);
            await model.RateAsync(ReviewRating.Good);
        }
        Assert.True(model.SmallReviewComplete);
        Assert.False(model.HasReviewCard);
        Assert.False(model.CanContinueReview);
        Assert.Equal(0, model.RemainingDueCount);
        Assert.Equal(UiStrings.Get("UiReviewAllCompleteTitle"), model.ReviewEmptyTitle);
    }

    [Fact]
    public async Task ListeningWithoutAudio_RequiresExplicitTextFallback_AndCannotRateOrReveal()
    {
        using var services = await CreateServicesAsync(1);
        var model = await OpenAsync(services);
        var original = model.ReviewCard!.Entry.Text;
        model.Listening = true;
        Assert.True(model.NeedsReviewAudio);
        Assert.Null(model.ReviewPrompt);
        Assert.False(model.CanRevealReview);
        Assert.False(model.ShowReviewReveal);
        model.RevealAnswerCommand.Execute(null);
        Assert.False(model.AnswerShown);
        model.AnswerShown = true;
        Assert.False(model.CanRate);
        Assert.False(model.ShowReviewRatings);
        await model.RateAsync(ReviewRating.Good);
        Assert.Empty(await services.Learning.LoadReviewsAsync());

        model.UseTextReviewCommand.Execute(null);
        Assert.False(model.Listening);
        Assert.False(model.AnswerShown);
        Assert.Equal(original, model.ReviewPrompt);
        Assert.True(model.ShowReviewReveal);
        model.RevealAnswerCommand.Execute(null);
        Assert.True(model.ShowReviewRatings);
        await model.RateAsync(ReviewRating.Good);
        Assert.Single(await services.Learning.LoadReviewsAsync());
    }

    [Fact]
    public async Task LegacyPause_DoesNotExcludePinnedCardOrChangeItsNote()
    {
        using var services = await CreateServicesAsync(0);
        var model = await OpenAsync(services);
        Assert.Equal(UiStrings.Get("UiReviewNoPinsTitle"), model.ReviewEmptyTitle);
        Assert.False(model.HasReviewCard);
        Assert.False(model.CanContinueReview);

        var entry = Assert.Single(await services.Library.ListAsync());
        var notebook = (await services.Notebooks.LoadAsync(entry.Directory))!;
        var card = notebook.PinCards[0];
        await services.Learning.SetCardPinnedAsync(notebook.NotebookId, card.Id, true);
        await services.Learning.SetReviewPausedAsync(notebook.NotebookId, card.Id, true);
        await services.Learning.SaveCardNoteAsync(notebook.NotebookId, card.Id, "Keep my note");
        await model.RefreshQueueCommand.ExecuteAsync(null);
        Assert.Equal(1, model.RemainingDueCount);
        Assert.Equal(card.Id, model.ReviewCard?.Entry.ItemId);
        Assert.Equal("Keep my note", (await services.Learning.LoadCardNoteAsync(notebook.NotebookId, card.Id))!.Note);
        model.AnswerShown = true;
        await model.RateAsync(ReviewRating.Good);
        Assert.Single(await services.Learning.LoadReviewsAsync());
    }

    [Fact]
    public async Task UnscheduledPin_StaysInCollectionButLeavesReviewQueue()
    {
        using var services = await CreateServicesAsync(2);
        var review = await OpenAsync(services);
        Assert.Equal(2, review.RemainingDueCount);

        var pins = new StudyLibraryViewModel(services, _ => Task.CompletedTask) { Page = StudyPage.Pins };
        await pins.LoadAsync();
        Assert.Equal(2, pins.MyPins.Count);
        var first = pins.SelectedPin!;
        Assert.True(pins.SelectedPinReviewScheduled);
        pins.SelectedPinReviewScheduled = false;
        await WaitForAsync(async () => !Assert.Single(await services.Learning.LoadMyPinsAsync([first.Entry.NotebookId]),
            pin => pin.CardId == first.Entry.ItemId).IsReviewScheduled);

        await review.RefreshQueueCommand.ExecuteAsync(null);
        Assert.Equal(1, review.RemainingDueCount);
        Assert.NotEqual(first.Entry.ItemId, review.ReviewCard?.Entry.ItemId);
        Assert.Equal(2, review.MyPins.Count);

        await pins.LoadAsync();
        pins.SelectedPin = pins.MyPins.Single(item => item.Entry.ItemId == first.Entry.ItemId);
        Assert.False(pins.SelectedPinReviewScheduled);
        pins.SelectedPinReviewScheduled = true;
        await WaitForAsync(async () => (await services.Learning.LoadMyPinsAsync([first.Entry.NotebookId])).All(pin => pin.IsReviewScheduled));
        await review.RefreshQueueCommand.ExecuteAsync(null);
        Assert.Equal(2, review.RemainingDueCount);
    }

    [Fact]
    public async Task PinNote_SavesAutomaticallyAndWhenSwitchingCards()
    {
        using var services = await CreateServicesAsync(2);
        var pins = new StudyLibraryViewModel(services, _ => Task.CompletedTask) { Page = StudyPage.Pins };
        await pins.LoadAsync();
        var first = pins.SelectedPin!.Entry;
        await WaitForAsync(() => Task.FromResult(pins.PinNoteReady));
        pins.PinNote = "typed";
        await WaitForAsync(async () => (await services.Learning.LoadCardNoteAsync(first.NotebookId, first.ItemId))?.Note == "typed");
        Assert.Equal(UiStrings.Get("UiNoteAutosaved"), pins.PinNoteStatus);

        pins.PinNote = "switched before the delay";
        pins.SelectedPin = pins.MyPins.Single(item => item.Entry.ItemId != first.ItemId);
        await WaitForAsync(async () =>
            (await services.Learning.LoadCardNoteAsync(first.NotebookId, first.ItemId))?.Note == "switched before the delay");
    }

    [Fact]
    public async Task PinSearch_FiltersListAndMarksUnscheduledRows()
    {
        using var services = await CreateServicesAsync(2);
        var pins = new StudyLibraryViewModel(services, _ => Task.CompletedTask) { Page = StudyPage.Pins };
        await pins.LoadAsync();
        Assert.Equal(2, pins.VisiblePins.Count);
        var first = pins.SelectedPin!;
        Assert.Same(first, pins.SelectedPinRow?.Result);

        pins.SelectedPinReviewScheduled = false;
        await WaitForAsync(() => Task.FromResult(!pins.VisiblePins.Single(row => ReferenceEquals(row.Result, first)).IsReviewScheduled));

        pins.PinSearch = "no card has this text";
        Assert.Empty(pins.VisiblePins);
        Assert.True(pins.HasNoMatchingPins);
        pins.PinSearch = first.Entry.Text;
        Assert.Contains(pins.VisiblePins, row => ReferenceEquals(row.Result, first));
        Assert.False(pins.HasNoMatchingPins);
    }

    private static async Task WaitForAsync(Func<Task<bool>> condition)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            if (await condition())
                return;
            await Task.Delay(50);
        }
        Assert.Fail("The condition was not met in time.");
    }

    private async Task<AppServices> CreateServicesAsync(int pins)
    {
        var library = new JsonLibraryStore(Path.Combine(root, "library.json"));
        var services = new AppServices(library: library, learning: new SqliteLearningStore(Path.Combine(root, "learning.db")));
        var directory = Path.Combine(root, "book");
        Directory.CreateDirectory(directory);
        var book = new Notebook(Guid.NewGuid(), "Review", "en", "zh-Hant", [], DateTimeOffset.UtcNow)
        {
            PinCards = Enumerable.Range(0, Math.Max(1, pins)).Select(i => new PinCard(Guid.NewGuid(), $"word {i}")
            { Meaning = $"meaning {i}" }).ToArray(),
        };
        await services.Notebooks.SaveAsync(directory, book);
        await library.UpsertAsync(new LibraryEntry(book.NotebookId, book.Title, directory, "en", "zh-Hant", DateTimeOffset.UtcNow));
        foreach (var card in book.PinCards.Take(pins))
            await services.Learning.SetCardPinnedAsync(book.NotebookId, card.Id, true);
        return services;
    }

    private static async Task<StudyLibraryViewModel> OpenAsync(AppServices services)
    {
        var model = new StudyLibraryViewModel(services, _ => Task.CompletedTask) { Page = StudyPage.Review };
        await model.LoadAsync();
        return model;
    }

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }
}
