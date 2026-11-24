using NootBook.Application.Common;
using NootBook.Application.Learning;
using NootBook.Application.Media;
using NootBook.Domain.Common;
using NootBook.Infrastructure.Media;

namespace NootBook.Desktop.Services;

/// <summary>
/// Cuts a card's subtitle span from local media linked on this device when the notebook has no saved clip.
/// Clips live in the per-user cache, so practice never changes the notebook or its revision.
/// </summary>
internal static class PracticeAudioCache
{
    private static readonly string Root = LocalApplicationStorage.GetPath("PracticeAudio");
    private static readonly SemaphoreSlim Gate = new(1);

    /// <summary>Whether a clip for this card's current span is already cached.</summary>
    internal static bool Contains(StudyCardEntry entry) => PathFor(entry) is { } path && File.Exists(path);

    /// <summary>Returns a cached clip, cutting it first when needed; null when the entry has no linked media span.</summary>
    internal static async Task<string?> GetAsync(StudyCardEntry entry, CancellationToken token = default)
    {
        if (PathFor(entry) is not { } path || entry.MediaPath is not { } media || !File.Exists(media))
            return null;
        await Gate.WaitAsync(token);
        try
        {
            if (File.Exists(path))
                return path;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var padding = DesktopPreferences.Load().AudioPaddingMs;
            var start = Math.Max(0, entry.StartMs!.Value - padding);
            var probe = new FfprobeMediaProbe(MediaToolLocator.Resolve("ffprobe"));
            var duration = (await probe.ProbeAsync(media, token)).DurationMs;
            var end = duration > 0 ? Math.Min(duration, entry.EndMs!.Value + padding) : entry.EndMs!.Value + padding;
            if (start >= end)
                return null;
            await new FfmpegAudioClipExtractor(MediaToolLocator.Resolve("ffmpeg"), probe).ExtractAsync(
                new AudioClipRequest(media, TimeRange.FromMilliseconds(start, end), 0, AudioFormat.Wav, path), token);
            return path;
        }
        finally { Gate.Release(); }
    }

    /// <summary>Whether FFmpeg and ffprobe are installed, so clips can be cut or slowed without asking.</summary>
    internal static bool ToolsReady => MediaExecutable.Find(MediaToolLocator.Resolve("ffmpeg")) is not null &&
        MediaExecutable.Find(MediaToolLocator.Resolve("ffprobe")) is not null;

    /// <summary>Returns a cached copy of <paramref name="clip"/> played at <paramref name="tempo"/>.</summary>
    internal static async Task<string> SlowAsync(string clip, double tempo, CancellationToken token = default)
    {
        var info = new FileInfo(clip);
        var key = Sha256.OfText($"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}|{tempo}")[..16];
        var path = Path.Combine(Root, "slow", $"{key}.wav");
        await Gate.WaitAsync(token);
        try
        {
            if (!File.Exists(path))
                await new FfmpegAudioClipExtractor(MediaToolLocator.Resolve("ffmpeg"), new FfprobeMediaProbe(MediaToolLocator.Resolve("ffprobe")))
                    .ChangeTempoAsync(clip, path, tempo, token);
            return path;
        }
        finally { Gate.Release(); }
    }

    // The file name follows the media identity and span, so an edited subtitle time or a relinked video cuts a new clip.
    private static string? PathFor(StudyCardEntry entry)
    {
        if (entry is not { MediaPath: { Length: > 0 } media, StartMs: { } start, EndMs: { } end } || start >= end)
            return null;
        var key = Sha256.OfText($"{Path.GetFullPath(media)}|{start}|{end}")[..16];
        return Path.Combine(Root, entry.NotebookId.ToString("N"), $"{entry.ItemId:N}-{key}.wav");
    }
}
