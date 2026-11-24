using System.Globalization;
using NootBook.Application.Media;

namespace NootBook.Infrastructure.Media;

/// <summary>
/// FFmpeg adapter. Re-encodes (never stream-copies) so slice boundaries are accurate, writes to a temporary file,
/// verifies it with ffprobe and only then moves it into place.
/// </summary>
/// <param name="ffmpegPath">ffmpeg executable name or path.</param>
/// <param name="probe">Probe used to verify the written clip.</param>
public sealed class FfmpegAudioClipExtractor(string ffmpegPath, IMediaProbe probe) : IAudioClipExtractor
{
    private const int DurationToleranceMs = 100;

    /// <inheritdoc />
    public async Task<ExtractedAudio> ExtractAsync(AudioClipRequest request, CancellationToken cancellationToken = default)
    {
        var output = Path.GetFullPath(request.OutputPath);
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        var extension = Path.GetExtension(output);
        var temporary = $"{output}.{Guid.NewGuid():N}.tmp{extension}";
        try
        {
            await MediaProcess.RunAsync(ffmpegPath, BuildArguments(request, temporary), cancellationToken);
            var clip = await probe.ProbeAsync(temporary, cancellationToken);
            if (clip.AudioTrackCount != 1 || Math.Abs(clip.DurationMs - request.Range.Duration.TotalMilliseconds) > DurationToleranceMs)
            {
                throw new InvalidDataException($"Extracted audio is invalid: {clip.AudioTrackCount} tracks, {clip.DurationMs} ms.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, output, overwrite: true);
            return new ExtractedAudio(output, clip.DurationMs);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    /// <summary>Writes a slower or faster copy of a clip without changing its pitch.</summary>
    /// <param name="inputPath">Source clip.</param>
    /// <param name="outputPath">WAV file to write; replaced only after FFmpeg succeeds.</param>
    /// <param name="tempo">Playback rate between 0.5 and 2.</param>
    /// <param name="cancellationToken">Cancels FFmpeg.</param>
    public async Task ChangeTempoAsync(string inputPath, string outputPath, double tempo, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(tempo, 0.5);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(tempo, 2);
        var output = Path.GetFullPath(outputPath);
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        var temporary = $"{output}.{Guid.NewGuid():N}.tmp.wav";
        try
        {
            await MediaProcess.RunAsync(ffmpegPath,
            [
                "-nostdin", "-hide_banner", "-loglevel", "error", "-y", "-i", Path.GetFullPath(inputPath),
                "-filter:a", $"atempo={tempo.ToString("0.###", CultureInfo.InvariantCulture)}", "-c:a", "pcm_s16le", temporary,
            ], cancellationToken);
            File.Move(temporary, output, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    private static List<string> BuildArguments(AudioClipRequest request, string outputPath)
    {
        List<string> arguments =
        [
            "-nostdin", "-hide_banner", "-loglevel", "error", "-y",
            "-ss", Seconds(request.Range.StartMs), "-i", Path.GetFullPath(request.MediaPath),
            "-t", Seconds((long)request.Range.Duration.TotalMilliseconds),
            "-map", $"0:a:{request.AudioTrack}", "-vn", "-ar", "48000", "-ac", "1",
        ];
        arguments.AddRange(request.Format switch
        {
            AudioFormat.Wav => ["-c:a", "pcm_s16le"],
            AudioFormat.Opus => ["-c:a", "libopus", "-b:a", "48k"],
            _ => throw new ArgumentOutOfRangeException(nameof(request), request.Format, "Unsupported audio format."),
        });
        arguments.Add(outputPath);
        return arguments;
    }

    private static string Seconds(long milliseconds) => (milliseconds / 1000d).ToString("0.000", CultureInfo.InvariantCulture);
}
