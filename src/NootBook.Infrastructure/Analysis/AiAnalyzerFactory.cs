using NootBook.Application.Analysis;

namespace NootBook.Infrastructure.Analysis;

/// <summary>Selects the active AI provider.</summary>
/// <param name="configurationStore">Encrypted credentials.</param>
/// <param name="httpClient">Application-owned client with redirects disabled.</param>
public sealed class AiAnalyzerFactory(IAiConfigurationStore configurationStore, HttpClient httpClient) : IAiAnalyzerFactory
{
    /// <inheritdoc />
    public async Task<IAiSubtitleAnalyzer?> CreateAsync(CancellationToken cancellationToken = default) =>
        await configurationStore.LoadAsync(cancellationToken) is { } configuration ? Create(configuration) : null;

    /// <inheritdoc />
    public IAiSubtitleAnalyzer Create(AiConfiguration configuration) => configuration switch
        {
            { Provider: AiProvider.Gemini } => new GeminiAiSubtitleAnalyzer(httpClient, configuration),
            _ => new ChatAiSubtitleAnalyzer(httpClient, configuration),
        };
}
