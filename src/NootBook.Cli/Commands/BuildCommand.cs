using NootBook.Application.Media;
using NootBook.Application.Notebooks.BuildNotebook;
using NootBook.Application.Persistence;
using NootBook.Cli.Exports;
using NootBook.Domain.Media;
using NootBook.Infrastructure.Media;
using NootBook.Infrastructure.Persistence;
using NootBook.Infrastructure.Subtitles;
using NootBook.Package.Manifests;
using NootBook.Package.Sqlite;
using NootBook.Package.Writers;

namespace NootBook.Cli.Commands;

/// <summary>Runs <c>build</c>, <c>resume</c> and <c>generate</c>: composes adapters and invokes the BuildNotebook use case.</summary>
internal static class BuildCommand
{
    /// <summary>Executes the command and returns the process exit code.</summary>
    public static async Task<int> RunAsync(CliOptions options, CancellationToken cancellationToken)
    {
        if (options.Has("--video") && options.Has("--media"))
        {
            throw new ArgumentException("Use either --video or --media.");
        }

        if (options.Has("--audio-dir") && !options.Has("--out"))
        {
            throw new ArgumentException("--audio-dir requires --out. build stores clips under --work/audio.");
        }

        var store = new JsonWorkStore();
        var request = options.Command == "resume"
            ? await LoadStoredRequestAsync(options, store, cancellationToken)
            : CreateRequest(options);
        ValidateOutputs(options, request);

        // Media tool paths are machine settings, not job data, so resume may pass different ones.
        var probe = new FfprobeMediaProbe(options.Get("--ffprobe") ?? MediaToolLocator.Resolve("ffprobe"));
        var handler = new BuildNotebookHandler(
            new SrtSubtitleParser(),
            null,
            store,
            new SqliteNotebookRepository(),
            probe,
            new FfmpegAudioClipExtractor(options.Get("--ffmpeg") ?? MediaToolLocator.Resolve("ffmpeg"), probe));
        var (notebook, summary) = await handler.HandleAsync(request, Console.WriteLine, cancellationToken);

        if (options.FullPath("--out") is { } outputPath)
        {
            await LegacyNotebookJsonExporter.ExportAsync(notebook, request.WorkDirectory, outputPath, options.FullPath("--audio-dir"), cancellationToken);
        }

        if (options.FullPath("--package") is { } packagePath)
        {
            await new PinPackWriter().WriteAsync(notebook, packagePath, request.WorkDirectory, cancellationToken);
        }

        Console.WriteLine($"Generated {summary.DialogueCount} dialogues: {Path.Combine(request.WorkDirectory, WorkDirectoryLayout.Notebook)}");
        Console.WriteLine(
            $"Alignment: {summary.Matched} matched, {summary.NeedsReview} need review, {summary.Unmatched} unmatched, {summary.Reviewed} reviewed.");
        Console.WriteLine(
            $"Audio clips: {summary.AudioClips} ({summary.CachedAudioClips} cached).");
        Console.WriteLine("Review alignment-review.json before learning or sharing.");
        return 0;
    }

    private static async Task<BuildNotebookRequest> LoadStoredRequestAsync(CliOptions options, JsonWorkStore store, CancellationToken cancellationToken)
    {
        var work = Path.GetFullPath(options.Required("--work"));
        var state = await store.LoadAsync(work, cancellationToken) ?? throw new FileNotFoundException($"No {WorkDirectoryLayout.JobState} found.");
        return state.Request with { WorkDirectory = work };
    }

    private static BuildNotebookRequest CreateRequest(CliOptions options)
    {
        var work = options.FullPath("--work") ?? (options.Command == "generate"
            ? Path.GetFullPath(options.Required("--out")) + ".work"
            : throw new ArgumentException("Missing --work."));
        var source = new SubtitleInput(
            options.Required("--source"), options.Required("--source-lang"), options.Number("--source-offset-ms") ?? 0);
        var target = new SubtitleInput(
            options.Required("--target"), options.Required("--target-lang"), options.Number("--target-offset-ms") ?? 0);
        return new BuildNotebookRequest(source, target, options.Get("--title") ?? Path.GetFileNameWithoutExtension(source.Path), work)
        {
            MediaPath = options.FullPath("--video") ?? options.FullPath("--media"),
            MediaKind = options.Enum<MediaKind>("--kind") ?? MediaKind.Video,
            AudioTrack = options.Number("--audio-track") ?? 0,
            PaddingMs = options.Number("--padding-ms") ?? 100,
            AudioFormat = options.Enum<AudioFormat>("--audio-format") ?? AudioFormat.Opus,
            AlignmentPath = options.FullPath("--alignment"),
            From = options.Number("--from"),
            To = options.Number("--to"),
        };
    }

    // Reject outputs that could overwrite an input, a checkpoint or each other.
    private static void ValidateOutputs(CliOptions options, BuildNotebookRequest request)
    {
        string?[] inputs = [Path.GetFullPath(request.Source.Path),
            request.Target is { } target ? Path.GetFullPath(target.Path) : null, request.MediaPath, request.AlignmentPath];
        foreach (var (key, extension) in new[] { ("--out", ".json"), ("--package", PinPackManifest.FileExtension) })
        {
            if (options.FullPath(key) is not { } output)
            {
                continue;
            }

            if (!string.Equals(Path.GetExtension(output), extension, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException($"{key} must use the {extension} extension.");
            }

            var collidesWithInput = inputs.OfType<string>().Any(p => string.Equals(Path.GetFullPath(p), output, StringComparison.OrdinalIgnoreCase));
            if (collidesWithInput || (key == "--package" && WorkDirectoryLayout.IsReserved(request.WorkDirectory, output)))
            {
                throw new ArgumentException($"{key} collides with an input/checkpoint.");
            }

            if (key == "--out" && WorkDirectoryLayout.IsReserved(request.WorkDirectory, output) &&
                !string.Equals(output, Path.Combine(request.WorkDirectory, WorkDirectoryLayout.Notebook), StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("--out collides with an input/checkpoint.");
            }
        }

        if (options.FullPath("--package") is { } package && string.Equals(package, options.FullPath("--out"), StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Package path collides with notebook JSON.");
        }
    }
}
