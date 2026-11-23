using NootBook.Application.Media;
using NootBook.Application.Notebooks.BuildNotebook;
using NootBook.Desktop.ViewModels;
using NootBook.Domain.Dialogues;
using NootBook.Domain.Notebooks;
using NootBook.Infrastructure.Persistence;
using NootBook.Infrastructure.Subtitles;
using NootBook.Package.Sqlite;
using NootBook.Tests.Fakes;

namespace NootBook.Tests.Desktop;

public sealed class TranslationImportTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "nootbook-translation-import-" + Guid.NewGuid().ToString("N"));
    private readonly SqliteNotebookRepository repository = new();
    private readonly JsonWorkStore store = new();
    private string Work => Path.Combine(root, "work");

    [Fact]
    public async Task FillMissing_UsesPersistedTimingsAndKeepsExistingLearningContent()
    {
        var audio = new AudioClip("audio/listen.opus", new string('a', 64), 900, 2100, 1200);
        var missing = Line(1, "Can you hear it?") with { Audio = audio, Analysis = new("Old analysis", []) };
        var existing = Line(4, "I can.", "原有譯文");
        var reviewed = Line(7, "Listen again.", "人工定稿", AlignmentStatus.Reviewed);
        var card = new PinCard(Guid.NewGuid(), "hear it") { SourceIds = [missing.Id], Meaning = "筆記中的譯法" };
        var notebook = await SaveAsync([missing, existing, reviewed], [card]);
        var editor = await OpenAsync(notebook);
        var file = await WriteSrtAsync("translation.srt", (1, "你聽得見嗎？"), (4, "替代譯文"), (7, "不覆寫人工譯文"));

        var draft = await editor.PreviewTranslationImportAsync(file, 0, fillOnly: true, CancellationToken.None);

        var proposal = Assert.Single(draft.Changes);
        Assert.Equal(missing.Id, proposal.Before.Id);
        Assert.Equal("你聽得見嗎？", proposal.After.Translation);
        Assert.Null((await LoadAsync()).Dialogues[0].Translation);

        Assert.True(await editor.ApplyTranslationImportAsync(draft));
        var reloaded = await LoadAsync();

        Assert.Equal(notebook.NotebookId, reloaded.NotebookId);
        Assert.Equal(notebook.Dialogues.Select(line => line.Id), reloaded.Dialogues.Select(line => line.Id));
        Assert.Equal(new[] { "你聽得見嗎？", "原有譯文", "人工定稿" }, reloaded.Dialogues.Select(line => line.Translation));
        Assert.Equal((missing.Start, missing.End, missing.OriginalText, audio),
            (reloaded.Dialogues[0].Start, reloaded.Dialogues[0].End, reloaded.Dialogues[0].OriginalText, reloaded.Dialogues[0].Audio));
        Assert.Null(reloaded.Dialogues[0].Analysis);
        var savedCard = Assert.Single(reloaded.PinCards);
        Assert.Equal(card.Id, savedCard.Id);
        Assert.Equal(card.Meaning, savedCard.Meaning);
        Assert.Equal(missing.Id, Assert.Single(savedCard.SourceIds));
        Assert.Equal("translation.srt", reloaded.ImportedTranslationFileName);
        Assert.Contains(reloaded.ImportedTranslationCues, cue =>
            cue.Text == "你聽得見嗎？" && reloaded.Dialogues[0].TranslationCueSequences.Contains(cue.Sequence));
    }

    [Fact]
    public async Task Replace_AlignsWithOffsetAndLeavesHumanEditsAndUnmatchedTextIntact()
    {
        var replaceable = Line(1, "Can you hear it?", "自動對齊的舊譯文");
        var reviewed = Line(4, "I can.", "人工定稿", AlignmentStatus.Reviewed);
        var unmatched = Line(7, "Listen again.", "舊檔仍有這句");
        var editor = await OpenAsync(await SaveAsync([replaceable, reviewed, unmatched]));
        var file = await WriteSrtAsync("shifted.srt", (3, "你能聽見嗎？"), (6, "不覆寫人工譯文"));

        var draft = await editor.PreviewTranslationImportAsync(file, -2000, fillOnly: false, CancellationToken.None);

        var proposal = Assert.Single(draft.Changes);
        Assert.Equal(replaceable.Id, proposal.Before.Id);
        Assert.Equal("你能聽見嗎？", proposal.After.Translation);
        Assert.True(await editor.ApplyTranslationImportAsync(draft));
        var reloaded = await LoadAsync();

        Assert.Equal(new[] { "你能聽見嗎？", "人工定稿", "舊檔仍有這句" }, reloaded.Dialogues.Select(line => line.Translation));
        var cue = Assert.Single(reloaded.ImportedTranslationCues, item => item.Text == "你能聽見嗎？");
        Assert.Equal(replaceable.Start, cue.Start);
    }

    [Fact]
    public async Task Replace_CanUpdateAnEarlierImportWhileKeepingSubsequentHumanEdits()
    {
        var editor = await OpenAsync(await SaveAsync([Line(1, "Can you hear it?"), Line(4, "Listen again.")]));
        var firstFile = await WriteSrtAsync("first.srt", (1, "聽得見嗎？"), (4, "再聽一次。"));
        var firstDraft = await editor.PreviewTranslationImportAsync(firstFile, 0, fillOnly: true, CancellationToken.None);
        Assert.True(await editor.ApplyTranslationImportAsync(firstDraft));

        editor.Selected = editor.VisibleDialogues[1];
        editor.EditTranslation = "請再聽一次。";
        await editor.SaveCommand.ExecuteAsync(null);
        var replacementFile = await WriteSrtAsync("second.srt", (1, "你聽得清楚嗎？"), (4, "再聽一遍。"));
        var replacement = await editor.PreviewTranslationImportAsync(replacementFile, 0, fillOnly: false, CancellationToken.None);

        Assert.Equal("你聽得清楚嗎？", Assert.Single(replacement.Changes).After.Translation);
        Assert.True(await editor.ApplyTranslationImportAsync(replacement));
        Assert.Equal(new[] { "你聽得清楚嗎？", "請再聽一次。" }, (await LoadAsync()).Dialogues.Select(line => line.Translation));
    }

    [Fact]
    public async Task Apply_RejectsPreviewWhenAnotherEditorHasCommitted()
    {
        var line = Line(1, "Can you hear it?");
        var notebook = await SaveAsync([line]);
        var editor = await OpenAsync(notebook);
        var file = await WriteSrtAsync("translation.srt", (1, "預覽時的譯文"));
        var draft = await editor.PreviewTranslationImportAsync(file, 0, fillOnly: true, CancellationToken.None);
        var otherEdit = await repository.EditAsync(Work, notebook.Revision,
            current => current.UpdateDialogue(line.Edit(line.Start, line.End, line.OriginalText, "另一個視窗已儲存")));

        Assert.False(await editor.ApplyTranslationImportAsync(draft));

        var reloaded = await LoadAsync();
        Assert.Equal(otherEdit.Revision, reloaded.Revision);
        Assert.Equal("另一個視窗已儲存", Assert.Single(reloaded.Dialogues).Translation);
        Assert.Null(reloaded.ImportedTranslationFileName);
        Assert.Empty(reloaded.ImportedTranslationCues);
    }

    [Fact]
    public async Task Preview_FlagsOverlappingCandidatesWithoutPickingATranslation()
    {
        var editor = await OpenAsync(await SaveAsync([Line(1, "Can you hear it?")]));
        var file = await WriteSrtAsync("ambiguous.srt", (1, "你聽得見嗎？"), (1, "聽到了嗎？"));

        var draft = await editor.PreviewTranslationImportAsync(file, 0, fillOnly: true, CancellationToken.None);

        Assert.Empty(draft.Changes);
        Assert.Equal(1, draft.ReviewCount);
        Assert.Null(Assert.Single((await LoadAsync()).Dialogues).Translation);
        Assert.True(draft.CanSaveCandidates);
        Assert.True(await editor.ApplyTranslationImportAsync(draft));
        Assert.Equal(2, (await LoadAsync()).ImportedTranslationCues.Count);
        Assert.Null(Assert.Single((await LoadAsync()).Dialogues).Translation);
    }

    [Fact]
    public async Task CollectedSourcesImportTranslationOnTheSelectedTimelineOnly()
    {
        var first = Line(1, "First source");
        var second = Line(1, "Second source at the same time");
        var original = await SaveAsync([first, second]);
        var firstSource = new NotebookSource(Guid.NewGuid(), Guid.NewGuid(), "First", null,
            new Dictionary<Guid, Guid[]> { [first.Id] = [first.Id] });
        var secondSource = new NotebookSource(Guid.NewGuid(), Guid.NewGuid(), "Second", null,
            new Dictionary<Guid, Guid[]> { [second.Id] = [second.Id] });
        await repository.SaveAsync(Work, original with { Sources = [firstSource, secondSource] });
        var editor = await OpenAsync(await LoadAsync());
        var file = await WriteSrtAsync("second.zh-Hant.srt", (1, "只補第二個來源"));

        var draft = await editor.PreviewTranslationImportAsync(file, 0, fillOnly: true, sourceId: secondSource.Id);
        Assert.Equal(second.Id, Assert.Single(draft.Changes).After.Id);
        Assert.True(await editor.ApplyTranslationImportAsync(draft));
        var reloaded = await LoadAsync();
        Assert.Null(reloaded.Dialogues.Single(line => line.Id == first.Id).Translation);
        Assert.Equal("只補第二個來源", reloaded.Dialogues.Single(line => line.Id == second.Id).Translation);
        Assert.Empty(reloaded.Sources.Single(source => source.Id == firstSource.Id).ImportedTranslationCues);
        Assert.Equal("second.zh-Hant.srt", reloaded.Sources.Single(source => source.Id == secondSource.Id).TranslationSubtitleFileName);
    }

    [Fact]
    public async Task ImportedTranslation_RemainsLinkedAfterRebuildWithTheOriginalBuildInputs()
    {
        var original = await WriteSrtAsync("original.srt", (1, "Can you hear it?"), (4, "Listen again."));
        var existingTranslation = await WriteSrtAsync("existing-translation.srt", (1, "原始翻譯檔"));
        var newTranslation = await WriteSrtAsync("new-translation.srt", (1, "替代譯文"), (4, "再聽一次。"));
        var request = new BuildNotebookRequest(new(original, "en"), new(existingTranslation, "zh-Hant"), "Test", Work);
        var handler = CreateHandler();
        var initial = await handler.PrepareAsync(request);
        var editor = await OpenAsync(initial);
        var draft = await editor.PreviewTranslationImportAsync(newTranslation, 0, fillOnly: true, CancellationToken.None);
        Assert.True(await editor.ApplyTranslationImportAsync(draft));

        await handler.HandleAsync(request);

        var reloaded = await LoadAsync();
        Assert.Equal(initial.Dialogues.Select(line => line.Id), reloaded.Dialogues.Select(line => line.Id));
        Assert.Equal(new[] { "原始翻譯檔", "再聽一次。" }, reloaded.Dialogues.Select(line => line.Translation));
        var importedCue = Assert.Single(reloaded.ImportedTranslationCues, cue => cue.Text == "再聽一次。");
        Assert.Contains(importedCue.Sequence, reloaded.Dialogues[1].TranslationCueSequences);
        Assert.DoesNotContain(importedCue.Sequence, reloaded.Dialogues[0].TranslationCueSequences);
    }

    private async Task<Notebook> SaveAsync(IReadOnlyList<Dialogue> lines, IReadOnlyList<PinCard>? cards = null)
    {
        Directory.CreateDirectory(Work);
        await repository.SaveAsync(Work, new Notebook(Guid.NewGuid(), "Test", "en", "zh-Hant", lines, DateTimeOffset.UnixEpoch)
        {
            PinCards = cards ?? [],
        });
        return await LoadAsync();
    }

    private async Task<Notebook> LoadAsync() => Assert.IsType<Notebook>(await repository.LoadAsync(Work));

    private async Task<NotebookViewModel> OpenAsync(Notebook notebook)
    {
        var editor = new NotebookViewModel(Work, notebook, repository, store, new SilentPlayer(), CreateHandler);
        await editor.LoadSubtitleSourcesAsync();
        return editor;
    }

    private BuildNotebookHandler CreateHandler() =>
        new(new SrtSubtitleParser(), null, store, repository, new NeverProbe(), new NeverExtractor());

    private async Task<string> WriteSrtAsync(string name, params (int Second, string Text)[] cues)
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, name);
        var content = string.Join("\n\n", cues.Select((cue, index) =>
            $"{index + 1}\n00:00:{cue.Second:00},000 --> 00:00:{cue.Second + 1:00},000\n{cue.Text}"));
        await File.WriteAllTextAsync(path, content);
        return path;
    }

    private static Dialogue Line(int second, string text, string? translation = null,
        AlignmentStatus status = AlignmentStatus.Matched) =>
        new(Guid.NewGuid(), TimeSpan.FromSeconds(second), TimeSpan.FromSeconds(second + 1), text, translation)
        {
            AlignmentStatus = translation is null ? AlignmentStatus.SourceOnly : status,
        };

    public void Dispose()
    {
        if (Directory.Exists(root))
            Directory.Delete(root, recursive: true);
    }

    private sealed class SilentPlayer : IAudioPlayer
    {
        public void Play(string path) { }

        public void Stop() { }
    }
}
