namespace NootBook.Domain.Dialogues;

/// <summary>AI-generated learning notes for a dialogue. A draft never overwrites the source text or timeline.</summary>
/// <param name="Explanation">Grammar/usage explanation.</param>
/// <param name="Expressions">Phrases worth learning.</param>
public sealed record AnalysisDraft(string Explanation, IReadOnlyList<string> Expressions)
{
    /// <summary>Curated learning cards. Null identifies an analysis saved before cards were supported.</summary>
    public IReadOnlyList<LearningCard>? Cards { get; init; }
}
