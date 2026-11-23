using System.Text;
using System.Text.Json;

namespace NootBook.Application.Analysis;

/// <summary>Consistent approximate input budgeting for batch planning and connection testing.</summary>
public static class SubtitlePromptBudget
{
    // Allowance for the system instruction, response schema, and protocol envelope.
    private const int FixedPromptAllowance = 1200;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>Estimates tokens from the serialized subtitle JSON and fixed prompt overhead.</summary>
    public static int Estimate(SubtitleAnalysisBatch batch) => EstimateJson(batch);

    /// <summary>Estimates the request size for an in-place explanation.</summary>
    public static int Estimate(SubtitleExplanationRequest request) => EstimateJson(request);

    private static int EstimateJson<T>(T input) =>
        FixedPromptAllowance + (Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(input, JsonOptions)) + 2) / 3;
}
