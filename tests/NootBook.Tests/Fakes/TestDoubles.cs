using NootBook.Application.Analysis;
using NootBook.Application.Media;

namespace NootBook.Tests.Fakes;

/// <summary>Counts batches, can inject a failure on a given call, or return wrong IDs.</summary>
public sealed class RecordingAnalyzer : IAiSubtitleAnalyzer
{
    public string CacheKey => "test-provider-v1";

    public int Calls { get; private set; }

    public int? FailOnCall { get; set; }

    public bool InvalidIds { get; init; }
    public int? InvalidIdsOnCall { get; init; }

    public int? TruncateAbove { get; init; }

    public Task<IReadOnlyList<DialogueAnalysisResult>> AnalyzeAsync(SubtitleAnalysisBatch batch, CancellationToken cancellationToken = default)
    {
        Calls++;
        if (Calls == FailOnCall)
        {
            throw new IOException("Injected temporary failure.");
        }

        if (batch.Items.Count > TruncateAbove)
        {
            throw AiOutputLimit.Truncated("Injected output limit.");
        }

        IReadOnlyList<DialogueAnalysisResult> results = batch.Items
            .Select(item => new DialogueAnalysisResult(InvalidIds || Calls == InvalidIdsOnCall ? Guid.NewGuid() : item.DialogueId, new("Test", [])))
            .ToArray();
        return Task.FromResult(results);
    }
}

public sealed class NeverProbe : IMediaProbe
{
    public Task<MediaInfo> ProbeAsync(string path, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("No media should be probed.");
}

public sealed class NeverExtractor : IAudioClipExtractor
{
    public Task<ExtractedAudio> ExtractAsync(AudioClipRequest request, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("Text-only builds must not extract media.");
}

public sealed class CountingExtractor(IAudioClipExtractor inner) : IAudioClipExtractor
{
    public int Count { get; private set; }

    public Task<ExtractedAudio> ExtractAsync(AudioClipRequest request, CancellationToken cancellationToken = default)
    {
        Count++;
        return inner.ExtractAsync(request, cancellationToken);
    }
}
