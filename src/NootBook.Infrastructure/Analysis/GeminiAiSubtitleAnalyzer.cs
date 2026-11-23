using System.Text.Json;
using NootBook.Application.Analysis;

namespace NootBook.Infrastructure.Analysis;

/// <summary>Gemini generateContent adapter. Sends only the subtitle DTO and never includes credentials in URLs or errors.</summary>
public sealed class GeminiAiSubtitleAnalyzer : IAiSubtitleAnalyzer, ISubtitleTranslationProvider, ISubtitleExplanationProvider
{
    private readonly HttpClient httpClient;
    private readonly AiConfiguration configuration;
    private readonly Uri endpoint;
    private readonly TimeSpan requestTimeout;

    /// <summary>Creates a production adapter using Google's HTTPS endpoint.</summary>
    /// <param name="httpClient">Application-owned reusable client. Redirects must be disabled.</param>
    /// <param name="configuration">Validated, machine-local credentials and model.</param>
    public GeminiAiSubtitleAnalyzer(HttpClient httpClient, AiConfiguration configuration)
        : this(httpClient, configuration, new Uri("https://generativelanguage.googleapis.com/"),
            TimeSpan.FromSeconds(configuration.Options.TimeoutSeconds ?? AiAnalysisOptions.DefaultTimeoutSeconds))
    {
    }

    internal GeminiAiSubtitleAnalyzer(HttpClient httpClient, AiConfiguration configuration, Uri baseUri, TimeSpan requestTimeout)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(configuration);
        if (baseUri != new Uri("https://generativelanguage.googleapis.com/") &&
            !(baseUri.IsLoopback && baseUri.Scheme == Uri.UriSchemeHttp))
        {
            throw new ArgumentException("Only Google's HTTPS endpoint or a loopback test server is permitted.", nameof(baseUri));
        }

        this.httpClient = httpClient;
        this.configuration = configuration;
        this.requestTimeout = requestTimeout;
        endpoint = new Uri(baseUri, $"v1beta/models/{configuration.Model}:generateContent");
    }

    /// <inheritdoc />
    public string CacheKey => $"gemini:{configuration.Model}:generate-content-v1:prompt-v5" +
        AiGenerationCacheKey.For(configuration);

    /// <inheritdoc />
    public async Task<IReadOnlyList<DialogueAnalysisResult>> AnalyzeAsync(SubtitleAnalysisBatch batch, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(batch);
        var text = await SendStructuredAsync(batch, LearningCardResponse.InstructionFor(batch),
            LearningCardResponse.ResponseSchema, cancellationToken);
        return LearningCardResponse.Parse(text, batch, "Gemini");
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SubtitleTranslationFix>> RepairAsync(SubtitleTranslationBatch batch, CancellationToken cancellationToken) =>
        SubtitleTranslationResponse.Parse(await SendStructuredAsync(SubtitleTranslationResponse.InputFor(batch),
            SubtitleTranslationResponse.InstructionFor(batch), SubtitleTranslationResponse.SchemaFor(batch), cancellationToken), batch);

    /// <inheritdoc />
    public async Task<SubtitleExplanation> ExplainAsync(SubtitleExplanationRequest request, CancellationToken cancellationToken) =>
        SubtitleExplanationResponse.Parse(await SendStructuredAsync(request, SubtitleExplanationResponse.Instruction,
            SubtitleExplanationResponse.Schema, cancellationToken, LearningCardResponse.RequestOptions));

    private async Task<string> SendStructuredAsync<T>(T batch, string instruction, object schema, CancellationToken cancellationToken,
        JsonSerializerOptions? inputOptions = null)
    {
        var payload = JsonSerializer.Serialize(new
        {
            systemInstruction = new { parts = new[] { new { text = instruction } } },
            contents = new[] { new { role = "user", parts = new[] { new { text = JsonSerializer.Serialize(batch, inputOptions ?? LearningCardResponse.JsonOptions) } } } },
            generationConfig = new
            {
                responseMimeType = "application/json",
                responseJsonSchema = schema,
                maxOutputTokens = configuration.Options.MaxOutputTokens ?? 16_384,
                configuration.Options.Temperature,
            },
        }, LearningCardResponse.RequestOptions);
        var json = await AiAnalysisHttp.SendAsync(httpClient, endpoint, payload, "Gemini", requestTimeout,
            request => request.Headers.Add("x-goog-api-key", configuration.GetApiKey()), cancellationToken);
        return ReadText(json);
    }

    private static string ReadText(byte[] json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.TryGetProperty("promptFeedback", out var feedback) && feedback.TryGetProperty("blockReason", out _))
            {
                throw new InvalidDataException("Gemini blocked this batch. Check the subtitles against the content policy. The batch was not saved.");
            }

            var candidates = root.GetProperty("candidates");
            if (candidates.GetArrayLength() == 1 && candidates[0].GetProperty("finishReason").GetString() == "MAX_TOKENS")
            {
                throw AiOutputLimit.Truncated("Gemini reached the output limit before finishing this batch. The batch was not saved.");
            }

            if (candidates.GetArrayLength() != 1 || candidates[0].GetProperty("finishReason").GetString() != "STOP")
            {
                throw new InvalidDataException("Gemini did not complete this batch. It may have reached the output limit or blocked the content. The batch was not saved.");
            }

            return string.Concat(candidates[0].GetProperty("content").GetProperty("parts").EnumerateArray()
                .Where(p => !p.TryGetProperty("thought", out var thought) || !thought.GetBoolean())
                .Select(p => p.GetProperty("text").GetString()));
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new InvalidDataException("The Gemini response format is invalid. The batch was not saved.");
        }
    }
}
