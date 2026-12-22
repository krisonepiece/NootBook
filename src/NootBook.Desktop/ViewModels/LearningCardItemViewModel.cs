using NootBook.Desktop.Services;
using NootBook.Domain.Dialogues;

namespace NootBook.Desktop.ViewModels;

/// <summary>Read-only study card and its verified source subtitles.</summary>
public sealed class LearningCardItemViewModel(LearningCard card, Dialogue[] sources, AudioClip? retainedAudio = null, bool isSaved = false)
{
    /// <summary>Curated learning content.</summary>
    public LearningCard Card => card;

    /// <summary>Anchor dialogue used to open the full subtitles.</summary>
    public Guid SourceId => sources[0].Id;

    internal IReadOnlyList<Guid> SourceIds { get; } = sources.Select(dialogue => dialogue.Id).ToArray();

    /// <summary>Whether an equivalent card is already in the notebook.</summary>
    public bool IsSaved => isSaved;

    /// <summary>Localized card type.</summary>
    public string Kind => UiStrings.Get(card.Kind switch { "word" => "UiWord", "phrase" => "UiPhrase", _ => "UiSentence" });

    /// <summary>Estimated difficulty, with a label for older or unrated cards.</summary>
    public string LevelLabel => card.CefrLevel ?? UiStrings.Get("UiUnratedLevel");

    /// <summary>Complete text of the cues that contain the quote.</summary>
    public string SourceText { get; } = string.Join(' ', sources.Select(d => d.OriginalText));

    /// <summary>Source subtitle interval shown on the card.</summary>
    public string TimeText { get; } =
        $"{DialogueItemViewModel.FormatTime(sources[0].Start)} – {DialogueItemViewModel.FormatTime(sources.Max(d => d.End))}";

    /// <summary>Original audio, when the source was built with local media.</summary>
    public AudioClip? Audio => (card.FollowingCues == 0 ? sources[0].Audio : card.Audio) ?? retainedAudio;

    /// <summary>Whether the card includes a sentence pattern.</summary>
    public bool HasPattern => card.Pattern is not null;

    // List items use this as their accessible name.
    /// <inheritdoc />
    public override string ToString() => $"{card.Quote} · {card.Meaning}";
}
