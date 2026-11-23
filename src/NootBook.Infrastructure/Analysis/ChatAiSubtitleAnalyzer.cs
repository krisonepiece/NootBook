using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NootBook.Application.Analysis;

namespace NootBook.Infrastructure.Analysis;

internal sealed class ChatAiSubtitleAnalyzer(HttpClient client, AiConfiguration configuration) :
    IAiSubtitleAnalyzer, IChatConnectionProbe, ISubtitleTranslationProvider, ISubtitleExplanationProvider
{
    private static readonly string SchemaInstruction = "\nJSON schema:\n" +
        JsonSerializer.Serialize(LearningCardResponse.ResponseSchema, LearningCardResponse.JsonOptions);

    private readonly string provider = configuration.Provider.ToString();

    public string CacheKey { get; } =
        $"{configuration.Provider.ToString().ToLowerInvariant()}:{configuration.Model}:" +
        $"{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(configuration.Endpoint.AbsoluteUri)))}:chat-v3" +
        AiGenerationCacheKey.For(configuration);

    public async Task ProbeAsync(CancellationToken cancellationToken = default)
    {
        var payload = new { model = configuration.Model, messages = new[] { new { role = "user", content = "Hello" } } };
        var json = await AiAnalysisHttp.SendAsync(client, configuration.Endpoint,
            JsonSerializer.Serialize(payload), provider,
            TimeSpan.FromSeconds(configuration.Options.TimeoutSeconds ?? AiAnalysisOptions.DefaultTimeoutSeconds), SetHeaders, cancellationToken);
        if (string.IsNullOrWhiteSpace(ReadText(json)))
            throw new InvalidDataException("The endpoint returned an empty chat response.");
    }

    public async Task<IReadOnlyList<DialogueAnalysisResult>> AnalyzeAsync(SubtitleAnalysisBatch batch, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(batch);
        var compatible = configuration.Provider == AiProvider.OpenAICompatible;
        var aliases = compatible ? batch.Items.Select((item, index) => new { Key = $"L{index + 1:00}", item.DialogueId })
            .ToDictionary(item => item.Key, item => item.DialogueId, StringComparer.Ordinal) : null;
        object input = compatible ? new
        {
            batch.SourceLanguage, batch.TargetLanguage,
            Items = batch.Items.Select((item, index) => new { item.DialogueId, item.OriginalText, item.Translation, SourceAlias = $"L{index + 1:00}" }),
            batch.Before, batch.After,
            batch.CardKinds,
        } : batch;
        var content = JsonSerializer.Serialize(input, compatible ? LearningCardResponse.RequestOptions : LearningCardResponse.JsonOptions);
        var instruction = LearningCardResponse.InstructionFor(batch) + SchemaInstruction;
        var text = await SendStructuredAsync(content, instruction +
            (compatible ? "\nIf source aliases are provided, return the exact alias in dialogueId. Copy quote verbatim from that source." : ""),
            LearningCardResponse.ResponseSchema, cancellationToken, instruction);
        return LearningCardResponse.Parse(text, batch, provider, aliases);
    }

    public async Task<IReadOnlyList<SubtitleTranslationFix>> RepairAsync(SubtitleTranslationBatch batch, CancellationToken cancellationToken)
    {
        var schema = SubtitleTranslationResponse.SchemaFor(batch);
        var instruction = SubtitleTranslationResponse.InstructionFor(batch) + "\nJSON schema:\n" +
            JsonSerializer.Serialize(schema, LearningCardResponse.JsonOptions);
        return SubtitleTranslationResponse.Parse(await SendStructuredAsync(
            JsonSerializer.Serialize(SubtitleTranslationResponse.InputFor(batch), LearningCardResponse.JsonOptions),
            instruction, schema, cancellationToken, instruction), batch);
    }

    public async Task<SubtitleExplanation> ExplainAsync(SubtitleExplanationRequest request, CancellationToken cancellationToken)
    {
        var schema = SubtitleExplanationResponse.Schema;
        var instruction = SubtitleExplanationResponse.Instruction + "\nJSON schema:\n" +
            JsonSerializer.Serialize(schema, LearningCardResponse.JsonOptions);
        return SubtitleExplanationResponse.Parse(await SendStructuredAsync(
            JsonSerializer.Serialize(request, LearningCardResponse.RequestOptions), instruction, schema, cancellationToken, instruction));
    }

    private async Task<string?> SendStructuredAsync(string content, string instruction, object schema,
        CancellationToken cancellationToken, string claudeInstruction)
    {
        var user = new { role = "user", content };
        var messages = new[] { new { role = "system", content = instruction }, user };
        var model = configuration.Model;
        var settings = configuration.Options;
        var temperature = settings.Temperature;
        var output = settings.MaxOutputTokens;
        object payload = configuration.Provider switch
        {
            AiProvider.Claude => new { model, max_tokens = output ?? 16_384, system = claudeInstruction, messages = new[] { user } },
            AiProvider.Ollama => new
            {
                model, messages, stream = false, format = schema,
                options = output is null && temperature is null && settings.OllamaContextLength is null
                    ? null : new { num_predict = output, temperature, num_ctx = settings.OllamaContextLength },
            },
            AiProvider.OpenAI => new { model, messages, stream = false, response_format = new { type = "json_object" },
                max_completion_tokens = output, temperature },
            _ => new { model, messages, stream = false, temperature,
                max_tokens = settings.UseMaxCompletionTokens ? null : output,
                max_completion_tokens = settings.UseMaxCompletionTokens ? output : null },
        };

        var json = await AiAnalysisHttp.SendAsync(client, configuration.Endpoint,
            JsonSerializer.Serialize(payload, LearningCardResponse.RequestOptions), provider,
            TimeSpan.FromSeconds(settings.TimeoutSeconds ?? AiAnalysisOptions.DefaultTimeoutSeconds),
            SetHeaders, cancellationToken);
        // Models without enforced JSON output (Claude, many compatible servers) often wrap it in a Markdown fence.
        var text = ReadText(json);
        return text is null ? null : StripJsonFence(text);
    }

    private void SetHeaders(HttpRequestMessage request)
    {
        var key = configuration.GetApiKey();
        if (configuration.Provider == AiProvider.Claude)
        {
            request.Headers.Add("anthropic-version", "2023-06-01");
            request.Headers.Add("x-api-key", key);
        }
        else if (key.Length > 0)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        }
    }

    private string? ReadText(byte[] json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (configuration.Provider == AiProvider.Claude && root.TryGetProperty("stop_reason", out var stop) &&
                stop.ValueKind == JsonValueKind.String && stop.GetString() == "max_tokens" ||
                configuration.Provider == AiProvider.Ollama && root.TryGetProperty("done_reason", out var done) &&
                done.ValueKind == JsonValueKind.String && done.GetString() == "length")
                throw Truncated();

            return configuration.Provider switch
            {
                AiProvider.Claude when root.GetProperty("stop_reason").GetString() == "end_turn" =>
                    string.Concat(root.GetProperty("content").EnumerateArray()
                        .Where(block => block.GetProperty("type").GetString() == "text")
                        .Select(block => block.GetProperty("text").GetString())),
                AiProvider.Ollama when root.GetProperty("done").GetBoolean() &&
                    (!root.TryGetProperty("done_reason", out var reason) || reason.GetString() == "stop") =>
                    root.GetProperty("message").GetProperty("content").GetString(),
                AiProvider.OpenAI or AiProvider.OpenAICompatible => ReadCompletion(root),
                _ => throw new InvalidDataException($"{provider} did not complete the batch. Check the model settings."),
            };
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new InvalidDataException($"The {provider} response format is invalid. The batch was not saved.");
        }
    }

    private string? ReadCompletion(JsonElement root)
    {
        var choices = root.GetProperty("choices");
        if (choices.GetArrayLength() == 1 && choices[0].GetProperty("finish_reason").GetString() == "length")
            throw Truncated();
        if (choices.GetArrayLength() != 1 || choices[0].GetProperty("finish_reason").GetString() != "stop")
        {
            throw new InvalidDataException($"{provider} did not complete the batch. Check the model settings.");
        }

        var message = choices[0].GetProperty("message");
        var text = message.GetProperty("content").GetString();
        if (configuration.Provider == AiProvider.OpenAICompatible && string.IsNullOrWhiteSpace(text))
        {
            throw new InvalidDataException("The endpoint returned no final text. If the model only returned reasoning, check the server reasoning settings or output limit.");
        }

        return text;
    }

    private InvalidDataException Truncated() =>
        AiOutputLimit.Truncated($"{provider} reached the output limit before finishing this batch. The batch was not saved.");

    private static string StripJsonFence(string text)
    {
        text = text.Trim();
        var lineEnd = text.IndexOf('\n');
        if (lineEnd >= 0 && text.EndsWith("```", StringComparison.Ordinal) &&
            text[..lineEnd].Trim() is "```json" or "```")
        {
            return text[(lineEnd + 1)..^3].Trim();
        }

        return text;
    }
}
