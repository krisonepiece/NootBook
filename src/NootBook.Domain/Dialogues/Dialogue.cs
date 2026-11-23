using NootBook.Domain.Common;

namespace NootBook.Domain.Dialogues;

/// <summary>
/// A learning line: original text, aligned translation and source-cue traceability.
/// Analysis and audio are derived data attached after alignment.
/// </summary>
/// <param name="Id">Stable dialogue identifier.</param>
/// <param name="Start">Start on the media timeline.</param>
/// <param name="End">End on the media timeline.</param>
/// <param name="OriginalText">Original-language text.</param>
/// <param name="Translation">Aligned translation, or null when unmatched.</param>
public sealed record Dialogue(Guid Id, TimeSpan Start, TimeSpan End, string OriginalText, string? Translation)
{
    private const int MaxTextLength = 64_000;

    /// <summary>Alignment state.</summary>
    public AlignmentStatus AlignmentStatus { get; init; } = AlignmentStatus.Matched;

    /// <summary>Original subtitle cue sequences merged into this dialogue.</summary>
    public IReadOnlyList<int> SourceCueSequences { get; init; } = [];

    /// <summary>Translation subtitle cue sequences linked to this dialogue.</summary>
    public IReadOnlyList<int> TranslationCueSequences { get; init; } = [];

    /// <summary>AI analysis draft, if analyzed.</summary>
    public AnalysisDraft? Analysis { get; init; }

    /// <summary>Extracted audio clip, if media was supplied.</summary>
    public AudioClip? Audio { get; init; }

    /// <summary>Validated time range.</summary>
    public TimeRange Range => new(Start, End);

    /// <summary>True when a person still has to check the alignment.</summary>
    public bool RequiresReview => AlignmentStatus is AlignmentStatus.NeedsReview or AlignmentStatus.Unmatched;

    /// <summary>Attaches an analysis draft.</summary>
    public Dialogue WithAnalysis(AnalysisDraft analysis) => this with { Analysis = analysis };

    /// <summary>Attaches an extracted audio clip.</summary>
    public Dialogue WithAudio(AudioClip audio) => this with { Audio = audio };

    /// <summary>Drops derived data so it is always recomputed from trusted inputs.</summary>
    public Dialogue WithoutDerivedData() => this with { Analysis = null, Audio = null };

    /// <summary>
    /// Applies a human edit. The result is <see cref="AlignmentStatus.Reviewed"/> (so rebuilds keep it); analysis is
    /// dropped when the text changes and audio when the timing changes, because both were derived from the old values.
    /// </summary>
    /// <exception cref="InvalidDataException">The edited dialogue violates an invariant.</exception>
    public Dialogue Edit(TimeSpan start, TimeSpan end, string originalText, string? translation)
    {
        var normalizedTranslation = string.IsNullOrWhiteSpace(translation) ? null : translation.Trim();
        var edited = this with
        {
            Start = start,
            End = end,
            OriginalText = originalText.Trim(),
            Translation = normalizedTranslation,
            AlignmentStatus = AlignmentStatus.Reviewed,
        };
        edited.EnsureValid();

        var textChanged = edited.OriginalText != OriginalText || edited.Translation != Translation;
        var timeChanged = edited.Start != Start || edited.End != End;
        return edited with
        {
            Analysis = textChanged ? null : Analysis,
            Audio = timeChanged ? null : Audio,
            TranslationCueSequences = edited.Translation != Translation ? [] : TranslationCueSequences,
        };
    }

    /// <summary>
    /// Reuses analysis and audio from an earlier version of this dialogue, but only while the text and timing they
    /// were derived from are unchanged.
    /// </summary>
    public Dialogue WithDerivedDataFrom(Dialogue previous) =>
        previous.Id == Id && previous.Start == Start && previous.End == End &&
        previous.OriginalText == OriginalText && previous.Translation == Translation
            ? this with { Analysis = previous.Analysis, Audio = previous.Audio }
            : this;

    /// <summary>
    /// Confirmed edits and accepted translations survive re-alignment for the same dialogue ID.
    /// </summary>
    public static Dialogue[] PreserveReviewed(IReadOnlyList<Dialogue> aligned, IEnumerable<Dialogue> previous)
    {
        var reviewed = previous.Where(d => d.AlignmentStatus is AlignmentStatus.Reviewed or
            AlignmentStatus.AiAligned or AlignmentStatus.AiSupplemented or AlignmentStatus.ImportedTranslation).ToDictionary(d => d.Id);
        return aligned.Select(d => reviewed.TryGetValue(d.Id, out var edited) ? edited.WithoutDerivedData() : d).ToArray();
    }

    /// <summary>Checks the dialogue invariants (used for manually edited alignment files).</summary>
    /// <exception cref="InvalidDataException">The dialogue violates an invariant.</exception>
    public void EnsureValid()
    {
        if (Id == Guid.Empty || string.IsNullOrWhiteSpace(OriginalText) || OriginalText.Length > MaxTextLength ||
            SourceCueSequences is null || TranslationCueSequences is null || !Enum.IsDefined(AlignmentStatus))
        {
            throw new InvalidDataException($"Dialogue {Id} has an empty ID/text or invalid alignment data.");
        }

        try
        {
            _ = Range;
        }
        catch (ArgumentOutOfRangeException exception)
        {
            throw new InvalidDataException($"Dialogue {Id}: {exception.Message}", exception);
        }
    }

    /// <summary>Validates a dialogue list: non-empty, unique IDs, and every dialogue valid.</summary>
    /// <exception cref="InvalidDataException">The list is empty, has duplicate IDs, or contains an invalid dialogue.</exception>
    public static void EnsureValid(IReadOnlyList<Dialogue> dialogues)
    {
        if (dialogues.Count == 0 || dialogues.Select(d => d.Id).Distinct().Count() != dialogues.Count)
        {
            throw new InvalidDataException("Alignment must have unique IDs and at least one dialogue.");
        }

        foreach (var dialogue in dialogues)
        {
            dialogue.EnsureValid();
        }
    }
}
