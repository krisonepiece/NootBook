using NootBook.Domain.Common;

namespace NootBook.Application.Media;

/// <summary>Output audio encoding.</summary>
public enum AudioFormat
{
    /// <summary>Opus, 48 kbps mono.</summary>
    Opus,

    /// <summary>PCM 16-bit WAV.</summary>
    Wav,
}

/// <summary>What to cut: an already padded range from one audio track.</summary>
/// <param name="MediaPath">Local media file.</param>
/// <param name="Range">Slice range, padding included.</param>
/// <param name="AudioTrack">Zero-based audio stream index.</param>
/// <param name="Format">Output encoding.</param>
/// <param name="OutputPath">Final file path; written atomically.</param>
public sealed record AudioClipRequest(string MediaPath, TimeRange Range, int AudioTrack, AudioFormat Format, string OutputPath);

/// <summary>Verified audio slice.</summary>
/// <param name="Path">Written file.</param>
/// <param name="DurationMs">Probed duration.</param>
public sealed record ExtractedAudio(string Path, long DurationMs);

/// <summary>Cuts and verifies audio slices from local media.</summary>
public interface IAudioClipExtractor
{
    /// <summary>Extracts one slice. Existing output is replaced only after verification succeeds.</summary>
    Task<ExtractedAudio> ExtractAsync(AudioClipRequest request, CancellationToken cancellationToken = default);
}
