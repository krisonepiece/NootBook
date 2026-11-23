using NootBook.Domain.Common;

namespace NootBook.Domain.Subtitles;

/// <summary>One cue from a subtitle file. <see cref="RawText"/> is kept verbatim; <see cref="Text"/> is normalized.</summary>
/// <param name="Sequence">Sequence number from the source file (may be non-consecutive).</param>
/// <param name="Start">Cue start on the media timeline.</param>
/// <param name="End">Cue end on the media timeline.</param>
/// <param name="Text">Normalized display text with presentation tags removed.</param>
public sealed record SubtitleCue(int Sequence, TimeSpan Start, TimeSpan End, string Text)
{
    /// <summary>Original cue text, including tags and line breaks.</summary>
    public string RawText { get; init; } = Text;

    /// <summary>Validated time range of the cue.</summary>
    public TimeRange Range => new(Start, End);

    /// <summary>Applies a subtitle track offset correction.</summary>
    public SubtitleCue Shift(int offsetMs)
    {
        var shifted = Range.Shift(offsetMs);
        return this with { Start = shifted.Start, End = shifted.End };
    }
}
