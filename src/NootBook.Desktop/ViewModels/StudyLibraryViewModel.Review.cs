using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NootBook.Desktop.Services;

namespace NootBook.Desktop.ViewModels;

public partial class StudyLibraryViewModel
{
    private int smallReviewSize;

    /// <summary>Total outstanding due cards, including those outside the small round.</summary>
    [ObservableProperty]
    public partial int RemainingDueCount { get; private set; }

    /// <summary>Whether a card is currently available to review.</summary>
    public bool HasReviewCard => ReviewCard is not null;
    /// <summary>Whether listening needs explicit recovery because the current card has no audio.</summary>
    public bool NeedsReviewAudio => Listening && ReviewCard is { HasAudio: false };
    /// <summary>Whether an answer can be revealed without silently changing exercise type.</summary>
    public bool CanRevealReview => !IsBusy && HasReviewCard && !NeedsReviewAudio;
    /// <summary>Whether revealing the current question is the available next step.</summary>
    public bool ShowReviewReveal => HasReviewCard && !AnswerShown && !NeedsReviewAudio;
    /// <summary>Whether rating controls apply to the current card.</summary>
    public bool ShowReviewRatings => HasReviewCard && AnswerShown && !NeedsReviewAudio;
    /// <summary>A small round has ended, independently of the remaining due count.</summary>
    public bool SmallReviewComplete => smallReviewRemaining == 0 && smallReviewSize > 0;
    /// <summary>Whether another small round can begin from the completion screen.</summary>
    public bool CanContinueReview => !HasReviewCard && RemainingDueCount > 0;
    /// <summary>Localized heading distinguishing the empty, round-complete and all-complete states.</summary>
    public string ReviewEmptyTitle => UiStrings.Get(!HasPins ? "UiReviewNoPinsTitle"
        : SmallReviewComplete && RemainingDueCount > 0 ? "UiReviewRoundCompleteTitle"
        : "UiReviewAllCompleteTitle");
    /// <summary>Progress for the actual round size, rather than an assumed five available cards.</summary>
    public string ReviewRoundProgress => smallReviewRemaining is { } remaining && smallReviewSize > 0
        ? string.Format(UiStrings.Get("UiReviewRoundProgress"),
            Math.Min(smallReviewSize - remaining + (HasReviewCard ? 1 : 0), smallReviewSize), smallReviewSize)
        : string.Format(UiStrings.Get("UiReviewRemaining"), RemainingDueCount);

    partial void OnListeningChanged(bool value)
    {
        AnswerShown = false;
        services.AudioPlayer.Stop();
    }

    [RelayCommand]
    private void UseTextReview() => Listening = false;

    private void NotifyReviewState()
    {
        foreach (var name in new[] { nameof(ReviewEmptyMessage), nameof(ReviewEmptyTitle),
            nameof(SmallReviewComplete), nameof(CanContinueReview), nameof(ReviewRoundProgress) })
            OnPropertyChanged(name);
    }
}
