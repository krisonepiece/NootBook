namespace NootBook.Application.Analysis;

/// <summary>Proposes corrections to a translation track using only subtitle text.</summary>
public interface ISubtitleTranslationProvider
{
    /// <summary>Returns proposed fixes for the requested lines.</summary>
    Task<IReadOnlyList<SubtitleTranslationFix>> RepairAsync(SubtitleTranslationBatch batch, CancellationToken cancellationToken);
}

/// <summary>Text-only input for a batch of translation repairs.</summary>
public sealed record SubtitleTranslationBatch(string SourceLanguage, string TargetLanguage, bool AllowSupplement,
    IReadOnlyList<SubtitleTranslationLine> Lines)
{
    /// <summary>Translates each original directly without matching candidate cues or requesting verification.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool DirectTranslation { get; init; }

    /// <summary>When supplied, the provider independently checks these proposals against their original lines.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<SubtitleTranslationFix>? Verify { get; init; }
}

/// <summary>An original line, nearby original context, and candidate translated cues.</summary>
public sealed record SubtitleTranslationLine(int Line, string Original, string[] Context, SubtitleTranslationCue[] Candidates);

/// <summary>Translation text and its identifier within the local subtitle track.</summary>
public sealed record SubtitleTranslationCue(int Sequence, string Text);

/// <summary>A suggested translation and the existing translation cues it used.</summary>
public sealed record SubtitleTranslationFix(int Line, string Kind, string Translation, int[] CueSequences);
