using NootBook.Domain.Media;
using NootBook.Domain.Subtitles;

namespace NootBook.Domain.Notebooks;

/// <summary>A copied source and its local-to-original dialogue mapping.</summary>
public sealed record NotebookSource(Guid Id, Guid NotebookId, string Title, MediaItem? Media,
    IReadOnlyDictionary<Guid, Guid[]> DialogueOrigins, IReadOnlyList<Guid>? CardIds = null)
{
    /// <summary>Organization of the copied source, when known independently of its media.</summary>
    public MediaKind? Kind { get; init; }

    /// <summary>Type-specific details from the copied source.</summary>
    public NotebookMediaDetails? MediaDetails { get; init; }

    /// <summary>Base filename of the source's replaced original subtitle file.</summary>
    public string? OriginalSubtitleFileName { get; init; }

    /// <summary>Committed original replacement track for this source.</summary>
    public IReadOnlyList<SubtitleCue> ReplacementOriginalCues { get; init; } = [];

    /// <summary>Base filename of the source's imported translation subtitle file.</summary>
    public string? TranslationSubtitleFileName { get; init; }

    /// <summary>Committed translation tracks scoped to this source's time line.</summary>
    public IReadOnlyList<SubtitleCue> ImportedTranslationCues { get; init; } = [];
}
