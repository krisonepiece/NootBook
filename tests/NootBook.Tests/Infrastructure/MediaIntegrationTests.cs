using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using NootBook.Application.Analysis;
using NootBook.Application.Media;
using NootBook.Application.Notebooks.BuildNotebook;
using NootBook.Desktop.ViewModels;
using NootBook.Domain.Common;
using NootBook.Domain.Dialogues;
using NootBook.Infrastructure.Analysis;
using NootBook.Infrastructure.Media;
using NootBook.Infrastructure.Persistence;
using NootBook.Infrastructure.Subtitles;
using NootBook.Package.Sqlite;
using NootBook.Package.Writers;
using NootBook.Tests.Fakes;

namespace NootBook.Tests.Infrastructure;

// Requires ffmpeg/ffprobe on PATH (or NOOTBOOK_FFMPEG/NOOTBOOK_FFPROBE).
[Trait("Category", "Media")]
public sealed class MediaIntegrationTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "nootbook-media-" + Guid.NewGuid().ToString("N"));

    public MediaIntegrationTests() => Directory.CreateDirectory(root);

    private static string Ffmpeg => Environment.GetEnvironmentVariable("NOOTBOOK_FFMPEG") ?? "ffmpeg";

    private static string Ffprobe => Environment.GetEnvironmentVariable("NOOTBOOK_FFPROBE") ?? "ffprobe";

    [Fact]
    public async Task RecutSourceAudio_PreviewsAndWritesVerifiedAudioFromRealMedia()
    {
        var media = Path.Combine(root, "recut-source.wav");
        await RunAsync(Ffmpeg, ["-v", "error", "-y", "-f", "lavfi", "-i", "sine=frequency=997:sample_rate=48000:duration=4", media]);
        var request = await RequestAsync(media, 2);
        var handler = Handler(Extractor(), null);
        var before = await handler.PrepareAsync(request with { MediaPath = null });
        var draft = await handler.PreviewSourceAudioAsync(request.WorkDirectory, null, media, 150);
        try
        {
            Assert.True(File.Exists(draft.Sample.Path));
            Assert.All(before.Dialogues, dialogue => Assert.Null(dialogue.Audio));
            var after = await handler.RecutSourceAudioAsync(request.WorkDirectory, draft);
            Assert.Equal(before.Dialogues.Select(dialogue => dialogue.Id), after.Dialogues.Select(dialogue => dialogue.Id));
            Assert.All(after.Dialogues, dialogue => Assert.True(File.Exists(Path.Combine(request.WorkDirectory, dialogue.Audio!.Path))));
        }
        finally { File.Delete(draft.Sample.Path); }
    }

    [Fact]
    public async Task AttachMediaCommand_CutsPreviouslyAnalyzedCardsWithoutCallingGeminiAgain()
    {
        var audio = Path.Combine(root, "source.wav");
        await RunAsync(Ffmpeg, ["-v", "error", "-y", "-f", "lavfi", "-i", "sine=frequency=997:sample_rate=48000:duration=3", audio]);
        var request = (await RequestAsync(audio, 3)) with
        {
            Target = null,
            ExplanationLanguage = "fr",
            AudioFormat = AudioFormat.Wav,
            PaddingMs = 0,
            BatchSize = 1,
        };
        await File.WriteAllTextAsync(request.Source.Path, """
            1
            00:00:00,500 --> 00:00:01,000
            I was about to

            2
            00:00:01,100 --> 00:00:01,600
            call you.

            3
            00:00:02,000 --> 00:00:02,500
            [credits]
            """);
        await using var server = new LoopbackGeminiServer((incoming, call) =>
        {
            var batch = incoming.ReadBatch();
            return call == 1
                ? LoopbackGeminiServer.CardResponse(
                    LoopbackGeminiServer.Card(batch.Items[0].DialogueId, "was about to", cefrLevel: ""),
                    LoopbackGeminiServer.Card(batch.Items[0].DialogueId, "I was about to call you.", "sentence", 1, "B2"))
                : LoopbackGeminiServer.CardResponse();
        });
        using var client = new HttpClient();
        var analyzer = new GeminiAiSubtitleAnalyzer(client, new(AiConfiguration.DefaultModel, "synthetic"), server.BaseUri, TimeSpan.FromSeconds(5));
        var extractor = new CountingExtractor(Extractor());
        var handler = Handler(extractor, analyzer);

        var (initial, summary) = await handler.HandleAsync(request with { MediaPath = null });

        Assert.Equal(0, summary.Unmatched + summary.NeedsReview);
        Assert.Equal(0, summary.AudioClips);
        var sent = server.Requests.First().ReadBatch();
        Assert.Equal("fr", sent.TargetLanguage);
        Assert.Null(Assert.Single(sent.Items).Translation);
        Assert.Equal("call you.", sent.After[0].Text);
        var player = new RecordingPlayer();
        var repository = new SqliteNotebookRepository();
        var viewModel = new NotebookViewModel(request.WorkDirectory, initial, repository, new JsonWorkStore(), player, () => handler);
        Assert.Equal(NotebookViewModel.PinCardsTabIndex, viewModel.SelectedTab);
        Assert.True(viewModel.HasAiSuggestions);
        Assert.Equal(2, viewModel.VisibleLearningCards.Count);
        viewModel.CardLevelFilter = "A1";
        Assert.True(viewModel.HasNoCardsForSelectedLevel);
        Assert.True(viewModel.HasAiSuggestions);
        Assert.Empty(viewModel.VisibleLearningCards);
        viewModel.ResetCardLevelFilterCommand.Execute(null);
        Assert.False(viewModel.HasNoCardsForSelectedLevel);
        Assert.Equal(2, viewModel.VisibleLearningCards.Count);
        viewModel.CardLevelFilter = "未分級";
        Assert.Equal("phrase", Assert.Single(viewModel.VisibleLearningCards).Card.Kind);
        viewModel.CardLevelFilter = "B2";
        Assert.Equal("sentence", Assert.Single(viewModel.VisibleLearningCards).Card.Kind);
        await viewModel.AttachMediaCommand.ExecuteAsync(audio);

        Assert.StartsWith("原聲已就緒", viewModel.Message);
        Assert.Equal(3, server.Requests.Count);
        Assert.Equal(4, extractor.Count);
        Assert.Equal("B2", viewModel.SelectedLearningCard!.Card.CefrLevel);
        var notebook = (await repository.LoadAsync(request.WorkDirectory))!;
        Assert.Equal(initial.AnalysisProvider, notebook.AnalysisProvider);
        Assert.Equal(audio, (await new JsonWorkStore().LoadAsync(request.WorkDirectory))!.Request.MediaPath);
        Assert.All(notebook.Dialogues, d => Assert.Equal(AlignmentStatus.SourceOnly, d.AlignmentStatus));
        Assert.Empty(notebook.Dialogues[1].Analysis!.Cards!);
        var sentence = Assert.Single(notebook.Dialogues[0].Analysis!.Cards!, card => card.Kind == "sentence");
        Assert.Equal("合成句型", sentence.Pattern);
        Assert.Equal("Synthetic example.", sentence.Example);
        Assert.NotNull(sentence.Audio);
        Assert.Equal(500, sentence.Audio.StartMs);
        Assert.Equal(1600, sentence.Audio.EndMs);
        Assert.Equal(ReadPcm(audio).Skip(24_000).Take(52_800).ToArray(),
            ReadPcm(Path.Combine(request.WorkDirectory, sentence.Audio.Path)));
        Assert.Equal(2, viewModel.LearningCards.Count);
        viewModel.PlayLearningCardCommand.Execute(null);
        Assert.Equal(Path.Combine(request.WorkDirectory, sentence.Audio.Path), player.Path);
        viewModel.GoToLearningCardSourceCommand.Execute(null);
        Assert.Equal(NotebookViewModel.SubtitlesTabIndex, viewModel.SelectedTab);
        Assert.Equal(notebook.Dialogues[0].Id, viewModel.Selected!.Dialogue.Id);
        Assert.Equal(2, LearningCardSources.Resolve(notebook.Dialogues, 0, sentence)!.Length);
        var edited = notebook.Dialogues.ToArray();
        edited[1] = edited[1].Edit(edited[1].Start, TimeSpan.FromMilliseconds(1700), "call you.", null);
        Assert.Null(LearningCardSources.Resolve(edited, 0, sentence));

        var (_, rebuilt) = await handler.HandleAsync(request);
        Assert.Equal(3, rebuilt.CachedAnalysisBatches);
        Assert.Equal(4, rebuilt.CachedAudioClips);
        Assert.Equal(3, server.Requests.Count);
        Assert.Equal(4, extractor.Count);

        var package = Path.Combine(root, "study.pinpack");
        await new PinPackWriter().WriteAsync(notebook, package, request.WorkDirectory);
        using var archive = await ZipFile.OpenReadAsync(package);
        var database = Path.Combine(root, "packaged.db");
        await archive.GetEntry("notebook.db")!.ExtractToFileAsync(database);
        var packed = await NotebookDatabase.ReadAsync(database, CancellationToken.None);
        var packedSentence = Assert.Single(packed.Dialogues[0].Analysis!.Cards!, card => card.Kind == "sentence");
        Assert.Equal("B2", packedSentence.CefrLevel);
        Assert.NotNull(archive.GetEntry(packedSentence.Audio!.Path));

        var current = (await repository.LoadAsync(request.WorkDirectory))!;
        var reopened = new NotebookViewModel(request.WorkDirectory, current, repository, new JsonWorkStore(), player, () => handler);
        Assert.Equal(0, await reopened.AudioPaddingForNotebookAsync());
        await reopened.AttachMediaWithPaddingAsync(audio, 250);
        var padded = Assert.Single(reopened.Snapshot.Dialogues[0].Analysis!.Cards!, card => card.Kind == "sentence");
        Assert.Equal(250, padded.Audio!.StartMs);
        Assert.Equal(1850, padded.Audio.EndMs);
        Assert.Equal(250, await reopened.AudioPaddingForNotebookAsync());
        var before = reopened.Snapshot;
        var anchor = before.Dialogues[0];
        var untouched = before.Dialogues[1].Audio;
        var cuts = extractor.Count;
        var stateBeforePreview = await File.ReadAllBytesAsync(Path.Combine(request.WorkDirectory, NootBook.Application.Persistence.WorkDirectoryLayout.JobState));
        Assert.True(await reopened.PreviewAdjustedAudioAsync(anchor.Id, 0, 100, 1200));
        var previewPath = player.Path!;
        Assert.True(File.Exists(previewPath));
        Assert.Equal(ReadPcm(audio).Skip(4800).Take(52800).ToArray(), ReadPcm(previewPath));
        Assert.Equal(before.Revision, (await repository.LoadAsync(request.WorkDirectory))!.Revision);
        Assert.Equal(stateBeforePreview, await File.ReadAllBytesAsync(Path.Combine(request.WorkDirectory, NootBook.Application.Persistence.WorkDirectoryLayout.JobState)));
        Assert.Same(before, reopened.Snapshot);
        Assert.True(await reopened.AdjustAudioAsync(anchor.Id, 0, 100, 1200));
        Assert.False(File.Exists(previewPath));
        Assert.Equal(cuts + 2, extractor.Count);
        var adjusted = reopened.Snapshot;
        Assert.Equal(anchor.Start, adjusted.Dialogues[0].Start);
        Assert.Equal(anchor.End, adjusted.Dialogues[0].End);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(anchor.Analysis), System.Text.Json.JsonSerializer.Serialize(adjusted.Dialogues[0].Analysis));
        Assert.Equal(untouched, adjusted.Dialogues[1].Audio);
        Assert.Equal(100, adjusted.Dialogues[0].Audio!.StartMs);
        Assert.Equal(1200, adjusted.Dialogues[0].Audio!.EndMs);
        Assert.Equal(ReadPcm(audio).Skip(4800).Take(52800).ToArray(),
            ReadPcm(Path.Combine(request.WorkDirectory, adjusted.Dialogues[0].Audio!.Path)));
        Assert.Equal(previewPath, player.Path);
        Assert.True(await reopened.AdjustAudioAsync(anchor.Id, 1, 200, 1900));
        Assert.Equal(cuts + 3, extractor.Count);
        var span = Assert.Single(reopened.Snapshot.Dialogues[0].Analysis!.Cards!, c => c.Kind == "sentence");
        Assert.Equal(200, span.Audio!.StartMs);
        Assert.Equal(1900, span.Audio.EndMs);
        await reopened.AttachMediaWithPaddingAsync(audio, 250);
        Assert.Equal(cuts + 3, extractor.Count);
        Assert.Equal(100, reopened.Snapshot.Dialogues[0].Audio!.StartMs);
        Assert.Equal(1900, Assert.Single(reopened.Snapshot.Dialogues[0].Analysis!.Cards!, c => c.Kind == "sentence").Audio!.EndMs);
        var savedRange = reopened.Snapshot.Dialogues[0].Audio;
        Assert.True(await reopened.PreviewAdjustedAudioAsync(anchor.Id, 1, 50, 1950));
        var abandonedPreview = player.Path!;
        reopened.ClearAudioPreview();
        Assert.False(File.Exists(abandonedPreview));
        Assert.Equal(savedRange, reopened.Snapshot.Dialogues[0].Audio);
        var persisted = await repository.LoadAsync(request.WorkDirectory);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => handler.AdjustAudioAsync(request.WorkDirectory, anchor.Id, 0, 1000, 500, persisted!.Revision));
        await Assert.ThrowsAsync<InvalidDataException>(() => handler.AdjustAudioAsync(request.WorkDirectory, anchor.Id, 0, 0, 4000, persisted!.Revision));
        Assert.Equal(persisted!.Revision, (await repository.LoadAsync(request.WorkDirectory))!.Revision);
        Assert.Equal(3, server.Requests.Count);
    }

    [Fact]
    public async Task ExtractAsync_WavRange_MatchesSourceSamplesExactly()
    {
        var source = Path.Combine(root, "source with 空白.wav");
        await RunAsync(Ffmpeg, ["-v", "error", "-y", "-f", "lavfi", "-i", "sine=frequency=997:sample_rate=48000:duration=3", "-c:a", "pcm_s16le", source]);

        var output = await Extractor().ExtractAsync(
            new AudioClipRequest(source, TimeRange.FromMilliseconds(1000, 1500), 0, AudioFormat.Wav, Path.Combine(root, "audio", "clip.wav")));

        var clip = ReadPcm(output.Path);
        Assert.Equal(24000, clip.Length);
        Assert.Equal(ReadPcm(source).Skip(48000).Take(24000).ToArray(), clip);
    }

    [Fact]
    public async Task ExtractAsync_NonzeroContainerOrigin_UsesNormalizedTimeline()
    {
        var original = Path.Combine(root, "source.wav");
        var shifted = Path.Combine(root, "shifted.mkv");
        await RunAsync(Ffmpeg, ["-v", "error", "-y", "-f", "lavfi", "-i", "sine=frequency=997:sample_rate=48000:duration=3", "-c:a", "pcm_s16le", original]);
        await RunAsync(Ffmpeg, ["-v", "error", "-y", "-i", original, "-c:a", "copy", "-output_ts_offset", "5", shifted]);
        var info = await new FfprobeMediaProbe(Ffprobe).ProbeAsync(shifted);
        Assert.InRange(info.DurationMs, 2999, 3001);

        var output = await Extractor().ExtractAsync(
            new AudioClipRequest(shifted, TimeRange.FromMilliseconds(1000, 1500), 0, AudioFormat.Wav, Path.Combine(root, "audio", "clip.wav")));

        var samples = ReadPcm(original);
        var clip = ReadPcm(output.Path);
        Assert.InRange(Math.Abs(clip.Length - 24000), 0, 4800);

        // Matroska's millisecond packet timestamps can quantize a PCM boundary; locate the waveform within 100 ms.
        var matches = Enumerable.Range(-4800, 9601)
            .Where(delta => samples.AsSpan(48000 + delta, 512).SequenceEqual(clip.AsSpan(0, 512)))
            .ToArray();
        Assert.NotEmpty(matches);
        Assert.InRange(matches.Min(Math.Abs), 0, 4800);
    }

    [Fact]
    public async Task HandleAsync_VideoWith24Cues_CachesClipsAndRepairsTamperedAudio()
    {
        var video = Path.Combine(root, "自製 sample.mkv");
        await RunAsync(Ffmpeg, ["-v", "error", "-y", "-f", "lavfi", "-i", "color=c=black:s=160x90:r=10:d=12",
            "-f", "lavfi", "-i", "sine=frequency=440:sample_rate=48000:duration=12", "-c:v", "mpeg4", "-c:a", "pcm_s16le", "-shortest", video]);
        var request = await RequestAsync(video, 24);
        var extractor = new CountingExtractor(Extractor());
        var handler = Handler(extractor, new RecordingAnalyzer());

        var (notebook, _) = await handler.HandleAsync(request);
        Assert.Equal(24, notebook.Dialogues.Count);
        Assert.Equal(24, extractor.Count);
        Assert.All(notebook.Dialogues, d =>
        {
            Assert.NotNull(d.Audio);
            Assert.True(Math.Abs(d.Audio.DurationMs - (d.Audio.EndMs - d.Audio.StartMs)) <= 100);
            Assert.False(Path.IsPathRooted(d.Audio.Path));
        });

        var (_, resumed) = await handler.HandleAsync(request);
        Assert.Equal(24, extractor.Count);
        Assert.Equal(24, resumed.CachedAudioClips);

        await File.WriteAllTextAsync(Path.Combine(request.WorkDirectory, notebook.Dialogues[0].Audio!.Path), "tampered");
        await handler.HandleAsync(request);
        Assert.Equal(25, extractor.Count);
    }

    [Fact]
    public async Task HandleAsync_VideoWithoutAudio_RejectedBeforeAnalysisAndClips()
    {
        var video = Path.Combine(root, "silent.mp4");
        await RunAsync(Ffmpeg, ["-v", "error", "-y", "-f", "lavfi", "-i", "color=s=160x90:r=10:d=2", "-c:v", "mpeg4", video]);
        var analyzer = new RecordingAnalyzer();
        var request = await RequestAsync(video, 1);

        await Assert.ThrowsAsync<InvalidDataException>(() => Handler(new NeverExtractor(), analyzer).HandleAsync(request));

        Assert.Equal(0, analyzer.Calls);
    }

    [Fact]
    public async Task RunAsync_Cancelled_ExitsPromptly()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        var timer = Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => MediaProcess.RunAsync(
            Ffmpeg, ["-v", "error", "-re", "-f", "lavfi", "-i", "sine=frequency=440:sample_rate=48000:duration=30", "-f", "null", "-"], cancellation.Token));

        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task ExtractAsync_MissingExecutable_ThrowsClearErrorWithoutPartialOutput()
    {
        var source = Path.Combine(root, "source.wav");
        await File.WriteAllTextAsync(source, "stub");
        var extractor = new FfmpegAudioClipExtractor(Path.Combine(root, "missing.exe"), new FfprobeMediaProbe(Ffprobe));

        var error = await Assert.ThrowsAsync<FileNotFoundException>(() => extractor.ExtractAsync(
            new AudioClipRequest(source, TimeRange.FromMilliseconds(0, 500), 0, AudioFormat.Wav, Path.Combine(root, "audio", "clip.wav"))));

        Assert.Contains("--ffmpeg", error.Message);
        Assert.Empty(Directory.GetFiles(Path.Combine(root, "audio")));
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, true);
        }
    }

    private static FfmpegAudioClipExtractor Extractor() => new(Ffmpeg, new FfprobeMediaProbe(Ffprobe));

    private sealed class RecordingPlayer : IAudioPlayer
    {
        public string? Path { get; private set; }
        public void Play(string path) => Path = path;
        public void Stop() { }
    }

    private static BuildNotebookHandler Handler(IAudioClipExtractor extractor, IAiSubtitleAnalyzer? analyzer) =>
        new(new SrtSubtitleParser(), analyzer, new JsonWorkStore(), new SqliteNotebookRepository(), new FfprobeMediaProbe(Ffprobe), extractor);

    private async Task<BuildNotebookRequest> RequestAsync(string video, int count)
    {
        var en = Path.Combine(root, "en.srt");
        var zh = Path.Combine(root, "zh.srt");
        string Srt(string text) => string.Join("\n\n", Enumerable.Range(0, count).Select(i =>
            $"{i + 1}\n{TimeSpan.FromMilliseconds(i * 500):hh\\:mm\\:ss\\,fff} --> {TimeSpan.FromMilliseconds((i * 500) + 400):hh\\:mm\\:ss\\,fff}\n{text} {i}"));
        await File.WriteAllTextAsync(en, Srt("Hello fixture"));
        await File.WriteAllTextAsync(zh, Srt("自製測試"));
        return new BuildNotebookRequest(new SubtitleInput(en, "en"), new SubtitleInput(zh, "zh-Hant"), "Synthetic video", Path.Combine(root, "work")) { MediaPath = video, BatchSize = 5 };
    }

    private static short[] ReadPcm(string path)
    {
        using var reader = new BinaryReader(File.OpenRead(path));
        Assert.Equal("RIFF", Encoding.ASCII.GetString(reader.ReadBytes(4)));
        reader.ReadUInt32();
        Assert.Equal("WAVE", Encoding.ASCII.GetString(reader.ReadBytes(4)));
        while (reader.BaseStream.Position + 8 <= reader.BaseStream.Length)
        {
            var id = Encoding.ASCII.GetString(reader.ReadBytes(4));
            var size = reader.ReadUInt32();
            if (id == "data")
            {
                var result = new short[size / 2];
                for (var i = 0; i < result.Length; i++)
                {
                    result[i] = reader.ReadInt16();
                }

                return result;
            }

            reader.BaseStream.Seek(size + (size % 2), SeekOrigin.Current);
        }

        throw new InvalidDataException("No PCM data.");
    }

    private static async Task RunAsync(string executable, string[] args)
    {
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
        foreach (var arg in args)
        {
            start.ArgumentList.Add(arg);
        }

        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch
        {
            if (!process.HasExited)
            {
                process.Kill(true);
            }

            throw;
        }

        Assert.True(process.ExitCode == 0, await error);
    }
}
