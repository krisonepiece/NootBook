namespace NootBook.Application.Analysis;

/// <summary>Parsed, identified drafts with unsupported expressions; never a successful analysis result.</summary>
/// <param name="results">Field-validated drafts retained only for local human review.</param>
public sealed class AiExpressionValidationException(IReadOnlyList<DialogueAnalysisResult> results)
    : Exception("The AI suggested expressions that do not appear in the source text. Review them in the expression manager.")
{
    /// <summary>Structured candidate data, not a raw provider response and not trusted teaching content.</summary>
    public IReadOnlyList<DialogueAnalysisResult> Results { get; } = results;
}

/// <summary>Nonsecret provenance for a batch; old caches may not contain this metadata.</summary>
/// <param name="Provider">Analyzer cache key, including model and prompt version.</param>
/// <param name="SourceTextHashes">Source text fingerprints at generation time.</param>
public sealed record AnalysisBatchInfo(string Provider, Dictionary<Guid, string> SourceTextHashes);
