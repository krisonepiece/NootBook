namespace NootBook.Application.Analysis;

/// <summary>Creates an analyzer from the current local configuration.</summary>
public interface IAiAnalyzerFactory
{
    /// <summary>Creates an analyzer for the same configuration snapshot shown in the UI.</summary>
    IAiSubtitleAnalyzer Create(AiConfiguration configuration);

    /// <summary>Loads the active provider from local settings.</summary>
    /// <param name="cancellationToken">Cancels configuration access.</param>
    /// <returns>The selected analyzer, or null when analysis is disabled.</returns>
    Task<IAiSubtitleAnalyzer?> CreateAsync(CancellationToken cancellationToken = default);
}
