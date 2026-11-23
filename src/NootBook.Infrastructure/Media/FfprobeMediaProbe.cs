using System.Globalization;
using System.Text.Json;
using NootBook.Application.Media;

namespace NootBook.Infrastructure.Media;

/// <summary>ffprobe adapter. Normalizes non-zero container start times to a zero-based playback timeline.</summary>
/// <param name="executable">ffprobe executable name or path.</param>
public sealed class FfprobeMediaProbe(string executable = "ffprobe") : IMediaProbe
{
    private const double OriginToleranceSeconds = 0.1;

    /// <inheritdoc />
    public async Task<MediaInfo> ProbeAsync(string path, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("Media file not found.", path);
        }

        var json = await MediaProcess.RunAsync(
            executable,
            ["-v", "error", "-show_entries", "format=duration,start_time:stream=codec_type,start_time,duration:stream_tags=DURATION",
                "-of", "json", Path.GetFullPath(path)],
            cancellationToken);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (!root.TryGetProperty("format", out var format) || Number(format, "duration") is not { } seconds ||
            seconds <= 0 || seconds > TimeSpan.MaxValue.TotalSeconds)
        {
            throw new InvalidDataException("Media duration is missing or invalid.");
        }

        var streams = root.GetProperty("streams").EnumerateArray()
            .Where(s => s.TryGetProperty("codec_type", out var type) && type.GetString() is "audio" or "video")
            .ToArray();
        var origin = Number(format, "start_time") ?? 0;
        if (Math.Abs(origin) > OriginToleranceSeconds)
        {
            seconds = NormalizedDuration(streams, origin, seconds);
        }

        var audioCount = streams.Count(s => s.GetProperty("codec_type").GetString() == "audio");
        return new MediaInfo((long)Math.Round(seconds * 1000), audioCount);
    }

    // Container duration semantics differ for shifted timestamps; use each stream's real end relative to the origin.
    private static double NormalizedDuration(JsonElement[] streams, double origin, double containerSeconds)
    {
        var ends = streams.Select(stream =>
        {
            var streamStart = Number(stream, "start_time") ?? origin;
            if (Number(stream, "duration") is { } streamDuration)
            {
                return streamStart + streamDuration - origin;
            }

            if (stream.TryGetProperty("tags", out var tags) && tags.TryGetProperty("DURATION", out var tag) && ParseClock(tag.GetString()) is { } end)
            {
                return end - origin;
            }

            throw new InvalidDataException("Cannot normalize non-zero media timestamps; remux to a zero-based timeline first.");
        }).ToArray();

        var seconds = ends.Length == 0 ? containerSeconds : ends.Max();
        return double.IsFinite(seconds) && seconds > 0
            ? seconds
            : throw new InvalidDataException("Invalid normalized media duration.");
    }

    private static double? Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out var property) &&
        double.TryParse(property.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) &&
        double.IsFinite(value) ? value : null;

    private static double? ParseClock(string? value)
    {
        var parts = value?.Split(':');
        if (parts is not { Length: 3 } ||
            !double.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var hours) ||
            !double.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var minutes) ||
            !double.TryParse(parts[2], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var seconds))
        {
            return null;
        }

        return (hours * 3600) + (minutes * 60) + seconds;
    }
}
