using NootBook.Domain.Dialogues;

namespace NootBook.Domain.Notebooks;

/// <summary>A saved learning card with an independent identity and optional subtitle source.</summary>
public sealed record PinCard(Guid Id, string Text)
{
    /// <summary>Card category.</summary>
    public string Kind { get; init; } = "phrase";
    /// <summary>Optional dictionary form.</summary>
    public string? DictionaryForm { get; init; }
    /// <summary>Optional explanation.</summary>
    public string? Meaning { get; init; }
    /// <summary>Optional usage notes.</summary>
    public string? Usage { get; init; }
    /// <summary>Optional sentence pattern.</summary>
    public string? Pattern { get; init; }
    /// <summary>Optional example.</summary>
    public string? Example { get; init; }
    /// <summary>Optional CEFR level.</summary>
    public string? Level { get; init; }
    /// <summary>Optional vocabulary fields.</summary>
    public VocabularyDetails? Vocabulary { get; init; }
    /// <summary>Ordered source dialogue IDs.</summary>
    public IReadOnlyList<Guid> SourceIds { get; init; } = [];
    /// <summary>Source text and timing fingerprint when the link was saved.</summary>
    public string? SourceFingerprint { get; init; }
    /// <summary>Optional card-specific original audio, independent of the source dialogue clip.</summary>
    public AudioClip? Audio { get; init; }

    /// <summary>Validates portable card content.</summary>
    public void EnsureValid()
    {
        if (Id == Guid.Empty || string.IsNullOrWhiteSpace(Text) || Kind is not ("word" or "phrase" or "sentence") ||
            SourceIds is null || SourceIds.Count > 3 || SourceIds.Any(id => id == Guid.Empty) ||
            SourceIds.Distinct().Count() != SourceIds.Count || Vocabulary?.IsValid(8000) == false ||
            Audio is { } audio && (string.IsNullOrWhiteSpace(audio.Path) || Path.IsPathRooted(audio.Path) ||
                audio.Path.Split('/', '\\').Any(segment => segment is "" or "." or ".." || segment.Contains(':')) ||
                audio.Sha256 is not { Length: 64 } || !audio.Sha256.All(Uri.IsHexDigit) ||
                audio.StartMs < 0 || audio.EndMs <= audio.StartMs || audio.DurationMs <= 0) ||
            new[] { Text, DictionaryForm, Meaning, Usage, Pattern, Example, Level }.Any(value => value?.Length > 8000))
            throw new InvalidDataException("A study card must have valid source text, type, and source references.");
    }
}
