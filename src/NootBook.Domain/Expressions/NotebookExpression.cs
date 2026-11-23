namespace NootBook.Domain.Expressions;

/// <summary>A human-adopted expression with a verbatim source snapshot, separate from its dictionary form.</summary>
/// <param name="Id">Stable expression identifier.</param>
/// <param name="DialogueId">Source dialogue, which may later be edited or removed.</param>
/// <param name="SourceText">Original sentence at adoption time.</param>
/// <param name="Quote">Verbatim contiguous excerpt from that sentence.</param>
/// <param name="DictionaryForm">Optional canonical form, not required to occur verbatim.</param>
/// <param name="Meaning">Optional human-reviewed meaning or notes.</param>
public sealed record NotebookExpression(Guid Id, Guid DialogueId, string SourceText, string Quote, string? DictionaryForm, string? Meaning)
{
    /// <summary>Validates identity, size limits and source evidence without changing the quote.</summary>
    /// <exception cref="InvalidDataException">The expression has no valid verbatim source.</exception>
    public void EnsureValid()
    {
        if (Id == Guid.Empty || DialogueId == Guid.Empty || string.IsNullOrWhiteSpace(SourceText) || SourceText.Length > 64_000 ||
            string.IsNullOrWhiteSpace(Quote) || Quote.Length > 4000 || !SourceText.Contains(Quote, StringComparison.Ordinal) ||
            DictionaryForm?.Length > 4000 || Meaning?.Length > 64_000)
        {
            throw new InvalidDataException("The expression must quote its source line verbatim and stay within the field length limits.");
        }
    }
}

/// <summary>Identifies a generated candidate dismissed by a person, so rebuilding does not restore it.</summary>
/// <param name="DialogueId">Source dialogue identifier.</param>
/// <param name="Text">Exact generated text.</param>
public sealed record ExpressionCandidateKey(Guid DialogueId, string Text);
