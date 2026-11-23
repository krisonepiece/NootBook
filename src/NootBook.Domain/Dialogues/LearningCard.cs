namespace NootBook.Domain.Dialogues;

/// <summary>A learning highlight anchored to a dialogue and, for a sentence, up to two following dialogues.</summary>
/// <param name="Kind">Word, phrase or sentence.</param>
/// <param name="Quote">Verbatim text selected from the source.</param>
/// <param name="Meaning">Meaning in the learner's language.</param>
/// <param name="Usage">Reusable usage and context in the learner's language.</param>
/// <param name="Pattern">Optional sentence pattern.</param>
/// <param name="Example">New example in the language being learned.</param>
/// <param name="FollowingCues">Number of contiguous dialogues after the anchor included in the quote.</param>
public sealed record LearningCard(string Kind, string Quote, string Meaning, string Usage, string? Pattern, string Example, int FollowingCues)
{
    /// <summary>Maximum number of additional cues available as context.</summary>
    public const int MaxFollowingCues = 2;

    /// <summary>CEFR levels used for estimated card difficulty.</summary>
    public static IReadOnlyList<string> CefrLevels { get; } = Array.AsReadOnly(new[] { "A1", "A2", "B1", "B2", "C1", "C2" });

    /// <summary>Estimated CEFR difficulty, or null for unrated cards.</summary>
    public string? CefrLevel { get; init; }

    /// <summary>Dictionary form for a vocabulary suggestion.</summary>
    public string? DictionaryForm { get; init; }

    /// <summary>Optional vocabulary fields.</summary>
    public VocabularyDetails? Vocabulary { get; init; }

    /// <summary>Fingerprint of the actual source dialogues at build time.</summary>
    public string? SourceFingerprint { get; init; }

    /// <summary>Audio for a multi-cue card. Single-cue cards reuse their dialogue's clip.</summary>
    public AudioClip? Audio { get; init; }
}
