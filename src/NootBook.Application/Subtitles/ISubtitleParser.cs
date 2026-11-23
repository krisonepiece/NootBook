using NootBook.Domain.Subtitles;

namespace NootBook.Application.Subtitles;

/// <summary>Parses subtitle file content into cues.</summary>
public interface ISubtitleParser
{
    /// <summary>Parses subtitle text.</summary>
    /// <exception cref="FormatException">The content is malformed.</exception>
    IReadOnlyList<SubtitleCue> Parse(string content);
}
