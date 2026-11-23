using NootBook.Application.Media;
using NootBook.Application.Notebooks.BuildNotebook;
using NootBook.Domain.Dialogues;
using NootBook.Domain.Notebooks;
using NootBook.Infrastructure.Persistence;
using NootBook.Infrastructure.Subtitles;
using NootBook.Package.Sqlite;

namespace NootBook.Tests.Application;

public sealed class SourceAudioRecutTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nootbook-recut-");

    [Fact]
    public async Task PreviewAndRecut_TargetsOnlyOneSourceAndRejectsStalePreview()
    {
        var repository = new SqliteNotebookRepository();
        var first = new Dialogue(Guid.NewGuid(), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), "A", null);
        var second = new Dialogue(Guid.NewGuid(), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), "B", null);
        var sources = new[] { first, second }.Select(line => new NotebookSource(Guid.NewGuid(), Guid.NewGuid(), line.OriginalText,
            null, new Dictionary<Guid, Guid[]> { [line.Id] = [line.Id] })).ToArray();
        var snapshot = new Notebook(Guid.NewGuid(), "Collection", "en", "zh-Hant", [first, second], DateTimeOffset.UnixEpoch)
        {
            Sources = sources,
        };
        await repository.SaveAsync(root.FullName, snapshot);
        var video = Path.Combine(root.FullName, "video.mp4");
        await File.WriteAllTextAsync(video, "test media");
        var handler = new BuildNotebookHandler(new SrtSubtitleParser(), null, new JsonWorkStore(), repository,
            new TestProbe(), new TestExtractor());
        var preview = await handler.PreviewSourceAudioAsync(root.FullName, sources[1].Id, video, 100);
        try
        {
            Assert.Equal(1, preview.DialogueCount);
            Assert.Equal(1200, preview.Sample.DurationMs);
            Assert.All((await repository.LoadAsync(root.FullName))!.Dialogues, dialogue => Assert.Null(dialogue.Audio));
            var committed = await handler.RecutSourceAudioAsync(root.FullName, preview);
            Assert.Null(committed.Dialogues[0].Audio);
            Assert.NotNull(committed.Dialogues[1].Audio);
            Assert.Null(committed.Sources[0].Media);
            Assert.NotNull(committed.Sources[1].Media);
            await Assert.ThrowsAsync<IOException>(() => handler.RecutSourceAudioAsync(root.FullName, preview));
        }
        finally { File.Delete(preview.Sample.Path); }
    }

    private sealed class TestProbe : IMediaProbe
    {
        public Task<MediaInfo> ProbeAsync(string path, CancellationToken cancellationToken = default) =>
            Task.FromResult(new MediaInfo(10_000, 1));
    }

    private sealed class TestExtractor : IAudioClipExtractor
    {
        public async Task<ExtractedAudio> ExtractAsync(AudioClipRequest request, CancellationToken cancellationToken = default)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(request.OutputPath)!);
            await File.WriteAllTextAsync(request.OutputPath, "test clip", cancellationToken);
            return new(request.OutputPath, request.Range.EndMs - request.Range.StartMs);
        }
    }

    public void Dispose() => root.Delete(recursive: true);
}
