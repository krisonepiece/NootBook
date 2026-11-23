namespace NootBook.Application.Media;

/// <summary>Probed facts about a local media file.</summary>
/// <param name="DurationMs">Normalized playback duration.</param>
/// <param name="AudioTrackCount">Number of audio streams.</param>
public sealed record MediaInfo(long DurationMs, int AudioTrackCount);

/// <summary>Reads duration and stream information from local media.</summary>
public interface IMediaProbe
{
    /// <summary>Probes a local file. Nothing is uploaded.</summary>
    Task<MediaInfo> ProbeAsync(string path, CancellationToken cancellationToken = default);
}
