namespace NootBook.Domain.Dialogues;

/// <summary>Alignment state of a dialogue between the original and translation subtitles.</summary>
public enum AlignmentStatus
{
    /// <summary>One unambiguous translation group matched by time.</summary>
    Matched,

    /// <summary>Shared or overlapping candidates; a person must confirm.</summary>
    NeedsReview,

    /// <summary>No translation cue overlaps sufficiently.</summary>
    Unmatched,

    /// <summary>Confirmed or corrected by a person.</summary>
    Reviewed,

    /// <summary>Only the original subtitle track was supplied.</summary>
    SourceOnly,

    /// <summary>Existing translation text was redistributed by AI and accepted in bulk.</summary>
    AiAligned,

    /// <summary>Missing translation text was supplied by AI and accepted in bulk.</summary>
    AiSupplemented,

    /// <summary>Translation matched from a separately imported subtitle file and accepted in its preview.</summary>
    ImportedTranslation,
}
