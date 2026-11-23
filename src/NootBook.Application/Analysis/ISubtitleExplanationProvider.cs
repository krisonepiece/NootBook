namespace NootBook.Application.Analysis;

/// <summary>Explains selected subtitle text in the context of its sentence.</summary>
public interface ISubtitleExplanationProvider
{
    /// <summary>Requests an explanation without saving any teaching content.</summary>
    Task<SubtitleExplanation> ExplainAsync(SubtitleExplanationRequest request, CancellationToken cancellationToken = default);
}

/// <summary>Stores explanations that were already requested, so asking again is instant and free.</summary>
public interface ISubtitleExplanationCache
{
    /// <summary>Returns a stored explanation for the request and model, if any.</summary>
    Task<SubtitleExplanation?> FindAsync(SubtitleExplanationRequest request, string model, CancellationToken cancellationToken = default);

    /// <summary>Stores an explanation for the request and model.</summary>
    Task SaveAsync(SubtitleExplanationRequest request, string model, SubtitleExplanation explanation,
        CancellationToken cancellationToken = default);
}

/// <summary>The selected original text, the cue that contains it, and its neighbours for context.</summary>
/// <param name="SourceLanguage">Language of the subtitles.</param>
/// <param name="TargetLanguage">Language of the explanation.</param>
/// <param name="Selection">Selected original text; the whole sentence when explaining a line.</param>
/// <param name="Sentence">Original text of the active cue.</param>
/// <param name="PreviousLine">Original text of the cue before, if any.</param>
/// <param name="NextLine">Original text of the cue after, if any.</param>
public sealed record SubtitleExplanationRequest(string SourceLanguage, string TargetLanguage, string Selection, string Sentence,
    string? PreviousLine = null, string? NextLine = null)
{
    /// <summary>Whether the whole sentence is being explained rather than part of it.</summary>
    public bool IsWholeSentence => string.Equals(Selection.Trim(), Sentence.Trim(), StringComparison.Ordinal);
}

/// <summary>A structured explanation that maps onto a study card.</summary>
/// <param name="Meaning">Meaning of the selection as used in this sentence, in the target language.</param>
/// <param name="Usage">How and when the wording is used, in the target language.</param>
/// <param name="Example">A new example sentence in the source language.</param>
/// <param name="SentenceMeaning">Natural meaning and tone of the whole sentence, in the target language.</param>
public sealed record SubtitleExplanation(string Meaning, string Usage, string Example, string SentenceMeaning)
{
    /// <summary>Dictionary form of a word or phrase, when it differs from the selection.</summary>
    public string? DictionaryForm { get; init; }

    /// <summary>Part of speech of a single word, in the target language.</summary>
    public string? PartOfSpeech { get; init; }

    /// <summary>Reusable sentence pattern, when there is one.</summary>
    public string? Pattern { get; init; }
}
