using System.Text.Json;

namespace NootBook.Infrastructure.Media;

/// <summary>A subtitle stream and its original container index.</summary>
public sealed record EmbeddedSubtitleTrack(int Index, string Codec, string? Language, string? Title)
{
    /// <summary>Whether FFmpeg can convert the track to text cues without OCR.</summary>
    public bool IsText => Codec is "subrip" or "srt" or "ass" or "ssa" or "mov_text" or "webvtt" or "text" or
        "ttml" or "sami" or "microdvd" or "subviewer" or "subviewer1" or "jacosub" or "mpl2" or "realtext";
}

/// <summary>Reads subtitle stream metadata and converts selected text tracks to SRT.</summary>
public sealed class EmbeddedSubtitles(string ffmpeg, string ffprobe)
{
    /// <summary>Lists both readable text streams and unsupported streams for the picker.</summary>
    public async Task<IReadOnlyList<EmbeddedSubtitleTrack>> ListAsync(string path, CancellationToken token = default)
    {
        var json = await MediaProcess.RunAsync(ffprobe, ["-v", "error", "-select_streams", "s",
            "-show_entries", "stream=index,codec_name:stream_tags=language,title", "-of", "json", Path.GetFullPath(path)], token);
        using var document = JsonDocument.Parse(json);
        return document.RootElement.GetProperty("streams").EnumerateArray().Select(stream =>
        {
            stream.TryGetProperty("tags", out var tags);
            return new EmbeddedSubtitleTrack(stream.GetProperty("index").GetInt32(),
                Read(stream, "codec_name") ?? "", Read(tags, "language"), Read(tags, "title"));
        }).ToArray();
    }

    /// <summary>Extracts a previously selected container stream as SRT.</summary>
    public Task<string> ReadAsync(string path, EmbeddedSubtitleTrack track, CancellationToken token = default)
    {
        if (!track.IsText || track.Index < 0)
            throw new ArgumentException("Select a supported text subtitle track.", nameof(track));
        return MediaProcess.RunAsync(ffmpeg, ["-nostdin", "-v", "error", "-i", Path.GetFullPath(path),
            "-map", $"0:{track.Index}", "-c:s", "srt", "-f", "srt", "pipe:1"], token);
    }

    private static string? Read(JsonElement item, string key) => item.ValueKind == JsonValueKind.Object &&
        item.TryGetProperty(key, out var value) ? value.GetString() : null;
}
