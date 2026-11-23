namespace NootBook.Application.Analysis;

/// <summary>Optional per-profile settings. Null values preserve the existing defaults.</summary>
/// <param name="BatchSize">Maximum core subtitles per request.</param>
/// <param name="MaxPromptTokens">Estimated input token budget.</param>
/// <param name="MaxOutputTokens">Provider output token limit.</param>
/// <param name="TimeoutSeconds">Timeout for one HTTP attempt.</param>
/// <param name="Temperature">Optional sampling temperature.</param>
/// <param name="UseMaxCompletionTokens">Use max_completion_tokens on compatible endpoints.</param>
/// <param name="OllamaContextLength">Optional Ollama num_ctx setting.</param>
public sealed record AiAnalysisOptions(int? BatchSize = null, int? MaxPromptTokens = null, int? MaxOutputTokens = null,
    int? TimeoutSeconds = null, decimal? Temperature = null, bool UseMaxCompletionTokens = false, int? OllamaContextLength = null)
{
    /// <summary>Default maximum core subtitles per provider request.</summary>
    public const int DefaultBatchSize = 20;

    /// <summary>Default HTTP attempt timeout in seconds.</summary>
    public const int DefaultTimeoutSeconds = 120;

    /// <summary>Checks settings before saving or sending a test.</summary>
    public void Validate(AiProvider provider)
    {
        if (BatchSize is < 1 or > Notebooks.BuildNotebook.BuildNotebookRequest.MaxBatchSize)
            throw new ArgumentException("Batch size must be between 1 and 80 dialogue lines.");
        if (MaxPromptTokens is < 1 || MaxOutputTokens is < 1 || OllamaContextLength is < 1)
            throw new ArgumentException("Token limits must be positive integers.");
        if (TimeoutSeconds is < 1 or > 1800)
            throw new ArgumentException("Request timeout must be between 1 and 1800 seconds.");
        if (provider == AiProvider.Claude && Temperature is not null)
            throw new ArgumentException("Claude uses its service defaults for sampling.");
        if (Temperature is < 0 or > 2)
            throw new ArgumentException("Temperature must be between 0 and 2.");
    }
}
