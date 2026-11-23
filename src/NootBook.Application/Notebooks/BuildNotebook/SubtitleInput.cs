using NootBook.Domain.Common;

namespace NootBook.Application.Notebooks.BuildNotebook;

/// <summary>One subtitle track of the language pair.</summary>
/// <param name="Path">UTF-8 SRT file.</param>
/// <param name="Language">BCP 47 tag of the subtitle text.</param>
/// <param name="OffsetMs">Signed timing correction applied to every cue.</param>
public sealed record SubtitleInput(string Path, string Language, int OffsetMs = 0)
{
    /// <summary>Returns a copy with a full path and a normalized language tag.</summary>
    /// <exception cref="ArgumentException">The language tag is malformed.</exception>
    public SubtitleInput Normalize() => this with { Path = System.IO.Path.GetFullPath(Path), Language = LanguageTag.Normalize(Language) };
}
