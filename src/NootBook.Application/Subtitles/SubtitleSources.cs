using NootBook.Domain.Subtitles;

namespace NootBook.Application.Subtitles;

/// <summary>Parsed, offset-corrected source tracks retained for manual alignment.</summary>
/// <param name="Original">Cues in the learning language.</param>
/// <param name="Translations">Cues in the translation language.</param>
public sealed record SubtitleSources(IReadOnlyList<SubtitleCue> Original, IReadOnlyList<SubtitleCue> Translations);
