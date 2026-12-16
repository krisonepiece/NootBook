using System.Net;
using System.Text.Json;
using NootBook.Application.Analysis;
using NootBook.Application.Common;
using NootBook.Application.Notebooks.BuildNotebook;
using NootBook.Application.Persistence;
using NootBook.Desktop.Services;
using NootBook.Desktop.ViewModels;
using NootBook.Domain.Dialogues;
using NootBook.Domain.Notebooks;
using NootBook.Infrastructure.Analysis;
using NootBook.Infrastructure.Persistence;
using NootBook.Infrastructure.Subtitles;
using NootBook.Package.Sqlite;
using NootBook.Tests.Fakes;

namespace NootBook.Tests.Desktop;

public sealed class NotebookViewModelTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "nootbook-vm-" + Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AdoptSuggestions_MarksSavedWordFormsAndPreventsDuplicates(bool batch)
    {
        Directory.CreateDirectory(root);
        var first = new Dialogue(Guid.NewGuid(), TimeSpan.Zero, TimeSpan.FromSeconds(1), "She walks home.", null);
        var second = new Dialogue(Guid.NewGuid(), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), "I walked home yesterday.", null);
        var notebook = new Notebook(Guid.NewGuid(), "Words", "en", "zh-Hant",
            [WithCards(first, new LearningCard("word", "walks", "走路", "現在式", null, "She walks home.", 0) { DictionaryForm = "walk" }),
             WithCards(second, new LearningCard("word", "walked", "走路", "過去式", null, "I walked home.", 0) { DictionaryForm = "WALK" },
                new LearningCard("phrase", "walked home", "走回家", "描述路程", null, "I walked home.", 0))], DateTimeOffset.UnixEpoch);
        var repository = new SqliteNotebookRepository();
        await repository.SaveAsync(root, notebook);
        var editor = new NotebookViewModel(root, notebook, repository, new JsonWorkStore(), new SilentPlayer(),
            () => throw new InvalidOperationException("No analysis should be required to adopt a suggestion."));

        await editor.AdoptSuggestionsAsync(editor.VisibleLearningCards.Take(batch ? 2 : 1).ToArray());

        var word = Assert.Single(editor.SavedCards);
        Assert.Equal("walks", word.Text);
        Assert.Equal("walk", word.DictionaryForm);
        Assert.Equal("走路", word.Meaning);
        Assert.Equal(first.Id, Assert.Single(word.SourceIds));
        Assert.Equal(NotebookViewModel.PinCardsTabIndex, editor.SelectedTab);
        Assert.True(editor.HasAiSuggestions);
        Assert.Equal(new[] { true, true, false }, editor.VisibleLearningCards.Select(item => item.IsSaved));

        var revision = editor.Snapshot.Revision;
        await editor.AdoptSuggestionsAsync([editor.VisibleLearningCards[1]]);
        Assert.False(await editor.SavePinCardAsync(editor.DraftFromSuggestion(editor.VisibleLearningCards[1]),
            verifySource: true, fromSuggestion: true));
        Assert.Equal(revision, editor.Snapshot.Revision);
        Assert.Single((await repository.LoadAsync(root))!.PinCards);

        await editor.AdoptSuggestionsAsync(editor.VisibleLearningCards.Skip(1).ToArray());
        Assert.Equal(2, editor.SavedCards.Count);
        Assert.All(editor.VisibleLearningCards, item => Assert.True(item.IsSaved));
        Assert.True(await editor.DeletePinCardAsync(word));
        Assert.Equal(new[] { false, false, true }, editor.VisibleLearningCards.Select(item => item.IsSaved));

        static Dialogue WithCards(Dialogue line, params LearningCard[] cards) => line with
        {
            Analysis = new("Analysis", [])
            {
                Cards = cards.Select(card => card with { SourceFingerprint = LearningCardSources.Fingerprint([line]) }).ToArray(),
            },
        };
    }

    [Fact]
    public void SavedCardFilters_CombineKindAndLevelAndKeepSelectionWhenStillVisible()
    {
        var word = new PinCard(Guid.NewGuid(), "drive") { Kind = "word", Level = " b1 " };
        var phrase = new PinCard(Guid.NewGuid(), "drive away") { Level = "B1" };
        var sentence = new PinCard(Guid.NewGuid(), "She drives to work.") { Kind = "sentence" };
        var notebook = new Notebook(Guid.NewGuid(), "Cards", "en", "zh-Hant", [], DateTimeOffset.UnixEpoch)
        {
            PinCards = [word, phrase, sentence],
        };
        var editor = new NotebookViewModel(root, notebook, new SqliteNotebookRepository(), new JsonWorkStore(),
            new SilentPlayer(), () => throw new InvalidOperationException());
        editor.SelectedSavedCard = phrase;

        editor.SavedCardLevelIndex = 3;
        Assert.Equal(new[] { word, phrase }, editor.VisibleSavedCards);
        Assert.Equal(phrase, editor.SelectedSavedCard);
        editor.SavedCardKindIndex = 1;
        Assert.Equal(word, Assert.Single(editor.VisibleSavedCards));
        Assert.Equal(word, editor.SelectedSavedCard);

        editor.SavedCardLevelIndex = editor.SavedCardLevels.Count - 1;
        Assert.True(editor.HasNoMatchingSavedCards);
        Assert.Null(editor.SelectedSavedCard);
        editor.SavedCardKindIndex = 3;
        Assert.Equal(sentence, Assert.Single(editor.VisibleSavedCards));
        Assert.False(editor.HasNoMatchingSavedCards);

        editor.ResetSavedCardFiltersCommand.Execute(null);
        Assert.Equal(3, editor.VisibleSavedCards.Count);
        Assert.Equal(sentence, editor.SelectedSavedCard);
    }

    [Fact]
    public async Task RebuildCommand_DisplaysCurrentInputAndSavedCardsDuringRun_AndRestoresAfterFailure()
    {
        Directory.CreateDirectory(root);
        var source = Path.Combine(root, "source.srt");
        var target = Path.Combine(root, "target.srt");
        await File.WriteAllTextAsync(source, "1\n00:00:00,000 --> 00:00:01,000\nFirst line\n\n2\n00:00:02,000 --> 00:00:03,000\nSecond line");
        await File.WriteAllTextAsync(target, "1\n00:00:00,000 --> 00:00:01,000\n第一句\n\n2\n00:00:02,000 --> 00:00:03,000\n第二句");
        var work = Path.Combine(root, "work");
        var request = new BuildNotebookRequest(new(source, "en"), new(target, "zh-Hant"), "Synthetic", work) { BatchSize = 1 };
        var repository = new SqliteNotebookRepository();
        var store = new JsonWorkStore();
        var analyzer = new PausingAnalyzer();
        BuildNotebookHandler Handler() => new(new SrtSubtitleParser(), analyzer, store, repository, new NeverProbe(), new NeverExtractor());
        await Handler().PrepareAsync(request);
        var saved = await repository.LoadAsync(work);
        Assert.NotNull(saved);
        Assert.Equal(0, analyzer.Calls);

        var editor = new NotebookViewModel(work, saved, repository, store, new SilentPlayer(), Handler);
        var run = editor.RebuildCommand.ExecuteAsync(null);
        try
        {
            await analyzer.SecondRequest.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(editor.IsBusy);
            Assert.Contains("第 2/2 批", editor.CurrentBatchLabel);
            Assert.Contains("前文  First line", editor.CurrentBatchInput);
            Assert.Contains("2  Second line", editor.CurrentBatchInput);
            Assert.Contains("第二句", editor.CurrentBatchInput);
            Assert.Equal(new[] { "First line", "line" }, editor.LearningCards.Select(card => card.Card.Quote));
            Assert.Single((await store.LoadAsync(work))!.Analyses);
        }
        finally
        {
            analyzer.Release.TrySetResult();
            await run;
        }

        Assert.Contains("Synthetic failure", editor.Message);
        Assert.Equal(new[] { "First line", "line" }, editor.LearningCards.Select(card => card.Card.Quote));

        // Opening a legacy interrupted folder can recover it even when the old build never created notebook.db.
        File.Delete(Path.Combine(work, WorkDirectoryLayout.NotebookDatabase));
        var checkpoint = (await store.LoadAsync(work))!;
        checkpoint.AnalysisProvider = null;
        await store.SaveAsync(work, checkpoint);
        using var services = new AppServices(new MemoryAiConfigurationStore(), new JsonLibraryStore(Path.Combine(root, "library.json")));
        var shell = new MainWindowViewModel(services);
        await shell.OpenFolderAsync(work);
        var reopened = Assert.IsType<NotebookViewModel>(shell.CurrentPage);
        Assert.Equal(NotebookViewModel.PinCardsTabIndex, reopened.SelectedTab);
        Assert.True(reopened.HasAiSuggestions);
        Assert.Equal(saved.NotebookId, Assert.Single(shell.Notebooks).NotebookId);
        Assert.Equal(new[] { "First line", "line" }, reopened.LearningCards.Select(card => card.Card.Quote));

        // Suggestions can come from the work checkpoint before analysis is committed to notebook.db.
        var draft = reopened.DraftFromSuggestion(reopened.LearningCards[0]);
        Assert.True(await reopened.SavePinCardAsync(draft, verifySource: true));
        Assert.Equal(draft.Id, Assert.Single(reopened.SavedCards).Id);
        Assert.Contains(reopened.VisibleLearningCards, item => item.Card.Quote == "line");
        await reopened.AdoptSuggestionsAsync([reopened.LearningCards[1]]);
        Assert.Equal(2, reopened.SavedCards.Count);
        Assert.Equal(2, reopened.VisibleLearningCards.Count);
        await reopened.UndoCommand.ExecuteAsync(null);
        Assert.Single(reopened.SavedCards);
        Assert.Equal(2, reopened.VisibleLearningCards.Count);
        await reopened.RedoCommand.ExecuteAsync(null);
        Assert.Equal(2, reopened.SavedCards.Count);
        Assert.Equal(2, reopened.VisibleLearningCards.Count);

        var resumed = await Handler().HandleAsync(request);
        Assert.Equal(1, resumed.Summary.CachedAnalysisBatches);
        Assert.Equal(3, analyzer.Calls);
        Assert.Equal(new[] { 2, 1 }, resumed.Notebook.Dialogues.Select(d => d.Analysis!.Cards!.Count));
    }

    [Fact]
    public async Task SaveCommand_EditedTranslation_PersistsAndSurvivesRebuild()
    {
        var (viewModel, repository, work) = await OpenAsync();
        viewModel.Selected = viewModel.VisibleDialogues[0];
        viewModel.EditTranslation = "人工定稿";

        await viewModel.SaveCommand.ExecuteAsync(null);
        await viewModel.RebuildCommand.ExecuteAsync(null);

        Assert.Equal("人工定稿", viewModel.VisibleDialogues[0].Dialogue.Translation);
        var stored = (await repository.LoadAsync(work))!.Dialogues[0];
        Assert.Equal(AlignmentStatus.Reviewed, stored.AlignmentStatus);
        Assert.Equal("人工定稿", stored.Translation);
    }

    [Fact]
    public async Task EditsSaveAutomaticallyWhenAnotherLineIsSelectedWithoutConfirming()
    {
        var (viewModel, repository, work) = await OpenAsync();
        viewModel.Selected = viewModel.VisibleDialogues[0];
        var id = viewModel.Selected.Dialogue.Id;
        viewModel.EditOriginal = "Edited line";

        viewModel.Selected = viewModel.VisibleDialogues[1];
        Assert.True(await viewModel.FlushEditsAsync());

        var stored = (await repository.LoadAsync(work))!.Dialogues.Single(d => d.Id == id);
        Assert.Equal("Edited line", stored.OriginalText);
        Assert.Equal(AlignmentStatus.Matched, stored.AlignmentStatus);
        Assert.Equal(viewModel.VisibleDialogues[1].Dialogue.Id, viewModel.Selected!.Dialogue.Id);
    }

    [Fact]
    public async Task FlushEditsSavesTheSelectedLine()
    {
        var (viewModel, repository, work) = await OpenAsync();
        viewModel.Selected = viewModel.VisibleDialogues[0];
        viewModel.EditTranslation = "自動儲存";

        Assert.True(await viewModel.FlushEditsAsync());

        Assert.Equal("自動儲存", (await repository.LoadAsync(work))!.Dialogues[0].Translation);
    }

    [Fact]
    public async Task SaveCommand_InvalidTime_ShowsMessageWithoutSaving()
    {
        var (viewModel, repository, work) = await OpenAsync();
        viewModel.Selected = viewModel.VisibleDialogues[0];
        viewModel.EditEnd = "not a time";

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.StartsWith("無法儲存", viewModel.Message);
        Assert.Equal(AlignmentStatus.Matched, (await repository.LoadAsync(work))!.Dialogues[0].AlignmentStatus);
    }

    [Fact]
    public async Task Expressions_ManualCuration_UsesPersistenceHistoryAndSurvivesRebuild()
    {
        var (viewModel, repository, work) = await OpenAsync();
        var manager = viewModel.Expressions;
        manager.Quote = "Hello";
        manager.DictionaryForm = "hello";
        manager.Meaning = "問候";
        await manager.SaveCommand.ExecuteAsync(null);

        var entry = Assert.Single((await repository.LoadAsync(work))!.Expressions);
        Assert.NotNull(manager.Selected?.Saved);
        manager.Meaning = "修訂問候";
        await manager.SaveCommand.ExecuteAsync(null);
        Assert.Equal(entry.Id, Assert.Single((await repository.LoadAsync(work))!.Expressions).Id);
        await viewModel.UndoCommand.ExecuteAsync(null);
        Assert.Equal("問候", (await repository.LoadAsync(work))!.Expressions[0].Meaning);
        await viewModel.RedoCommand.ExecuteAsync(null);
        await viewModel.RebuildCommand.ExecuteAsync(null);
        Assert.Equal("修訂問候", (await repository.LoadAsync(work))!.Expressions[0].Meaning);

        manager.Selected = Assert.Single(manager.Items, i => i.Saved is not null);
        manager.RequestDeleteCommand.Execute(null);
        await manager.ConfirmDeleteCommand.ExecuteAsync(null);
        Assert.Empty((await repository.LoadAsync(work))!.Expressions);
        await viewModel.UndoCommand.ExecuteAsync(null);
        Assert.Equal(entry.Id, Assert.Single((await repository.LoadAsync(work))!.Expressions).Id);
    }

    [Fact]
    public async Task Expressions_FailedBuildCache_IsVisibleAndCanBeAdoptedWithoutCommittingAiAnalysis()
    {
        var (viewModel, repository, work) = await OpenAsync();
        var source = viewModel.VisibleDialogues[0].Dialogue;
        var store = new JsonWorkStore();
        var state = (await store.LoadAsync(work))!;
        state.Status = WorkStatus.Failed;
        state.Analyses["synthetic-partial"] = [new(source.Id, new("Sentence-level draft", ["Hello"]))];
        state.AnalysisBatches["synthetic-partial"] = new("gemini:synthetic:prompt-v1",
            new() { [source.Id] = Sha256.OfText(source.OriginalText) });
        await store.SaveAsync(work, state);

        await viewModel.Expressions.RefreshAsync();
        var row = Assert.Single(viewModel.Expressions.Items);
        Assert.Contains("gemini:synthetic", row.DraftDetails);
        viewModel.Expressions.Selected = row;
        Assert.Equal("", viewModel.Expressions.Meaning);
        await viewModel.Expressions.SaveCommand.ExecuteAsync(null);

        var saved = (await repository.LoadAsync(work))!;
        Assert.Equal("Hello", Assert.Single(saved.Expressions).Quote);
        Assert.Empty(saved.Dialogues[0].Analysis!.Expressions);
        Assert.Single((await store.LoadAsync(work))!.Analyses["synthetic-partial"]);
        Assert.DoesNotContain(viewModel.Expressions.Items, i => i.Candidate is not null);
    }


    [Fact]
    public async Task Expressions_DirtyDialogueAndStaleRevision_DoNotOverwriteExistingData()
    {
        var (viewModel, repository, work) = await OpenAsync();
        viewModel.Selected = viewModel.VisibleDialogues[0];
        viewModel.EditTranslation = "尚未儲存";
        var manager = viewModel.Expressions;
        manager.Quote = "Hello";
        await manager.SaveCommand.ExecuteAsync(null);
        Assert.Contains("請先儲存台詞", viewModel.Message);
        Assert.Equal("尚未儲存", viewModel.EditTranslation);
        Assert.Empty((await repository.LoadAsync(work))!.Expressions);

        viewModel.EditTranslation = viewModel.Selected.Dialogue.Translation!;
        var old = (await repository.LoadAsync(work))!;
        await repository.EditAsync(work, old.Revision, n => n.SaveExpression(null, n.Dialogues[1].Id, "night", null, "其他視窗"));
        await manager.SaveCommand.ExecuteAsync(null);
        Assert.Contains("changed in another window", viewModel.Message);
        Assert.True(manager.HasUnsavedChanges);
        Assert.Equal("其他視窗", Assert.Single((await repository.LoadAsync(work))!.Expressions).Meaning);
    }

    [Fact]
    public async Task Expressions_SearchAndSourceNavigation_WorkAcrossDialogueFilter()
    {
        var (viewModel, _, _) = await OpenAsync();
        var manager = viewModel.Expressions;
        manager.Source = manager.Sources[1];
        manager.Quote = "night";
        manager.Meaning = "夜晚";
        await manager.SaveCommand.ExecuteAsync(null);
        manager.Search = "夜晚";
        manager.Selected = Assert.Single(manager.Items);
        var id = manager.Selected.Key.DialogueId;
        viewModel.OnlyNeedsReview = true;
        Assert.Empty(viewModel.VisibleDialogues);
        viewModel.SelectedTab = NotebookViewModel.PinCardsTabIndex;

        manager.GoToSourceCommand.Execute(null);

        Assert.False(viewModel.OnlyNeedsReview);
        Assert.Equal(id, viewModel.Selected!.Dialogue.Id);
        Assert.Equal(NotebookViewModel.SubtitlesTabIndex, viewModel.SelectedTab);
    }

    [Fact]
    public async Task ConfirmDeleteCommand_SelectedLine_RemainsDeletedAfterReopenAndRepeatedRebuild()
    {
        var (viewModel, repository, work) = await OpenAsync();
        viewModel.Selected = viewModel.VisibleDialogues[0];
        var deletedId = viewModel.Selected.Dialogue.Id;
        var remainingId = viewModel.VisibleDialogues[1].Dialogue.Id;

        viewModel.RequestDeleteCommand.Execute(null);
        await viewModel.ConfirmDeleteCommand.ExecuteAsync(null);

        var remaining = Assert.Single(viewModel.VisibleDialogues);
        Assert.Equal(remainingId, remaining.Dialogue.Id);
        Assert.Equal(1, remaining.Number);
        Assert.Same(remaining, viewModel.Selected);
        Assert.False(viewModel.IsDeleteConfirmationVisible);
        var reopened = (await repository.LoadAsync(work))!;
        Assert.Single(reopened.Dialogues);
        Assert.Contains(deletedId, reopened.DeletedDialogueIds);

        viewModel.EditTranslation = "保留這句的人工修訂";
        await viewModel.SaveCommand.ExecuteAsync(null);
        await viewModel.RebuildCommand.ExecuteAsync(null);
        await viewModel.RebuildCommand.ExecuteAsync(null);

        Assert.Equal("保留這句的人工修訂", Assert.Single(viewModel.VisibleDialogues).Dialogue.Translation);
        Assert.Contains(deletedId, (await repository.LoadAsync(work))!.DeletedDialogueIds);
    }

    [Fact]
    public async Task CancelDeleteCommand_PendingDeletion_KeepsDialogue()
    {
        var (viewModel, repository, work) = await OpenAsync();
        viewModel.Selected = viewModel.VisibleDialogues[0];

        Assert.False(viewModel.ConfirmDeleteCommand.CanExecute(null));
        viewModel.RequestDeleteCommand.Execute(null);
        Assert.True(viewModel.IsDeleteConfirmationVisible);
        viewModel.CancelDeleteCommand.Execute(null);
        await viewModel.ConfirmDeleteCommand.ExecuteAsync(null);

        Assert.False(viewModel.IsDeleteConfirmationVisible);
        Assert.Equal(2, viewModel.VisibleDialogues.Count);
        Assert.Empty((await repository.LoadAsync(work))!.DeletedDialogueIds);
    }

    [Fact]
    public async Task ConfirmDeleteCommand_AllLinesDeleted_RebuildsEmptyNotebook()
    {
        var (viewModel, repository, work) = await OpenAsync();
        viewModel.Selected = viewModel.VisibleDialogues[0];
        for (var i = 0; i < 2; i++)
        {
            viewModel.RequestDeleteCommand.Execute(null);
            await viewModel.ConfirmDeleteCommand.ExecuteAsync(null);
        }

        Assert.Null(viewModel.Selected);
        Assert.False(viewModel.RequestDeleteCommand.CanExecute(null));
        await viewModel.UndoCommand.ExecuteAsync(null);
        Assert.Single(viewModel.VisibleDialogues);
        await viewModel.RedoCommand.ExecuteAsync(null);
        Assert.Empty(viewModel.VisibleDialogues);
        await viewModel.RebuildCommand.ExecuteAsync(null);

        Assert.StartsWith("完成", viewModel.Message);
        Assert.Empty(viewModel.VisibleDialogues);
        var notebook = (await repository.LoadAsync(work))!;
        Assert.Empty(notebook.Dialogues);
        Assert.Equal(2, notebook.DeletedDialogueIds.Count);
    }

    [Fact]
    public async Task ConfirmDeleteCommand_WorkDirectoryLocked_ShowsErrorAndKeepsDialogue()
    {
        var (viewModel, repository, work) = await OpenAsync();
        viewModel.Selected = viewModel.VisibleDialogues[0];
        using var workLock = new FileStream(
            Path.Combine(work, WorkDirectoryLayout.Lock), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        viewModel.RequestDeleteCommand.Execute(null);

        await viewModel.ConfirmDeleteCommand.ExecuteAsync(null);

        Assert.StartsWith("無法刪除", viewModel.Message);
        Assert.False(viewModel.IsBusy);
        Assert.Equal(2, viewModel.VisibleDialogues.Count);
        Assert.Equal(2, (await repository.LoadAsync(work))!.Dialogues.Count);
    }

    [Fact]
    public async Task RequestDeleteCommand_SelectionChangedOrBusy_RequiresFreshConfirmation()
    {
        var (viewModel, _, _) = await OpenAsync();
        viewModel.Selected = viewModel.VisibleDialogues[0];
        viewModel.RequestDeleteCommand.Execute(null);
        viewModel.Selected = viewModel.VisibleDialogues[1];

        Assert.False(viewModel.IsDeleteConfirmationVisible);
        Assert.False(viewModel.ConfirmDeleteCommand.CanExecute(null));
        viewModel.IsBusy = true;
        Assert.False(viewModel.RequestDeleteCommand.CanExecute(null));
        Assert.False(viewModel.SaveCommand.CanExecute(null));
    }

    [Fact]
    public async Task ApplyAlignmentCommand_LowOverlapCandidate_PersistsExplicitLinksAcrossUndoRedoAndRebuild()
    {
        var (viewModel, repository, work) = await OpenAsync(misaligned: true);
        viewModel.Selected = viewModel.VisibleDialogues[0];
        Assert.Equal(AlignmentStatus.Unmatched, viewModel.Selected.Dialogue.AlignmentStatus);
        Assert.NotEmpty(viewModel.NearbySources);
        viewModel.TranslationCandidates.Single(c => c.Cue.Sequence == 1).IsSelected = true;

        await viewModel.ApplyAlignmentCommand.ExecuteAsync(null);

        Assert.Equal("你好", viewModel.VisibleDialogues[0].TranslationText);
        Assert.Equal([1], viewModel.VisibleDialogues[0].Dialogue.TranslationCueSequences);
        await viewModel.UndoCommand.ExecuteAsync(null);
        Assert.Null(viewModel.VisibleDialogues[0].Dialogue.Translation);
        await viewModel.RedoCommand.ExecuteAsync(null);
        await viewModel.RebuildCommand.ExecuteAsync(null);

        var stored = (await repository.LoadAsync(work))!.Dialogues[0];
        Assert.Equal("你好", stored.Translation);
        Assert.Equal(AlignmentStatus.Reviewed, stored.AlignmentStatus);
        Assert.Equal([1], stored.TranslationCueSequences);
        Assert.False(viewModel.UndoCommand.CanExecute(null));
    }

    [Fact]
    public async Task ConfirmSplitCommand_ValidInput_PreservesNewIdsAcrossUndoRedoAndRepeatedRebuild()
    {
        var (viewModel, repository, work) = await OpenAsync();
        viewModel.Selected = viewModel.VisibleDialogues[0];
        var originalId = viewModel.Selected.Dialogue.Id;
        viewModel.RequestSplitCommand.Execute(null);
        viewModel.SplitTime = "00:00:01.500";
        viewModel.SplitFirstText = "Hello";
        viewModel.SplitSecondText = "there";

        await viewModel.ConfirmSplitCommand.ExecuteAsync(null);

        Assert.Equal(3, viewModel.VisibleDialogues.Count);
        var splitIds = viewModel.VisibleDialogues.Take(2).Select(d => d.Dialogue.Id).ToArray();
        Assert.DoesNotContain(originalId, splitIds);
        Assert.False(viewModel.IsSplitVisible);
        await viewModel.UndoCommand.ExecuteAsync(null);
        Assert.Equal(originalId, viewModel.VisibleDialogues[0].Dialogue.Id);
        Assert.Equal(2, viewModel.VisibleDialogues.Count);
        await viewModel.RedoCommand.ExecuteAsync(null);
        Assert.Equal(splitIds, viewModel.VisibleDialogues.Take(2).Select(d => d.Dialogue.Id));
        await viewModel.RebuildCommand.ExecuteAsync(null);
        await viewModel.RebuildCommand.ExecuteAsync(null);

        Assert.Equal(3, viewModel.VisibleDialogues.Count);
        var stored = (await repository.LoadAsync(work))!;
        Assert.Equal(splitIds, stored.Dialogues.Take(2).Select(d => d.Id));
        Assert.Equal(splitIds.Order(), stored.ManualDialogueIds.Order());
        Assert.Contains(originalId, stored.DeletedDialogueIds);
    }

    [Fact]
    public async Task ConfirmMergeCommand_FilterHidesNextLine_MergesActualNeighbourAndSupportsUndo()
    {
        var (viewModel, repository, work) = await OpenAsync(firstNeedsReview: true);
        viewModel.OnlyNeedsReview = true;
        viewModel.Selected = Assert.Single(viewModel.VisibleDialogues);
        viewModel.RequestMergeCommand.Execute(null);
        Assert.Equal("Good night", viewModel.MergePreview);

        await viewModel.ConfirmMergeCommand.ExecuteAsync(null);

        Assert.Equal("Hello there Good night", Assert.Single(viewModel.VisibleDialogues).OriginalText);
        await viewModel.UndoCommand.ExecuteAsync(null);
        Assert.Equal("Hello there", Assert.Single(viewModel.VisibleDialogues).OriginalText);
        Assert.Equal(2, (await repository.LoadAsync(work))!.Dialogues.Count);
        await viewModel.RedoCommand.ExecuteAsync(null);
        await viewModel.RebuildCommand.ExecuteAsync(null);
        Assert.Single((await repository.LoadAsync(work))!.Dialogues);
    }

    [Fact]
    public async Task ConfirmSplitCommand_InvalidBoundary_ShowsErrorWithoutChangingNotebookOrHistory()
    {
        var (viewModel, repository, work) = await OpenAsync();
        viewModel.Selected = viewModel.VisibleDialogues[0];
        viewModel.RequestSplitCommand.Execute(null);
        viewModel.SplitTime = "00:00:01.000";
        viewModel.SplitFirstText = "Hello";
        viewModel.SplitSecondText = "there";

        await viewModel.ConfirmSplitCommand.ExecuteAsync(null);

        Assert.StartsWith("無法拆分", viewModel.Message);
        Assert.Equal(2, viewModel.VisibleDialogues.Count);
        Assert.False(viewModel.UndoCommand.CanExecute(null));
        Assert.Empty((await repository.LoadAsync(work))!.ManualDialogueIds);
    }

    [Fact]
    public async Task UndoCommand_ExternalEdit_RefusesToOverwriteNewerRevision()
    {
        var (viewModel, repository, work) = await OpenAsync();
        viewModel.Selected = viewModel.VisibleDialogues[0];
        viewModel.EditTranslation = "本視窗修訂";
        await viewModel.SaveCommand.ExecuteAsync(null);
        var external = (await repository.LoadAsync(work))!.Dialogues[1];
        await repository.UpdateDialogueAsync(work, external.Edit(external.Start, external.End, external.OriginalText, "另一視窗修訂"));

        await viewModel.UndoCommand.ExecuteAsync(null);

        Assert.StartsWith("無法復原／重做", viewModel.Message);
        Assert.True(viewModel.UndoCommand.CanExecute(null));
        var stored = (await repository.LoadAsync(work))!;
        Assert.Equal("本視窗修訂", stored.Dialogues[0].Translation);
        Assert.Equal("另一視窗修訂", stored.Dialogues[1].Translation);
    }

    [Fact]
    public async Task LoadSubtitleSourcesAsync_MissingFile_DisablesCandidatesButKeepsEditorUsable()
    {
        var (viewModel, _, work) = await OpenAsync();
        viewModel.Selected = viewModel.VisibleDialogues[0];
        File.Delete(Path.Combine(work, WorkDirectoryLayout.SubtitleSources));

        await viewModel.LoadSubtitleSourcesAsync();

        Assert.StartsWith("無法載入字幕候選", viewModel.AlignmentMessage);
        Assert.Empty(viewModel.TranslationCandidates);
        Assert.True(viewModel.SaveCommand.CanExecute(null));
        viewModel.EditTranslation = "未儲存";
        viewModel.RequestSplitCommand.Execute(null);
        Assert.False(viewModel.IsSplitVisible);
        Assert.StartsWith("請先儲存", viewModel.Message);
    }

    [Fact]
    public async Task DirectTranslation_PreviewsInOneRequestAndCanUndoTheAppliedTranslation()
    {
        var settings = new MemoryAiConfigurationStore { Value = new("synthetic-model", "synthetic-key", provider: AiProvider.OpenAI) };
        using var handler = new DirectTranslationHandler();
        using var client = new HttpClient(handler, disposeHandler: false);
        var analysis = new AnalysisRunViewModel(new AiAnalyzerFactory(settings, client), settings,
            _ => throw new InvalidOperationException("Translation does not build a notebook."), "Synthetic");
        var (editor, repository, work) = await OpenAsync(firstNeedsReview: true, analysis: analysis);
        var profile = Assert.Single(await analysis.ListProfilesAsync(CancellationToken.None));
        var original = editor.Snapshot;

        var draft = await editor.PreviewTranslationRepairAsync(profile, profile.Model, false, null, new Progress<int>(),
            CancellationToken.None, directTranslation: true);

        Assert.Equal(1, handler.Calls);
        Assert.Equal(1, draft.Preview.Requested);
        var change = Assert.Single(draft.Preview.Changes);
        Assert.Equal("哈囉", change.After.Translation);
        Assert.Empty(change.After.TranslationCueSequences);
        Assert.Equal(original.Revision, (await repository.LoadAsync(work))!.Revision);

        Assert.True(await editor.ApplyTranslationRepairAsync(draft));
        var applied = (await repository.LoadAsync(work))!;
        Assert.Equal("哈囉", applied.Dialogues[0].Translation);
        Assert.Equal(original.Dialogues[0].Range, applied.Dialogues[0].Range);
        Assert.Equal(original.Dialogues[1].Translation, applied.Dialogues[1].Translation);

        await editor.UndoCommand.ExecuteAsync(null);
        var restored = (await repository.LoadAsync(work))!;
        Assert.Equal(original.Dialogues[0].Translation, restored.Dialogues[0].Translation);
        Assert.Equal(original.Dialogues[0].AlignmentStatus, restored.Dialogues[0].AlignmentStatus);
        Assert.Equal(original.Dialogues[0].TranslationCueSequences, restored.Dialogues[0].TranslationCueSequences);
    }

    [Fact]
    public async Task RebuildCommand_SavedKey_UsesGeminiForExistingOfflineNotebook()
    {
        var settings = new MemoryAiConfigurationStore { Value = new("gemini-synthetic", "synthetic-secret") };
        var factory = new AutomaticRecordingFactory(settings);
        var analysis = new AnalysisRunViewModel(factory, settings,
            analyzer => new BuildNotebookHandler(new SrtSubtitleParser(), analyzer, new JsonWorkStore(),
                new SqliteNotebookRepository(), new NeverProbe(), new NeverExtractor()), "Synthetic");
        var (viewModel, repository, work) = await OpenAsync(analysis: analysis);
        var original = (await repository.LoadAsync(work))!;
        Assert.False(original.AnalysisProvider.StartsWith("gemini:", StringComparison.Ordinal));

        await viewModel.RebuildCommand.ExecuteAsync(null);

        Assert.StartsWith("完成", viewModel.Message);
        Assert.Equal(1, factory.Calls);
        Assert.True(analysis.UsesProvider);
        Assert.StartsWith("gemini:gemini-synthetic:", (await repository.LoadAsync(work))!.AnalysisProvider);
        Assert.Equal(20, (await new JsonWorkStore().LoadAsync(work))!.Request!.BatchSize);
        await viewModel.RebuildCommand.ExecuteAsync(null);
        Assert.StartsWith("完成", viewModel.Message);
        Assert.Equal(2, factory.Calls);
    }

    [Fact]
    public async Task RebuildCommand_UnreadableAiSettings_KeepsCommittedNotebookWithoutFallingBack()
    {
        var settings = new MemoryAiConfigurationStore { ReadFailure = new IOException("Synthetic settings failure") };
        using var client = new HttpClient();
        var analysis = new AnalysisRunViewModel(
            new AiAnalyzerFactory(settings, client), settings,
            _ => throw new InvalidOperationException("Invalid settings must not be composed."), "Synthetic");
        var (viewModel, repository, work) = await OpenAsync(analysis: analysis);
        var before = (await repository.LoadAsync(work))!;

        Assert.True(viewModel.RebuildCommand.CanExecute(null));
        await viewModel.RebuildCommand.ExecuteAsync(null);

        Assert.Contains("Synthetic settings failure", analysis.Message);
        Assert.True(settings.Reads > 0);
        Assert.Equal(before.Revision, (await repository.LoadAsync(work))!.Revision);
    }

    [Fact]
    public async Task GenerateSuggestions_CancelledConfirmation_DoesNotChangeNotebookOrCache()
    {
        var (editor, repository, work) = await OpenAsync();
        var before = editor.Snapshot;
        var statePath = Path.Combine(work, WorkDirectoryLayout.JobState);
        var cache = await File.ReadAllBytesAsync(statePath);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var decision = new TaskCompletionSource<ConfirmedAnalysis?>(TaskCreationOptions.RunContinuationsAsynchronously);
        editor.ConfirmAnalysis = (_, _) => { entered.SetResult(); return decision.Task; };
        var running = editor.RebuildCommand.ExecuteAsync(null);
        await entered.Task;
        Assert.True(editor.IsBusy);
        Assert.Equal(cache, await File.ReadAllBytesAsync(statePath));
        Assert.Equal(before.Revision, (await repository.LoadAsync(work))!.Revision);
        decision.SetResult(null);
        await running;
        Assert.False(editor.IsBusy);
        Assert.Equal(before.Revision, (await repository.LoadAsync(work))!.Revision);
        Assert.Equal(cache, await File.ReadAllBytesAsync(statePath));
    }

    [Fact]
    public async Task GenerateSuggestions_UsesConfirmedHandlerAndRequest()
    {
        var (editor, _, work) = await OpenAsync();
        var analyzer = new RecordingAnalyzer();
        var store = new JsonWorkStore();
        var handler = new BuildNotebookHandler(new SrtSubtitleParser(), analyzer, store,
            new SqliteNotebookRepository(), new NeverProbe(), new NeverExtractor());
        editor.ConfirmAnalysis = async (request, token) =>
        {
            request = request with { BatchSize = 1, CardKinds = "word" };
            var estimate = await handler.EstimateAnalysisAsync(request, token);
            Assert.Equal(0, analyzer.Calls);
            return new(handler, request, estimate);
        };
        await editor.RebuildCommand.ExecuteAsync(null);
        Assert.Equal(2, analyzer.Calls);
        var saved = (await store.LoadAsync(work))!.Request;
        Assert.Equal(1, saved.BatchSize);
        Assert.Equal("word", saved.CardKinds);
    }

    [Fact]
    public async Task WindowStatus_FollowsCurrentNotebookAndStopsFollowingAfterNavigation()
    {
        var (editor, _, _) = await OpenAsync();
        using var services = new AppServices(new MemoryAiConfigurationStore());
        var shell = new MainWindowViewModel(services) { CurrentPage = editor };
        var updates = 0;
        shell.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(shell.WindowStatus)) updates++; };
        editor.Message = "正在播放合成語音。";
        Assert.Equal(editor.Message, shell.WindowStatus);
        Assert.True(updates > 0);
        editor.IsBusy = true;
        Assert.True(shell.IsWorking);
        Assert.Same(editor.CancelRebuildCommand, shell.WindowCancelCommand);
        editor.IsBusy = false;
        Assert.False(shell.IsWorking);
        shell.CurrentPage = null;
        shell.StatusMessage = "書架";
        var before = updates;
        editor.Message = "舊教材的訊息";
        Assert.Equal(before, updates);
        Assert.Equal("書架", shell.WindowStatus);
    }

    [Fact]
    public async Task Toast_ShowsNewMessagesButNotStaleOnesOrProgress()
    {
        var (editor, _, _) = await OpenAsync();
        using var services = new AppServices(new MemoryAiConfigurationStore());
        var shell = new MainWindowViewModel(services);
        editor.Message = "舊訊息";
        shell.CurrentPage = editor;
        Assert.Null(shell.Toast);
        editor.Message = "已儲存。";
        Assert.Equal("已儲存。", shell.Toast?.Text);
        editor.IsBusy = true;
        editor.Message = "處理中 1/3";
        Assert.Equal("已儲存。", shell.Toast?.Text);
        editor.Message = "完成。";
        editor.IsBusy = false;
        Assert.Equal("完成。", shell.Toast?.Text);

        var undone = false;
        shell.ShowUndoToast("已移除。", () => { undone = true; return Task.CompletedTask; });
        Assert.True(shell.Toast?.HasAction);
        await shell.RunToastActionCommand.ExecuteAsync(null);
        Assert.True(undone);
        Assert.Null(shell.Toast);
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task Expressions_StatusFilters_UseStableIdentifiers()
    {
        var (viewModel, repository, work) = await OpenAsync();
        var manager = viewModel.Expressions;
        manager.Source = manager.Sources[0];
        manager.Quote = "Hello";
        await manager.SaveCommand.ExecuteAsync(null);
        var notebook = (await repository.LoadAsync(work))!;
        var source = notebook.Dialogues[1];
        var store = new JsonWorkStore();
        var state = (await store.LoadAsync(work))!;
        state.Analyses["filter-draft"] = [new(source.Id, new("Sentence draft", ["night"]))];
        state.AnalysisBatches["filter-draft"] = new("gemini:synthetic", new() { [source.Id] = Sha256.OfText("Old source") });
        await store.SaveAsync(work, state);
        await manager.RefreshAsync();

        manager.Filter = "adopted";
        Assert.Equal("Hello", Assert.Single(manager.Items).Saved!.Quote);
        manager.Filter = "draft";
        Assert.Equal("night", Assert.Single(manager.Items).Candidate!.Key.Text);
        manager.Filter = "review";
        Assert.True(Assert.Single(manager.Items).Candidate!.SourceChanged);
        manager.Filter = "all";
        Assert.Equal(2, manager.Items.Count);
    }

    private async Task<(NotebookViewModel ViewModel, SqliteNotebookRepository Repository, string Work)> OpenAsync(
        bool misaligned = false, bool firstNeedsReview = false, AnalysisRunViewModel? analysis = null)
    {
        Directory.CreateDirectory(root);
        var en = Path.Combine(root, "en.srt");
        var zh = Path.Combine(root, "zh.srt");
        await File.WriteAllTextAsync(en, "1\n00:00:01,000 --> 00:00:02,000\nHello there\n\n2\n00:00:03,000 --> 00:00:04,000\nGood night");
        await File.WriteAllTextAsync(zh, misaligned
            ? "1\n00:00:02,450 --> 00:00:02,550\n你好\n\n2\n00:00:03,000 --> 00:00:04,000\n晚安"
            : "1\n00:00:01,000 --> 00:00:02,000\n你好\n\n2\n00:00:03,000 --> 00:00:04,000\n晚安");
        var work = Path.Combine(root, "work");
        var repository = new SqliteNotebookRepository();
        var store = new JsonWorkStore();
        BuildNotebookHandler CreateHandler() =>
            new(new SrtSubtitleParser(), new RecordingAnalyzer(), store, repository, new NeverProbe(), new NeverExtractor());
        var (notebook, _) = await CreateHandler().HandleAsync(
            new BuildNotebookRequest(new SubtitleInput(en, "en"), new SubtitleInput(zh, "zh-Hant"), "VM", work));
        if (firstNeedsReview)
        {
            notebook = await repository.EditAsync(work, notebook.Revision,
                n => n.UpdateDialogue(n.Dialogues[0] with { AlignmentStatus = AlignmentStatus.NeedsReview }));
        }

        if (analysis is not null)
            await analysis.LoadAsync();
        var viewModel = new NotebookViewModel(work, notebook, repository, store, new SilentPlayer(), CreateHandler, analysis);
        await viewModel.LoadSubtitleSourcesAsync();
        return (viewModel, repository, work);
    }

    private sealed class DirectTranslationHandler : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            const string content = """{"fixes":[{"line":1,"translation":"哈囉"}]}""";
            var response = new { choices = new[] { new { finish_reason = "stop", message = new { content } } } };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(response)) });
        }
    }

    private sealed class SilentPlayer : NootBook.Application.Media.IAudioPlayer
    {
        public void Play(string path)
        {
        }

        public void Stop()
        {
        }
    }

    private sealed class PausingAnalyzer : IAiSubtitleAnalyzer
    {
        public string CacheKey => "gemini:synthetic:progress";
        public int Calls { get; private set; }
        public TaskCompletionSource SecondRequest { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<IReadOnlyList<DialogueAnalysisResult>> AnalyzeAsync(SubtitleAnalysisBatch batch, CancellationToken cancellationToken = default)
        {
            if (++Calls == 2)
            {
                SecondRequest.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken);
                throw new IOException("Synthetic failure");
            }

            var item = Assert.Single(batch.Items);
            var card = new LearningCard("phrase", item.OriginalText, "意思", "用法", null, "Example.", 0);
            return [new(item.DialogueId, new("用法", [item.OriginalText])
            {
                Cards = item.OriginalText == "First line"
                    ? [card, new("word", "line", "台詞", "用法", null, "Example.", 0)]
                    : [card],
            })];
        }
    }
}
