using NootBook.Application.Notebooks.BuildNotebook;
using NootBook.Desktop.Services;
using NootBook.Desktop.ViewModels;
using NootBook.Domain.Subtitles;
using NootBook.Infrastructure.Persistence;
using NootBook.Infrastructure.Subtitles;
using NootBook.Package.Sqlite;
using NootBook.Tests.Fakes;

namespace NootBook.Tests.Desktop;

public sealed class GeneratedSubtitleImportTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "nootbook-transcript-" + Guid.NewGuid().ToString("N"));
    private readonly SqliteNotebookRepository repository = new();
    private readonly JsonWorkStore store = new();

    [Fact]
    public async Task AcceptedPreviewUsesEditedCuesAndKeepsExistingNotebookIdentity()
    {
        var handler = CreateHandler();
        var empty = await handler.CreateEmptyAsync(directory, "Video", "en", "zh-Hant");
        var cue = new EditableSubtitleCue(new SubtitleCue(1, TimeSpan.Zero, TimeSpan.FromSeconds(2), "Automatic result."))
        {
            Start = "00:00:00.250",
            End = "00:00:02.750",
            Text = "Keep <i> and & as text.",
        };
        var opened = false;
        var draft = new NewNotebookViewModel(() => handler, _ =>
        {
            opened = true;
            return Task.CompletedTask;
        }, existingDirectory: directory)
        {
            Title = empty.Title,
            ExpectedEmptyNotebook = (empty.NotebookId, empty.Revision),
        };
        draft.UseGeneratedOriginal(Assert.IsType<string>(cue.ToSrt(1)));

        Assert.Null(await store.LoadAsync(directory));
        Assert.Empty((await repository.LoadAsync(directory))!.Dialogues);
        await draft.ImportAsync(new CancellationToken(canceled: true));
        Assert.False(opened);
        Assert.Null(await store.LoadAsync(directory));
        await draft.ImportAsync();

        Assert.True(opened);
        Assert.Null(draft.StatusText);
        var imported = (await repository.LoadAsync(directory))!;
        Assert.Equal(empty.NotebookId, imported.NotebookId);
        var line = Assert.Single(imported.Dialogues);
        Assert.Equal(250, line.Range.StartMs);
        Assert.Equal(2750, line.Range.EndMs);
        Assert.Equal(cue.Text, line.OriginalText);
        var request = (await store.LoadAsync(directory))!.Request!;
        Assert.True(File.Exists(request.Source.Path));
        Assert.Equal(directory, Path.GetDirectoryName(Path.GetDirectoryName(request.Source.Path)));
    }

    [Fact]
    public async Task StaleOrInvalidPreviewLeavesExistingNotebookAndInputsIntact()
    {
        var handler = CreateHandler();
        var empty = await handler.CreateEmptyAsync(directory, "Video", "en", "zh-Hant");
        var generatedPath = Path.Combine(directory, "inputs", "generated.srt");
        var request = new BuildNotebookRequest(new SubtitleInput(generatedPath, "en"), null, empty.Title, directory);
        var wrongNotebook = (Guid.NewGuid(), empty.Revision);

        await Assert.ThrowsAsync<IOException>(() => handler.PrepareAsync(request, expectedEmptyNotebook: wrongNotebook,
            generatedSource: "1\n00:00:00,000 --> 00:00:01,000\nDo not import."));
        Assert.False(File.Exists(generatedPath));
        await Assert.ThrowsAsync<FormatException>(() => handler.PrepareAsync(request,
            expectedEmptyNotebook: (empty.NotebookId, empty.Revision), generatedSource: "invalid"));
        Assert.False(File.Exists(generatedPath));
        Assert.Null(await store.LoadAsync(directory));
        Assert.Empty((await repository.LoadAsync(directory))!.Dialogues);
    }

    [Theory]
    [InlineData("00.00.00:100", "00:00:01.000", "Malformed")]
    [InlineData("00:00:02.000", "00:00:01.000", "Reversed")]
    [InlineData("00:00:00.000", "00:00:01.000", " ")]
    public void PreviewRejectsInvalidTimestampsAndEmptyText(string start, string end, string text)
    {
        var cue = new EditableSubtitleCue(new SubtitleCue(1, TimeSpan.Zero, TimeSpan.FromSeconds(1), "Automatic result."))
        {
            Start = start,
            End = end,
            Text = text,
        };

        Assert.Null(cue.ToSrt(1));
    }

    private BuildNotebookHandler CreateHandler() =>
        new(new SrtSubtitleParser(), null, store, repository, new NeverProbe(), new NeverExtractor());

    public void Dispose()
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
    }
}
