namespace NootBook.Application.Analysis;

/// <summary>Analyzes subtitle text in batches. Implementations live in Infrastructure.</summary>
public interface IAiSubtitleAnalyzer
{
    /// <summary>Provider + model + prompt version; part of the analysis cache key.</summary>
    string CacheKey { get; }

    /// <summary>Analyzes one batch. Results are validated by the caller before being stored.</summary>
    Task<IReadOnlyList<DialogueAnalysisResult>> AnalyzeAsync(SubtitleAnalysisBatch batch, CancellationToken cancellationToken = default);
}
