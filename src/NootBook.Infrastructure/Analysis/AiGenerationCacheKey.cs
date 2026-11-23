using System.Security.Cryptography;
using System.Text.Json;
using NootBook.Application.Analysis;

namespace NootBook.Infrastructure.Analysis;

internal static class AiGenerationCacheKey
{
    internal static string For(AiConfiguration configuration)
    {
        var options = configuration.Options;
        var context = configuration.Provider == AiProvider.Ollama ? options.OllamaContextLength : null;
        var completionField = configuration.Provider == AiProvider.OpenAICompatible &&
            options.MaxOutputTokens is not null && options.UseMaxCompletionTokens;
        if (options.MaxOutputTokens is null && options.Temperature is null && context is null)
            return "";

        var settings = JsonSerializer.SerializeToUtf8Bytes(new { options.MaxOutputTokens, options.Temperature, context, completionField });
        return ":options:" + Convert.ToHexString(SHA256.HashData(settings));
    }
}
