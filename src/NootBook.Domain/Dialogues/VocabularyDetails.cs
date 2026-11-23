namespace NootBook.Domain.Dialogues;

/// <summary>Optional structured vocabulary information for the sense taught by a card.</summary>
public sealed record VocabularyDetails(string? PartOfSpeech, string? Inflections, string? Collocations,
    string? Synonyms, string? Antonyms, string? Grammar)
{
    /// <summary>Part-of-speech identifiers supported by the study card editor.</summary>
    public static IReadOnlyList<string> PartOfSpeechOptions { get; } = Array.AsReadOnly(new[]
    {
        "noun", "verb", "adjective", "adverb", "pronoun", "preposition", "conjunction",
        "interjection", "determiner", "numeral", "particle", "auxiliary",
    });

    /// <summary>Checks the shared text limit for vocabulary fields.</summary>
    public bool IsValid(int maxLength) => new[] { PartOfSpeech, Inflections, Collocations, Synonyms, Antonyms, Grammar }
        .All(value => value is null || value.Length <= maxLength);
}
