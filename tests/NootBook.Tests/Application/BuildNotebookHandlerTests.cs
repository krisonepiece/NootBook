using NootBook.Application.Analysis;
using NootBook.Application.Notebooks.BuildNotebook;
using NootBook.Application.Notebooks.Expressions;
using NootBook.Application.Persistence;
using NootBook.Application.Subtitles;
using NootBook.Domain.Dialogues;
using NootBook.Domain.Media;
using NootBook.Domain.Notebooks;
using NootBook.Domain.Subtitles;
using NootBook.Infrastructure.Persistence;
using NootBook.Infrastructure.Subtitles;
using NootBook.Package.Sqlite;
using NootBook.Tests.Fakes;

namespace NootBook.Tests.Application;

public sealed class BuildNotebookHandlerTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "nootbook-test-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task HandleAsync_FailedBatch_ResumesWithoutResendingCompletedBatches()
    {
        var request = await RequestAsync();
        var analyzer = new RecordingAnalyzer { FailOnCall = 2 };
        await Assert.ThrowsAsync<IOException>(() => Handler(analyzer).HandleAsync(request));
        var store = new JsonWorkStore();
        var checkpoint = (await store.LoadAsync(request.WorkDirectory))!;
        Assert.Equal(WorkStatus.Failed, checkpoint.Status);
        Assert.Single(checkpoint.Analyses);

        analyzer.FailOnCall = null;
        var first = await Handler(analyzer).HandleAsync(request);
        Assert.Equal(4, analyzer.Calls);

        var second = await Handler(analyzer).HandleAsync(request);
        Assert.Equal(4, analyzer.Calls);
        Assert.Equal(first.Notebook.Dialogues.Select(d => d.Id), second.Notebook.Dialogues.Select(d => d.Id));
        Assert.Equal(first.Notebook.NotebookId, second.Notebook.NotebookId);
        Assert.Equal(3, second.Summary.CachedAnalysisBatches);
        Assert.Equal(WorkStatus.Succeeded, (await store.LoadAsync(request.WorkDirectory))!.Status);
        Assert.True(File.Exists(Path.Combine(request.WorkDirectory, WorkDirectoryLayout.BuildSummary)));
    }

    [Fact]
    public async Task EmptyNotebook_WithManualCard_CanAddSubtitlesAndRebuild()
    {
        var request = await RequestAsync();
        var analyzer = new RecordingAnalyzer();
        var handler = Handler(analyzer);
        var details = new NotebookMediaDetails(Guid.NewGuid(), "Series", 0, 3);
        await handler.CreateEmptyAsync(request.WorkDirectory, request.Title, "en", "zh-Hant", kind: MediaKind.Series, mediaDetails: details);
        var repository = new SqliteNotebookRepository();
        var empty = (await repository.LoadAsync(request.WorkDirectory))!;
        Assert.Empty(empty.Dialogues);
        Assert.Equal(MediaKind.Series, empty.Kind);
        Assert.Equal(details, empty.MediaDetails);
        var card = new NootBook.Domain.Notebooks.PinCard(Guid.NewGuid(), "Take care");
        await repository.EditAsync(request.WorkDirectory, empty.Revision, notebook => notebook with { PinCards = [card] });

        await handler.PrepareAsync(request);

        var imported = (await repository.LoadAsync(request.WorkDirectory))!;
        Assert.Equal(empty.NotebookId, imported.NotebookId);
        Assert.Equal(MediaKind.Series, imported.Kind);
        Assert.Equal(details, imported.MediaDetails);
        Assert.Equal(card.Id, Assert.Single(imported.PinCards).Id);
        Assert.NotEmpty(imported.Dialogues);
        Assert.Equal(0, analyzer.Calls);
        var result = await handler.HandleAsync(request);
        Assert.Equal(empty.NotebookId, result.Notebook.NotebookId);
        Assert.Equal(MediaKind.Series, result.Notebook.Kind);
        Assert.Equal(details, result.Notebook.MediaDetails);
        Assert.Equal(card.Id, Assert.Single(result.Notebook.PinCards).Id);
    }

    [Fact]
    public async Task PrepareAndRebuild_UsesCreationDetailsAndKeepsLaterEdits()
    {
        var initialDetails = new NotebookMediaDetails(Guid.NewGuid(), " Course ", 1, 2, " Getting started ");
        var request = (await RequestAsync()) with { MediaKind = MediaKind.Course, MediaDetails = initialDetails };
        var handler = Handler(null);
        var prepared = await handler.PrepareAsync(request);
        Assert.Equal(initialDetails with { GroupName = "Course", SectionTitle = "Getting started" }, prepared.MediaDetails);
        var repository = new SqliteNotebookRepository();
        var edited = await repository.EditAsync(request.WorkDirectory, prepared.Revision,
            notebook => notebook.WithMediaDetails(prepared.MediaDetails! with { ItemNumber = 7 }));

        var rebuilt = await handler.HandleAsync(request);

        Assert.Equal(edited.NotebookId, rebuilt.Notebook.NotebookId);
        Assert.Equal(edited.MediaDetails, rebuilt.Notebook.MediaDetails);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Rebuild_UsesCommittedOriginalReplacementAfterFirstFileIsRemoved(bool scoped)
    {
        var request = await RequestAsync();
        var handler = Handler(null);
        var original = (await handler.HandleAsync(request)).Notebook;
        var first = original.Dialogues[0];
        SubtitleCue[] cues = [new(1, first.Start, first.End, first.OriginalText)];
        var repository = new SqliteNotebookRepository();
        var sourceId = Guid.NewGuid();
        if (scoped)
        {
            var links = original.Dialogues.ToDictionary(dialogue => dialogue.Id, dialogue => new[] { dialogue.Id });
            original = await repository.EditAsync(request.WorkDirectory, original.Revision, notebook => notebook with
            {
                Sources = [new NotebookSource(sourceId, notebook.NotebookId, notebook.Title, null, links)],
            });
        }
        var preview = NotebookOriginalSubtitleReplacement.Preview(original, cues, scoped ? sourceId : null);
        await repository.EditAsync(request.WorkDirectory, original.Revision, notebook =>
        {
            var replaced = NotebookOriginalSubtitleReplacement.Apply(notebook, preview);
            return scoped ? replaced with { Sources = [replaced.Sources[0] with { OriginalSubtitleFileName = "replacement.en.srt" }] }
                : replaced with { OriginalSubtitleFileName = "replacement.en.srt" };
        });
        File.Delete(request.Source.Path);

        var reloaded = (await handler.HandleAsync(request)).Notebook;

        var reloadedScope = scoped ? Assert.Single(reloaded.Sources) : null;
        Assert.Equal("replacement.en.srt", reloadedScope?.OriginalSubtitleFileName ?? reloaded.OriginalSubtitleFileName);
        Assert.Equal(cues, reloadedScope?.ReplacementOriginalCues ?? reloaded.ReplacementOriginalCues);
        Assert.Equal(first.Id, Assert.Single(reloaded.Dialogues).Id);
        Assert.Equal(cues, (await new JsonWorkStore().ReadSubtitleSourcesAsync(request.WorkDirectory)).Original);
    }

    [Fact]
    public async Task LocalBuildPreservesCommittedAnalysisAndManualCards()
    {
        var request = await RequestAsync();
        var analyzer = new RecordingAnalyzer();
        var first = await Handler(analyzer).HandleAsync(request);
        var repository = new SqliteNotebookRepository();
        var card = new NootBook.Domain.Notebooks.PinCard(Guid.NewGuid(), "Take care");
        await repository.EditAsync(request.WorkDirectory, first.Notebook.Revision, notebook => notebook with { PinCards = [card] });

        var result = await Handler(null).HandleAsync(request);

        Assert.Equal(0, result.Summary.AnalysisBatches);
        Assert.Equal(first.Notebook.AnalysisProvider, result.Notebook.AnalysisProvider);
        Assert.Equal(first.Notebook.Dialogues[0].Analysis?.Explanation, result.Notebook.Dialogues[0].Analysis?.Explanation);
        Assert.Equal(card.Id, Assert.Single(result.Notebook.PinCards).Id);
    }

    [Fact]
    public async Task HandleAsync_PromptBudgetSplitsBatchesAndPreservesResume()
    {
        var request = await RequestAsync(6);
        var original = await File.ReadAllTextAsync(request.Source.Path);
        for (var i = 0; i < 6; i++)
        {
            original = original.Replace($"English {i}", $"English {i} " + new string('x', 600));
        }
        await File.WriteAllTextAsync(request.Source.Path, original);

        var initial = new List<NotebookAnalysisBatchProgress>();
        var analyzer = new RecordingAnalyzer();
        var limited = request with { BatchSize = 6, MaxPromptTokens = 2400 };
        var result = await Handler(analyzer).HandleAsync(limited, analysisProgress: batch =>
        {
            if (batch.Results is null)
                initial.Add(batch);
        });

        Assert.True(initial.Count > 1);
        Assert.Equal(initial.Count, result.Summary.AnalysisBatches);
        Assert.Equal(result.Notebook.Dialogues.Select(d => d.Id), initial.SelectMany(b => b.Input.Items.Select(item => item.DialogueId)));
        Assert.All(initial, batch => Assert.True(SubtitlePromptBudget.Estimate(batch.Input) <= limited.MaxPromptTokens));
        var resumed = await Handler(analyzer).HandleAsync(limited);
        Assert.Equal(initial.Count, analyzer.Calls);
        Assert.Equal(initial.Count, resumed.Summary.CachedAnalysisBatches);
    }

    [Fact]
    public async Task HandleAsync_ChangedTranslation_InvalidatesOnlyAffectedCoreAndContextBatches()
    {
        var request = await RequestAsync(12);
        var analyzer = new RecordingAnalyzer();
        await Handler(analyzer).HandleAsync(request);
        Assert.Equal(6, analyzer.Calls);

        var text = await File.ReadAllTextAsync(request.Target!.Path);
        await File.WriteAllTextAsync(request.Target.Path, text.Replace("中文 0", "修訂 0"));
        await Handler(analyzer).HandleAsync(request);

        Assert.Equal(8, analyzer.Calls);
    }

    [Fact]
    public async Task HandleAsync_InvalidReplyOnce_RetriesOnlyThatBatchAndCachesResult()
    {
        var request = await RequestAsync();
        var analyzer = new RecordingAnalyzer { InvalidIdsOnCall = 2 };
        var progress = new List<string>();
        var result = await Handler(analyzer).HandleAsync(request, progress.Add);

        Assert.Equal(3, result.Summary.AnalysisBatches);
        Assert.Equal(4, analyzer.Calls);
        Assert.Single(progress, message => message.Contains("Retrying once", StringComparison.Ordinal));
        var resumed = await Handler(analyzer).HandleAsync(request);
        Assert.Equal(3, resumed.Summary.CachedAnalysisBatches);
        Assert.Equal(4, analyzer.Calls);
    }

    [Fact]
    public async Task HandleAsync_TruncatedOutput_SplitsBatchAndCachesCombinedResult()
    {
        var request = (await RequestAsync(8)) with { BatchSize = 8 };
        var analyzer = new RecordingAnalyzer { TruncateAbove = 2 };
        var progress = new List<string>();

        var result = await Handler(analyzer).HandleAsync(request, progress.Add);

        Assert.Equal(1, result.Summary.AnalysisBatches);
        Assert.Equal(7, analyzer.Calls); // 8 -> 4 + 4 -> 2 + 2 + 2 + 2
        Assert.Contains(progress, message => message.Contains("Splitting 8 lines", StringComparison.Ordinal));
        var resumed = await Handler(analyzer).HandleAsync(request);
        Assert.Equal(1, resumed.Summary.CachedAnalysisBatches);
        Assert.Equal(7, analyzer.Calls);
    }

    [Fact]
    public async Task HandleAsync_UnknownAiIds_NotCommitted()
    {
        var request = await RequestAsync();

        await Assert.ThrowsAsync<InvalidDataException>(() => Handler(new RecordingAnalyzer { InvalidIds = true }).HandleAsync(request));

        Assert.Empty((await new JsonWorkStore().LoadAsync(request.WorkDirectory))!.Analyses);
        Assert.False(File.Exists(Path.Combine(request.WorkDirectory, WorkDirectoryLayout.Notebook)));
    }

    [Fact]
    public async Task HandleAsync_Cancelled_SavesCompletedBatchAndResumes()
    {
        var request = await RequestAsync();
        using var cancellation = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Handler(new RecordingAnalyzer()).HandleAsync(
            request, message =>
            {
                if (message.StartsWith("Analysis 1/", StringComparison.Ordinal))
                {
                    cancellation.Cancel();
                }
            },
            cancellation.Token));

        var state = (await new JsonWorkStore().LoadAsync(request.WorkDirectory))!;
        Assert.Equal(WorkStatus.Cancelled, state.Status);
        Assert.Single(state.Analyses);
        var resumed = new RecordingAnalyzer();
        await Handler(resumed).HandleAsync(request);
        Assert.Equal(2, resumed.Calls);
    }

    [Fact]
    public async Task HandleAsync_InvalidCachedAnalysis_IdentifiesBatchWithoutResendingOrReplacingNotebook()
    {
        var request = await RequestAsync();
        var analyzer = new RecordingAnalyzer();
        await Handler(analyzer).HandleAsync(request);
        var notebookPath = Path.Combine(request.WorkDirectory, WorkDirectoryLayout.Notebook);
        var previous = await File.ReadAllBytesAsync(notebookPath);
        var calls = analyzer.Calls;
        var store = new JsonWorkStore();
        var state = (await store.LoadAsync(request.WorkDirectory))!;
        var key = state.Analyses.Keys.First();
        state.Analyses[key] = state.Analyses[key]
            .Select((r, i) => i == 0 ? r with { Analysis = new("", []) } : r).ToArray();
        await store.SaveAsync(request.WorkDirectory, state);

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => Handler(analyzer).HandleAsync(request));

        Assert.Contains("AI batch 1/3", error.Message);
        Assert.Contains("cached result", error.Message);
        Assert.Contains("explanation", error.Message);
        Assert.Equal(calls, analyzer.Calls);
        Assert.Equal(previous, await File.ReadAllBytesAsync(notebookPath));
        Assert.Equal(error.Message, (await store.LoadAsync(request.WorkDirectory))!.Error);
    }

    [Theory]
    [InlineData(300)]
    [InlineData(2500)]
    public async Task HandleAsync_LongSubtitles_BatchesWithoutDuplicates(int count)
    {
        var request = (await RequestAsync(count)) with { BatchSize = 50 };
        var analyzer = new RecordingAnalyzer();

        var (notebook, summary) = await Handler(analyzer).HandleAsync(request);

        Assert.Equal(count, notebook.Dialogues.Count);
        Assert.Equal(count, notebook.Dialogues.Select(d => d.Id).Distinct().Count());
        Assert.Equal((count + 49) / 50, analyzer.Calls);
        Assert.Equal(count, summary.Matched);
    }

    [Fact]
    public async Task HandleAsync_ManualAlignmentAndRange_DiscardsUntrustedDerivedFields()
    {
        var request = await RequestAsync();
        var (notebook, _) = await Handler(new RecordingAnalyzer()).HandleAsync(request);
        var editPath = Path.Combine(root, "edited.json");
        var edits = notebook.Dialogues
            .Select(d => d.WithAudio(new AudioClip("../../secret", "x", 0, 1, 1)) with { Translation = "人工修正", AlignmentStatus = AlignmentStatus.Reviewed })
            .ToArray();
        await JsonFile.WriteAtomicAsync(editPath, edits);

        var (edited, summary) = await Handler(new RecordingAnalyzer()).HandleAsync(request with { AlignmentPath = editPath, From = 2, To = 3 });

        Assert.Equal(6, edited.Dialogues.Count);
        Assert.Equal(2, summary.DialogueCount);
        Assert.Equal(2, summary.Reviewed);
        Assert.All(edited.Dialogues, d =>
        {
            Assert.Equal("人工修正", d.Translation);
            Assert.Null(d.Audio);
        });
    }

    [Fact]
    public async Task HandleAsync_RebuildAfterHumanEdit_KeepsReviewedDialogue()
    {
        var request = await RequestAsync();
        var repository = new SqliteNotebookRepository();
        var (built, _) = await Handler(new RecordingAnalyzer()).HandleAsync(request);
        var original = built.Dialogues[1];
        await repository.UpdateDialogueAsync(
            request.WorkDirectory, original.Edit(original.Start, original.End, original.OriginalText, "人工定稿"));

        var (rebuilt, _) = await Handler(new RecordingAnalyzer()).HandleAsync(request);

        Assert.Equal("人工定稿", rebuilt.Dialogues[1].Translation);
        Assert.Equal(AlignmentStatus.Reviewed, rebuilt.Dialogues[1].AlignmentStatus);
        Assert.NotNull(rebuilt.Dialogues[1].Analysis);
        Assert.Equal("人工定稿", (await repository.LoadAsync(request.WorkDirectory))!.Dialogues[1].Translation);
    }

    [Theory]
    [InlineData(null, "pt-BR")]
    [InlineData("zh-hant", "zh-Hant")]
    public async Task HandleAsync_AnyLanguagePair_NormalizesTagsOntoNotebook(string? explanationTag, string expected)
    {
        var request = await RequestAsync();
        request = request with { Source = request.Source with { Language = "JA" }, Target = request.Target! with { Language = "pt-br" } };
        if (explanationTag is not null)
            request = request with { ExplanationLanguage = explanationTag };

        var (notebook, _) = await Handler(new RecordingAnalyzer()).HandleAsync(request);

        Assert.Equal("ja", notebook.SourceLanguage);
        Assert.Equal(expected, notebook.TargetLanguage);
    }

    [Fact]
    public async Task HandleAsync_InvalidUtf8_ThrowsInsteadOfReplacingCharacters()
    {
        var request = await RequestAsync();
        await File.WriteAllBytesAsync(request.Source.Path, [0xff, 0xff, 0x00]);

        await Assert.ThrowsAsync<System.Text.DecoderFallbackException>(() => Handler(new RecordingAnalyzer()).HandleAsync(request));
    }

    [Fact]
    public async Task HandleAsync_FailedRebuild_PreservesPreviousNotebook()
    {
        var request = await RequestAsync();
        await Handler(new RecordingAnalyzer()).HandleAsync(request);
        var notebookPath = Path.Combine(request.WorkDirectory, WorkDirectoryLayout.Notebook);
        var previous = await File.ReadAllBytesAsync(notebookPath);
        var subtitle = await File.ReadAllTextAsync(request.Source.Path);
        await File.WriteAllTextAsync(request.Source.Path, subtitle.Replace("English 0", "Changed 0"));

        await Assert.ThrowsAsync<InvalidDataException>(() => Handler(new RecordingAnalyzer { InvalidIds = true }).HandleAsync(request));

        Assert.Equal(previous, await File.ReadAllBytesAsync(notebookPath));
    }

    [Fact]
    public async Task HandleAsync_SecondWriter_IsRejected()
    {
        var request = await RequestAsync();
        Directory.CreateDirectory(request.WorkDirectory);
        await using var locked = new FileStream(
            Path.Combine(request.WorkDirectory, WorkDirectoryLayout.Lock), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

        await Assert.ThrowsAsync<IOException>(() => Handler(new RecordingAnalyzer()).HandleAsync(request));
    }

    [Fact]
    public async Task HandleAsync_UnsupportedExpressions_DiscardsDraftsAndPreservesCuratedContentOnResume()
    {
        var request = await RequestAsync();
        var repository = new SqliteNotebookRepository();
        var store = new JsonWorkStore();
        var analyzer = new ExpressionAnalyzer { RejectOnCall = 2 };

        var (completed, _) = await Handler(analyzer).HandleAsync(request);

        var state = (await store.LoadAsync(request.WorkDirectory))!;
        Assert.Equal(WorkStatus.Succeeded, state.Status);
        Assert.Equal(3, analyzer.Calls);
        Assert.All(completed.Dialogues, dialogue => Assert.Equal("English", Assert.Single(dialogue.Analysis!.Expressions)));
        var candidates = ExpressionCatalog.Collect(completed, state);
        Assert.All(candidates, c => Assert.True(c.MatchesSource));

        var adopted = await repository.EditAsync(request.WorkDirectory, completed.Revision,
            n => n.SaveExpression(null, n.Dialogues[0].Id, "English", "english", "人工定稿")
                .DismissExpression(new(n.Dialogues[2].Id, "invented phrase")));
        analyzer.RejectOnCall = null;
        var (rebuilt, summary) = await Handler(analyzer).HandleAsync(request);

        Assert.Equal(3, analyzer.Calls);
        Assert.Equal(3, summary.CachedAnalysisBatches);
        Assert.Equal(adopted.Expressions, rebuilt.Expressions);
        Assert.Equal(adopted.DismissedExpressions, rebuilt.DismissedExpressions);
        Assert.Equal("人工定稿", Assert.Single(rebuilt.Expressions).Meaning);
    }

    [Fact]
    public async Task EstimateAnalysis_IsReadOnlyAndMatchesActualRequestsAndCache()
    {
        var request = await RequestAsync();
        var analyzer = new RecordingAnalyzer();
        var handler = Handler(analyzer);
        await handler.PrepareAsync(request);
        var store = new JsonWorkStore();
        var statePath = Path.Combine(request.WorkDirectory, WorkDirectoryLayout.JobState);
        var stateBefore = await File.ReadAllBytesAsync(statePath);
        var revision = (await new SqliteNotebookRepository().LoadAsync(request.WorkDirectory))!.Revision;
        var estimate = await handler.EstimateAnalysisAsync(request);
        Assert.Equal(0, analyzer.Calls);
        Assert.Equal(stateBefore, await File.ReadAllBytesAsync(statePath));
        Assert.Equal(revision, (await new SqliteNotebookRepository().LoadAsync(request.WorkDirectory))!.Revision);
        Assert.Equal(6, estimate.DialogueCount);
        Assert.Equal(3, estimate.PendingBatches);
        long actualInput = 0;
        await handler.HandleAsync(request, analysisProgress: batch =>
        {
            if (batch.Results is null) actualInput += SubtitlePromptBudget.Estimate(batch.Input);
        });
        Assert.Equal(estimate.PendingBatches, analyzer.Calls);
        Assert.Equal(estimate.InputTokens, actualInput);
        var cached = await handler.EstimateAnalysisAsync(request);
        Assert.Equal(3, cached.CachedBatches);
        Assert.Equal(0, cached.PendingBatches);
        Assert.Equal(0, cached.InputTokens);
        var selected = await handler.EstimateAnalysisAsync(request with { From = 2, To = 3 });
        Assert.Equal(2, selected.DialogueCount);
        Assert.Equal(1, selected.PendingBatches);
        Assert.True(selected.InputTokens > 0);
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, true);
        }
    }

    private static BuildNotebookHandler Handler(IAiSubtitleAnalyzer? analyzer) =>
        new(new SrtSubtitleParser(), analyzer, new JsonWorkStore(), new SqliteNotebookRepository(), new NeverProbe(), new NeverExtractor());

    private sealed class ExpressionAnalyzer : IAiSubtitleAnalyzer
    {
        public string CacheKey => "gemini:synthetic:prompt-v1";
        public int Calls { get; private set; }
        public int? RejectOnCall { get; set; }

        public Task<IReadOnlyList<DialogueAnalysisResult>> AnalyzeAsync(SubtitleAnalysisBatch batch, CancellationToken cancellationToken = default)
        {
            Calls++;
            var rejected = Calls == RejectOnCall;
            IReadOnlyList<DialogueAnalysisResult> results = batch.Items
                .Select(i => new DialogueAnalysisResult(i.DialogueId, new("Sentence draft", rejected ? ["English", "invented phrase"] : ["English"]))).ToArray();
            if (rejected)
            {
                throw new AiExpressionValidationException(results);
            }

            return Task.FromResult(results);
        }
    }

    private async Task<BuildNotebookRequest> RequestAsync(int count = 6)
    {
        Directory.CreateDirectory(root);
        var en = Path.Combine(root, "en.srt");
        var zh = Path.Combine(root, "zh.srt");
        string Srt(string prefix) => string.Join("\n\n", Enumerable.Range(0, count).Select(i =>
            $"{i + 1}\n{Stamp(i * 2000)} --> {Stamp((i * 2000) + 1000)}\n{prefix} {i}"));
        await File.WriteAllTextAsync(en, Srt("English"));
        await File.WriteAllTextAsync(zh, Srt("中文"));
        return new BuildNotebookRequest(new SubtitleInput(en, "en"), new SubtitleInput(zh, "zh-Hant"), "Fixture", Path.Combine(root, "work")) { BatchSize = 2 };
    }

    private static string Stamp(int ms) => TimeSpan.FromMilliseconds(ms).ToString(@"hh\:mm\:ss\,fff");
}
