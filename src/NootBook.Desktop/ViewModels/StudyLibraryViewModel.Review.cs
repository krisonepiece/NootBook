using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NootBook.Application.Learning;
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

    /// <summary>Whether the current card's audio was played, after which revealing becomes the main step.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRevealPrimary))]
    public partial bool ReviewHeard { get; private set; }

    /// <summary>Listening (0) or reading (1), for the segmented mode control.</summary>
    public int ReviewModeIndex
    {
        get => Listening ? 0 : 1;
        set => Listening = value == 0;
    }
    /// <summary>The listening step: the card text stays hidden until the answer is revealed.</summary>
    public bool IsReviewListeningStep => HasReviewCard && Listening && !AnswerShown && !NeedsReviewAudio;
    /// <summary>Whether the card's original text is on screen.</summary>
    public bool ShowReviewText => HasReviewCard && !NeedsReviewAudio && (!Listening || AnswerShown);
    /// <summary>Whether a small play button sits beside the visible text.</summary>
    public bool ShowReviewTextAudio => ShowReviewText && ReviewCard?.HasAudio == true;
    /// <summary>Revealing is the main step unless a listening card has not been played yet.</summary>
    public bool IsRevealPrimary => !IsReviewListeningStep || ReviewHeard;
    /// <summary>The meaning shown with the revealed answer.</summary>
    public string ReviewMeaning => ReviewCard?.Entry.Explanation is { Length: > 0 } meaning ? meaning : UiStrings.Get("UiStudyNoExplanation");
    /// <summary>Saved example sentence, shown under the meaning when present.</summary>
    public string? ReviewExample => ReviewCard?.Entry.Example is { Length: > 0 } example ? example : null;
    /// <summary>What to do with the current card.</summary>
    public string ReviewStepTitle => UiStrings.Get(Listening ? "UiReviewStepListen" : "UiReviewStepRead");
    /// <summary>Progress bar value: cards finished in this round or today.</summary>
    [ObservableProperty]
    public partial int ReviewProgressValue { get; private set; }
    /// <summary>Progress bar maximum.</summary>
    [ObservableProperty]
    public partial int ReviewProgressMax { get; private set; } = 1;
    /// <summary>Today's ratings in order, shown once the queue is done.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTodayReviewLog))]
    public partial IReadOnlyList<ReviewLogItem> TodayReviewLog { get; private set; } = [];
    /// <summary>Whether anything was rated today.</summary>
    public bool HasTodayReviewLog => TodayReviewLog.Count > 0;

    /// <summary>"Again today" or "in N days".</summary>
    internal static string IntervalLabel(int days) =>
        days == 0 ? UiStrings.Get("UiPracticeNextToday") : string.Format(UiStrings.Get("UiPracticeNextDays"), days);

    private void UpdateReviewLog(IReadOnlyList<ReviewEvent> today)
    {
        var texts = MyPins.ToDictionary(item => (item.Entry.NotebookId, item.Entry.ItemId), item => item.Entry.Text);
        TodayReviewLog = today.OrderBy(item => item.ReviewedUtc)
            .Where(item => texts.ContainsKey((item.NotebookId, item.CardId)))
            .Select(item => new ReviewLogItem(texts[(item.NotebookId, item.CardId)], UiStrings.Get(item.Rating switch
            {
                ReviewRating.Again => "UiReviewRateAgain",
                ReviewRating.Hard => "UiReviewRateHard",
                ReviewRating.Good => "UiReviewRateGood",
                _ => "UiReviewRateEasy",
            }), IntervalLabel(item.IntervalDays))).ToArray();
        var done = today.Select(item => (item.NotebookId, item.CardId)).Distinct().Count();
        (ReviewProgressValue, ReviewProgressMax) = smallReviewRemaining is { } remaining && smallReviewSize > 0
            ? (smallReviewSize - remaining, smallReviewSize)
            : (done, Math.Max(1, done + RemainingDueCount));
    }

    partial void OnAnswerShownChanged(bool value) => NotifyReviewStep();
    partial void OnReviewCardChanged(StudyResult? value) => NotifyReviewStep();

    private void NotifyReviewStep()
    {
        foreach (var name in new[] { nameof(IsReviewListeningStep), nameof(ShowReviewText), nameof(ShowReviewTextAudio),
            nameof(IsRevealPrimary), nameof(ReviewMeaning), nameof(ReviewExample), nameof(ReviewStepTitle), nameof(ReviewModeIndex) })
            OnPropertyChanged(name);
    }

    partial void OnListeningChanged(bool value)
    {
        AnswerShown = false;
        ReviewHeard = false;
        services.AudioPlayer.Stop();
        NotifyReviewStep();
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

/// <summary>One rating made today: the card text, the rating and when the card returns.</summary>
public sealed record ReviewLogItem(string Text, string Rating, string Next);
