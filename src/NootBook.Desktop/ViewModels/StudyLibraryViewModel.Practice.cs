using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NootBook.Application.Common;
using NootBook.Application.Learning;
using NootBook.Application.Library;
using NootBook.Desktop.Services;

namespace NootBook.Desktop.ViewModels;

/// <summary>Destinations for browsing and using saved learning content.</summary>
public enum StudyPage
{
    /// <summary>Manage personal pins.</summary>
    Pins,
    /// <summary>Practice cards on demand.</summary>
    Practice,
    /// <summary>Complete scheduled reviews.</summary>
    Review,
    /// <summary>A short mixed daily practice.</summary>
    Today,
}

public partial class StudyLibraryViewModel
{
    private IReadOnlyList<StudyResult> practiceCards = [];
    private PracticeRound? round;
    private PracticeRound? resumableRound;
    private Dictionary<(Guid NotebookId, Guid CardId), Guid?> todayReviews = [];
    private IReadOnlyDictionary<(Guid NotebookId, Guid CardId), ReviewProgress> todayProgress =
        new Dictionary<(Guid NotebookId, Guid CardId), ReviewProgress>();
    private string PracticeSlot => IsToday ? "today" : "practice";

    /// <summary>Cards in the selected practice source.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPracticeCards), nameof(PracticeAvailability), nameof(CanStartPractice))]
    public partial IReadOnlyList<StudyResult> PracticeCards { get; private set; } = [];
    /// <summary>bool HasPracticeCards.</summary>
    public bool HasPracticeCards => PracticeCards.Count > 0;
    [ObservableProperty]
    public partial StudyResult? PracticeCard { get; set; }
    /// <summary>Localized exercise choices.</summary>
    public IReadOnlyList<PracticeOption> PracticeModes { get; } =
    [
        new(PracticeKind.Recall, UiStrings.Get("UiPracticeRecall")),
        new(PracticeKind.Reverse, UiStrings.Get("UiPracticeReverse")),
        new(PracticeKind.Cloze, UiStrings.Get("UiPracticeCloze")),
        new(PracticeKind.Listening, UiStrings.Get("UiStudyListeningMode")),
    ];
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PracticeAvailability), nameof(CanStartPractice), nameof(PracticeUnavailableText), nameof(PracticeModeIndex))]
    public partial PracticeOption? PracticeMode { get; set; }
    /// <summary>Position of the chosen exercise among the option cards.</summary>
    public int PracticeModeIndex
    {
        get => PracticeMode is { } mode ? PracticeModes.ToList().IndexOf(mode) : -1;
        set { if (value >= 0 && value < PracticeModes.Count) PracticeMode = PracticeModes[value]; }
    }
    /// <summary>Supported short round sizes.</summary>
    public IReadOnlyList<int> RoundSizes { get; } = [3, 5, 10];
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PracticeAvailability), nameof(RoundSizeIndex))]
    public partial int RoundSize { get; set; } = 5;
    /// <summary>Segment labels for the round sizes.</summary>
    public IReadOnlyList<string> RoundSizeLabels => RoundSizes.Select(size => string.Format(UiStrings.Get("UiPracticeRoundSizeOption"), size)).ToArray();
    /// <summary>Position of the chosen round size in the segmented control.</summary>
    public int RoundSizeIndex
    {
        get => RoundSizes.ToList().IndexOf(RoundSize);
        set { if (value >= 0 && value < RoundSizes.Count) RoundSize = RoundSizes[value]; }
    }
    /// <summary>Whether any notebook has a card to practice, regardless of the source filter.</summary>
    public bool HasAnyPracticeCards => practiceCards.Count > 0;
    [ObservableProperty]
    public partial bool ActiveAnswering { get; set; } = true;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PracticePrompt), nameof(PracticeAnswer), nameof(IsChoosingPractice), nameof(PracticeAdvanceLabel), nameof(CanAdvancePractice), nameof(PracticeModeLabel), nameof(PracticeInstruction), nameof(PracticeResponseHelp), nameof(CanUsePracticeHint))]
    public partial PracticeSession? Session { get; private set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChoosingPractice))]
    public partial bool PracticeComplete { get; private set; }
    /// <summary>bool IsChoosingPractice.</summary>
    public bool IsChoosingPractice => Session is null && !PracticeComplete;
    /// <summary>bool CanResumePractice.</summary>
    public bool CanResumePractice => resumableRound is { Complete: false };
    /// <summary>Where the unfinished round stopped, named by its notebook.</summary>
    public string PracticeResumeSummary => resumableRound is { Complete: false } saved
        ? string.Format(UiStrings.Get("UiPracticeResumeSummary"),
            practiceCards.FirstOrDefault(card => card.Entry.NotebookId == saved.Items[saved.Attempts.Length].NotebookId)?.Entry.Title
                ?? UiStrings.Get("UiPractice"), saved.Attempts.Length + 1, saved.Items.Length)
        : "";
    /// <summary>bool CanStartPractice.</summary>
    public bool CanStartPractice => EligibleCards.Count > 0;
    private IReadOnlyList<StudyResult> EligibleCards => PracticeCards.Where(card =>
        IsToday || CreateQuestion(card, PracticeMode?.Kind ?? PracticeKind.Recall) is not null).ToArray();
    /// <summary>Why no card fits the chosen exercise, with the listening requirement spelled out.</summary>
    public string PracticeUnavailableText => UiStrings.Get(PracticeMode?.Kind == PracticeKind.Listening
        ? "UiPracticeUnavailableListening" : "UiPracticeUnavailable");
    /// <summary>string PracticeAvailability.</summary>
    public string PracticeAvailability => string.Format(UiStrings.Get(EligibleCards.Count < RoundSize
        ? "UiPracticeAvailabilityShort" : "UiPracticeAvailability"), EligibleCards.Count, Math.Min(RoundSize, EligibleCards.Count));
    /// <summary>string PracticeAdvanceLabel.</summary>
    public string PracticeAdvanceLabel => UiStrings.Get(round is null || round.Attempts.Length + 1 >= round.Items.Length ? "UiPracticeFinish" : "UiPracticeNext");
    /// <summary>string PracticeProgress.</summary>
    public string PracticeProgress => round is null ? "" : string.Format(UiStrings.Get("UiPracticeProgress"),
        Math.Min(round.Attempts.Length + 1, round.Items.Length), round.Items.Length);
    /// <summary>string PracticeSummary.</summary>
    public string PracticeSummary => round is null ? "" : string.Format(UiStrings.Get("UiPracticeResult"), round.Attempts.Length,
        round.Attempts.Count(a => a.Outcome == PracticeOutcome.Independent),
        round.Attempts.Count(a => a.Outcome == PracticeOutcome.WithHelp),
        round.Attempts.Count(a => a.Outcome == PracticeOutcome.NotYet),
        round.Attempts.Count(a => a.Outcome == PracticeOutcome.Viewed));
    /// <summary>bool HasUnfamiliarCards.</summary>
    public bool HasUnfamiliarCards => PracticeUnfamiliarCount > 0;
    /// <summary>Cards answered with help or not yet recalled in this round.</summary>
    public int PracticeUnfamiliarCount => round?.Attempts.Count(a => a.Outcome is PracticeOutcome.WithHelp or PracticeOutcome.NotYet) ?? 0;
    /// <summary>Retry button text with the number of cards it covers.</summary>
    public string PracticeRetryLabel => string.Format(UiStrings.Get("UiPracticeRetry"), PracticeUnfamiliarCount);
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAdvancePractice), nameof(ShowPracticeInput), nameof(CanUsePracticeHint), nameof(ShowPracticeHint))]
    public partial bool PracticeAnswerShown { get; private set; }
    [ObservableProperty]
    public partial string PracticeResponse { get; set; } = "";
    [ObservableProperty]
    public partial string? PracticeFeedback { get; private set; }
    private IReadOnlyList<PracticeHintStep> hintSteps = [];
    /// <summary>Hint steps revealed for the current question.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUsePracticeHint), nameof(ShowPracticeHint), nameof(PracticeHints), nameof(PracticeChoices),
        nameof(ShowPracticeChoices), nameof(PracticeHintLabel))]
    public partial int PracticeHintLevel { get; private set; }
    /// <summary>Hints are relevant before revealing the reference answer.</summary>
    public bool ShowPracticeHint => !PracticeAnswerShown && PracticeHints.Count > 0;
    /// <summary>Revealed text cues, weakest first.</summary>
    public IReadOnlyList<PracticeHintView> PracticeHints => hintSteps.Take(PracticeHintLevel)
        .Where(step => step.Kind != PracticeHintKind.Choice).Select(step => step.Kind == PracticeHintKind.Structure
            ? new PracticeHintView(UiStrings.Get("UiPracticeHintStructure"),
                string.Format(UiStrings.Get("UiPracticeHintWords"), step.Text, step.WordCount))
            : new PracticeHintView(UiStrings.Get(Session?.Question.Kind == PracticeKind.Listening
                ? "UiPracticeHintMeaning" : "UiPracticeHintContext"), step.Text)).ToArray();
    /// <summary>Four choices once the last hint step is reached.</summary>
    public IReadOnlyList<string> PracticeChoices => hintSteps.Take(PracticeHintLevel)
        .FirstOrDefault(step => step.Kind == PracticeHintKind.Choice)?.Choices ?? [];
    /// <summary>Whether answer choices are offered for the current question.</summary>
    public bool ShowPracticeChoices => !PracticeAnswerShown && PracticeChoices.Count > 0;
    /// <summary>Hint button text with the next step number.</summary>
    public string PracticeHintLabel => PracticeHintLevel == 0 ? UiStrings.Get("UiPracticeHint")
        : string.Format(UiStrings.Get("UiPracticeHintStep"), Math.Min(PracticeHintLevel + 1, hintSteps.Count), hintSteps.Count);
    /// <summary>Whether the question is heard rather than read, so it shows a large play button.</summary>
    public bool IsListeningQuestion => Session?.Question.Kind == PracticeKind.Listening;
    /// <summary>Notebook, start time and subtitle the card came from, shown with the revealed answer.</summary>
    public string? PracticeSourceLine => Session is { Card.Entry: var entry } && (entry.StartMs.HasValue || !string.IsNullOrWhiteSpace(entry.SourceText))
        ? string.Format(UiStrings.Get("UiPracticeSourceLine"), string.Join(" · ", new[]
            { entry.Source, entry.StartMs is { } start ? TimeSpan.FromMilliseconds(start).ToString(start >= 3_600_000 ? @"h\:mm\:ss" : @"mm\:ss") : "",
              entry.SourceText is { } line && line != entry.Text ? line : "" }.Where(value => !string.IsNullOrWhiteSpace(value))))
        : null;
    /// <summary>Meaning shown beside a cloze blank, so the sentence can be completed from its sense.</summary>
    public string? PracticeMeaningCue => Session is { Question.Kind: PracticeKind.Cloze, Card.Entry.Explanation: { Length: > 0 } meaning }
        ? string.Format(UiStrings.Get("UiPracticeClozeMeaning"), meaning) : null;
    /// <summary>Subtitle translation of the source line, shown with a revealed listening answer.</summary>
    public string? PracticeSubtitleTranslation => PracticeAnswerShown && Session is
        { Question.Kind: PracticeKind.Listening, Card.Entry.SourceTranslation: { Length: > 0 } translation }
        ? string.Format(UiStrings.Get("UiPracticeSubtitleTranslation"), translation) : null;
    /// <summary>Audio is offered unless it would read out a hidden original before the answer is shown.</summary>
    public bool ShowPracticeAudio => Session is { Card.HasAudio: true } current &&
        (PracticeAnswerShown || current.Question.Kind is PracticeKind.Recall or PracticeKind.Listening);
    /// <summary>Whether the current question plays its audio, so the slow button applies.</summary>
    public bool CanPlayPracticeSlowly => Session?.Card.HasAudio == true;
    /// <summary>The learner's written response, shown above the reference once revealed.</summary>
    public bool ShowPracticeResponseReview => PracticeAnswerShown && ActiveAnswering && !string.IsNullOrWhiteSpace(PracticeResponse);
    /// <summary>When the scheduled review would come back for each rating; empty for free practice.</summary>
    public string? PracticeNextIndependent => NextReviewLabel(ReviewRating.Good);
    /// <summary>Next review for an assisted answer.</summary>
    public string? PracticeNextWithHelp => NextReviewLabel(ReviewRating.Hard);
    /// <summary>Next review for a card not yet recalled.</summary>
    public string? PracticeNextNotYet => NextReviewLabel(ReviewRating.Again);
    /// <summary>Whether rating buttons can show their next review date.</summary>
    public bool ShowPracticeNextReview => PracticeNextIndependent is not null;
    /// <summary>Tooltip for the disabled independent rating once a hint was used.</summary>
    public string PracticeIndependentTip => UiStrings.Get(PracticeUsedHint ? "UiPracticeIndependentLocked" : "UiPracticeIndependentTip");

    private string? NextReviewLabel(ReviewRating rating)
    {
        if (round is not { Complete: false } current || !current.Items[current.Attempts.Length].ScheduledReview ||
            Session is not { Card.Entry: var card })
            return null;
        var previous = todayProgress.GetValueOrDefault((card.NotebookId, card.ItemId))?.LastReview;
        var days = ReviewScheduler.Record(Guid.Empty, card.NotebookId, card.ItemId, DateTimeOffset.UtcNow, rating, previous).IntervalDays;
        return days == 0 ? UiStrings.Get("UiPracticeNextToday") : string.Format(UiStrings.Get("UiPracticeNextDays"), days);
    }
    /// <summary>Whether this response was assisted, including a resumed response.</summary>
    public bool PracticeUsedHint => round?.UsedHint == true;
    /// <summary>Independent recall is unavailable once a hint has been used.</summary>
    public bool CanAssessIndependently => !PracticeUsedHint;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAdvancePractice), nameof(OutcomeLabel), nameof(IsIndependentAssessment), nameof(IsAssistedAssessment), nameof(IsNotYetAssessment))]
    public partial PracticeOutcome? Outcome { get; private set; }
    /// <summary>Selected independent recall assessment.</summary>
    public bool IsIndependentAssessment => Outcome == PracticeOutcome.Independent;
    /// <summary>Selected assisted recall assessment.</summary>
    public bool IsAssistedAssessment => Outcome == PracticeOutcome.WithHelp;
    /// <summary>Selected not-yet assessment.</summary>
    public bool IsNotYetAssessment => Outcome == PracticeOutcome.NotYet;
    /// <summary>Localized self-assessment feedback.</summary>
    public string? OutcomeLabel => Outcome is { } outcome ? UiStrings.Get(outcome switch
    {
        PracticeOutcome.Independent => "UiPracticeIndependent",
        PracticeOutcome.WithHelp => "UiPracticeWithHelp",
        PracticeOutcome.NotYet => "UiPracticeNotYet",
        _ => "UiPracticeViewed",
    }) : null;
    /// <summary>bool CanAdvancePractice.</summary>
    public bool CanAdvancePractice => Session is not null && PracticeAnswerShown && (!ActiveAnswering || Outcome is not null);
    /// <summary>bool ShowPracticeInput.</summary>
    public bool ShowPracticeInput => ActiveAnswering && !PracticeAnswerShown;
    /// <summary>string? PracticePrompt.</summary>
    public string? PracticePrompt => Session is { } current ? current.Question.Prompt ?? UiStrings.Get("UiPracticeListenPrompt") : null;
    /// <summary>string PracticeAnswer.</summary>
    public string PracticeAnswer => Session?.Question.Answer ?? UiStrings.Get("UiStudyNoExplanation");
    /// <summary>Explains whether the current task will change its scheduled review.</summary>
    public string PracticeTaskHint => UiStrings.Get(round is { Complete: false } &&
        round.Items[round.Attempts.Length].ScheduledReview ? "UiTodayReviewTask" : "UiTodayPracticeTask");

    /// <summary>Exercise label for the active question, including resumed sessions.</summary>
    public string PracticeModeLabel => PracticeModes.FirstOrDefault(mode => mode.Kind == Session?.Question.Kind)?.Label ?? "";
    /// <summary>One clear instruction for the current exercise.</summary>
    public string PracticeInstruction => UiStrings.Get(Session?.Question.Kind switch
    {
        PracticeKind.Reverse => "UiPracticeInstructionReverse",
        PracticeKind.Cloze => "UiPracticeInstructionCloze",
        PracticeKind.Listening => "UiPracticeInstructionListening",
        _ => "UiPracticeInstructionRecall",
    });
    /// <summary>The original text when the answer is typed into one blank per letter; null keeps the free text box.</summary>
    public string? PracticeSlotAnswer => ActiveAnswering && Session is { Question.Kind: PracticeKind.Reverse or PracticeKind.Cloze or PracticeKind.Listening } current &&
        LetterSlots.Supports(current.Card.Entry.Text) ? current.Card.Entry.Text : null;
    /// <summary>Whether the answer is typed into letter slots.</summary>
    public bool UseLetterSlots => PracticeSlotAnswer is not null;
    /// <summary>Short response guidance appropriate to the chosen task.</summary>
    public string PracticeResponseHelp => UiStrings.Get(UseLetterSlots
        ? Session?.Question.Kind == PracticeKind.Listening ? "UiPracticeResponseSlotsListening" : "UiPracticeResponseSlots"
        : Session?.Question.Kind switch
    {
        PracticeKind.Listening => "UiPracticeResponseListening",
        PracticeKind.Cloze => "UiPracticeResponseCloze",
        _ => "UiPracticeResponseOpen",
    });
    /// <summary>Number of recorded answers in this round.</summary>
    public int PracticeCompletedCount => round?.Attempts.Length ?? 0;
    /// <summary>Actual round size after eligibility filtering.</summary>
    public int PracticeTotalCount => round?.Items.Length ?? 1;
    /// <summary>Whether this question has a useful, unrevealed answer cue.</summary>
    public bool CanUsePracticeHint => Session is not null && !PracticeAnswerShown && PracticeHintLevel < hintSteps.Count;
    /// <summary>Completed cards recalled without help.</summary>
    public int PracticeIndependentCount => round?.Attempts.Count(a => a.Outcome == PracticeOutcome.Independent) ?? 0;
    /// <summary>Completed cards recalled with help.</summary>
    public int PracticeWithHelpCount => round?.Attempts.Count(a => a.Outcome == PracticeOutcome.WithHelp) ?? 0;
    /// <summary>Completed cards not recalled yet.</summary>
    public int PracticeNotYetCount => round?.Attempts.Count(a => a.Outcome == PracticeOutcome.NotYet) ?? 0;
    /// <summary>Cards only flipped in quick review.</summary>
    public int PracticeViewedCount => round?.Attempts.Count(a => a.Outcome == PracticeOutcome.Viewed) ?? 0;
    /// <summary>Note about flipped cards that the tally leaves out.</summary>
    public string? PracticeViewedSummary => HasAssessedPractice && PracticeViewedCount > 0
        ? string.Format(UiStrings.Get("UiPracticeSummaryViewed"), PracticeViewedCount) : null;
    /// <summary>Quick flips advance with a button; rated answers advance from the rating itself.</summary>
    public bool ShowPracticeNextButton => PracticeAnswerShown && !ActiveAnswering;
    /// <summary>Whether the round recorded self-assessed answers.</summary>
    public bool HasAssessedPractice => round?.Attempts.Any(a => a.Outcome != PracticeOutcome.Viewed) == true;

    private async Task<IReadOnlyList<StudyResult>> ReadPracticeCardsAsync(IReadOnlyList<LibraryEntry> library)
    {
        var saved = await Task.Run(async () => StudyResult.WithLinkedMedia(await cards.ListAsync(library)));
        var difficult = await services.Learning.LoadDifficultDialoguesAsync();
        var waiting = new List<StudyResult>();
        foreach (var group in difficult.GroupBy(item => item.NotebookId))
        {
            var entry = library.FirstOrDefault(item => item.NotebookId == group.Key);
            if (entry is null) continue;
            var notebook = await services.Notebooks.LoadAsync(entry.Directory);
            if (notebook?.NotebookId != group.Key) continue;
            foreach (var reference in group)
            {
                var line = notebook.Dialogues.FirstOrDefault(d => d.Id == reference.DialogueId);
                var source = notebook.Sources.FirstOrDefault(s => s.Id == reference.SourceId);
                if (line is null || NootBook.Application.Analysis.LearningCardSources.Fingerprint([line]) != reference.Fingerprint ||
                    (reference.SourceId != Guid.Empty && source?.DialogueOrigins.ContainsKey(line.Id) != true)) continue;
                waiting.Add(new(new StudyCardEntry(entry.Directory, group.Key, entry.Title, source?.Title ?? entry.Title,
                    line.Id, line.OriginalText, line.Translation ?? "", line.OriginalText, line.Audio?.Path,
                    line.Range.StartMs, entry.Category ?? "", notebook.Revision)
                    { SourceText = line.OriginalText, VideoSourceId = reference.SourceId, SourceTranslation = line.Translation,
                      EndMs = line.Range.EndMs, MediaSourceId = reference.SourceId }));
            }
        }
        return StudyResult.WithLinkedMedia(waiting.Select(item => item.Entry)).Concat(saved).DistinctBy(c => (c.Entry.NotebookId, c.Entry.ItemId)).ToArray();
    }

    private async Task LoadPracticeCardsAsync(IReadOnlyList<LibraryEntry> library)
    {
        practiceCards = await ReadPracticeCardsAsync(library);
        if (IsToday)
        {
            var pins = await services.Learning.LoadMyPinsAsync(library.Select(e => e.NotebookId));
            var progress = ReviewScheduler.GetProgress(await services.Learning.LoadReviewsAsync(), TimeZoneInfo.Local);
            todayProgress = progress;
            var day = ReviewScheduler.LocalDay(DateTimeOffset.UtcNow, TimeZoneInfo.Local);
            var due = pins.Where(p => p.IsReviewScheduled && (!progress.TryGetValue((p.NotebookId, p.CardId), out var state) || state.DueOn <= day))
                .Select(p => (p.NotebookId, p.CardId)).ToHashSet();
            todayReviews = due.ToDictionary(key => key, key => progress.GetValueOrDefault(key)?.LastReview.Id);
            practiceCards = practiceCards.OrderByDescending(c => due.Contains((c.Entry.NotebookId, c.Entry.ItemId))).ToArray();
        }
        Sources = library.Select(entry => new StudyFilter(entry.Title, entry.Directory))
            .Prepend(new(UiStrings.Get("UiStudyAllSources"), null)).ToArray();
        Source = Sources[0];
        SelectPracticeSource();
        PracticeMode = PracticeModes[0];
        resumableRound = await services.Learning.LoadPracticeRoundAsync(PracticeSlot);
        OnPropertyChanged(nameof(CanResumePractice));
        OnPropertyChanged(nameof(PracticeResumeSummary));
        OnPropertyChanged(nameof(HasAnyPracticeCards));
    }

    partial void OnSourceChanged(StudyFilter? value)
    {
        if (IsPractice) SelectPracticeSource();
    }
    private void SelectPracticeSource()
    {
        PracticeCards = practiceCards.Where(card => Source?.Value is not { } directory || card.Entry.Directory == directory)
            .DistinctBy(card => (card.Entry.NotebookId, card.Entry.ItemId)).ToArray();
        PracticeCard = PracticeCards.FirstOrDefault();
    }
    partial void OnPracticeCardChanged(StudyResult? value) => ClearPracticeQuestion();
    partial void OnPracticeModeChanged(PracticeOption? value) => ClearPracticeQuestion();

    private static PracticeQuestion? CreateQuestion(StudyResult card, PracticeKind kind) => QuestionGenerator.Create(
        kind, card.Entry.Text, card.Entry.Explanation, card.Entry.Example, card.HasAudio);

    private void ClearPracticeQuestion()
    {
        if (Session is not null) services.AudioPlayer.Stop();
        round = null;
        Session = null;
        PracticeComplete = false;
        PracticeAnswerShown = false;
        PracticeResponse = "";
        PracticeFeedback = null;
        hintSteps = [];
        PracticeHintLevel = 0;
        Outcome = null;
        if (!IsBusy) Status = null;
    }

    [RelayCommand]
    private async Task StartPracticeAsync()
    {
        await RunAsync(StartPracticeRoundAsync);
        await AutoPlayListeningAsync();
    }

    // A listening question starts by playing its line once, as long as that needs no tool download.
    private async Task AutoPlayListeningAsync()
    {
        if (Session is { Question.Kind: PracticeKind.Listening, Card: var card } && !PracticeAnswerShown &&
            (card.AudioFile is not null || (card.CanCutFromMedia && (PracticeAudioCache.Contains(card.Entry) || PracticeAudioCache.ToolsReady))))
        {
            // Playing clears the status; what happened to the round's cards still has to be readable.
            var notice = Status;
            await PlayAsync(card);
            Status ??= notice;
        }
    }

    private async Task StartPracticeRoundAsync()
    {
        var eligible = EligibleCards;
        if (eligible.Count == 0) { Status = UiStrings.Get("UiPracticeUnavailable"); return; }
        var start = IsToday ? eligible[0] : PracticeCard;
        var ordered = eligible.Contains(start!) ? eligible.SkipWhile(c => c != start).Concat(eligible.TakeWhile(c => c != start)) : eligible;
        var items = ordered.Take(RoundSizes.Contains(RoundSize) ? RoundSize : 5).Select((c, i) =>
        {
            var review = IsToday && ActiveAnswering && i < 2 && todayReviews.ContainsKey((c.Entry.NotebookId, c.Entry.ItemId));
            var kind = review ? PracticeKind.Recall : IsToday ? (i % 3 == 1 && c.HasAudio ? PracticeKind.Listening :
                i % 3 == 2 && !string.IsNullOrWhiteSpace(c.Entry.Explanation) ? PracticeKind.Reverse : PracticeKind.Recall)
                : PracticeMode?.Kind ?? PracticeKind.Recall;
            return new PracticeItem(c.Entry.NotebookId, c.Entry.ItemId, c.Entry.Revision, kind, review,
                review ? todayReviews[(c.Entry.NotebookId, c.Entry.ItemId)] : null, review ? Guid.NewGuid() : null,
                Fingerprint(c, CreateQuestion(c, kind)));
        }).ToArray();
        ClearPracticeQuestion();
        round = new(Guid.NewGuid(), items, [], ActiveAnswering);
        await SaveRoundAsync();
        await ShowPracticeItemAsync();
    }

    /// <summary>Drops the unfinished round; finished answers stay recorded, and the toast can bring it back.</summary>
    [RelayCommand]
    private Task DiscardPracticeAsync() => RunAsync(async () =>
    {
        if (resumableRound is not { Complete: false } saved) return;
        await SaveDiscardedAsync(saved with { Items = saved.Items[..saved.Attempts.Length] });
        ToastService.ShowUndo(UiStrings.Get("UiPracticeDiscarded"), () => RunAsync(() => SaveDiscardedAsync(saved)));
    });

    private async Task SaveDiscardedAsync(PracticeRound value)
    {
        await services.Learning.SavePracticeRoundAsync(PracticeSlot, value);
        resumableRound = value;
        OnPropertyChanged(nameof(CanResumePractice));
        OnPropertyChanged(nameof(PracticeResumeSummary));
    }

    [RelayCommand]
    private async Task ResumePracticeAsync()
    {
        await RunAsync(async () =>
        {
            if (resumableRound is not { Complete: false }) return;
            round = resumableRound;
            ActiveAnswering = round.ActiveAnswering;
            await ShowPracticeItemAsync();
        });
        await AutoPlayListeningAsync();
    }

    private StudyResult? FindPracticeCard(PracticeItem item) =>
        practiceCards.FirstOrDefault(c => c.Entry.NotebookId == item.NotebookId && c.Entry.ItemId == item.CardId);

    /// <summary>Identifies what a question asks and answers with; other edits to the notebook leave it unchanged.</summary>
    private static string? Fingerprint(StudyResult card, PracticeQuestion? question)
    {
        if (question is null) return null;
        var entry = card.Entry;
        var audio = question.Kind == PracticeKind.Listening ? $"{entry.AudioPath}|{entry.StartMs}|{entry.EndMs}" : null;
        return Sha256.OfText(string.Join('\0', question.Kind, question.Prompt, question.Answer, entry.Text, entry.Explanation, audio));
    }

    /// <summary>
    /// Brings the unanswered part of the round up to date with the notebooks: edited cards are asked with their new content
    /// and cards that can no longer be asked are dropped. Returns a notice when either happened. When a notebook on the shelf
    /// or the original audio of a listening question cannot be read, for example on an unplugged drive, its cards are not
    /// gone: nothing is saved and Available is false.
    /// </summary>
    private async Task<(bool Available, string? Notice)> RefreshRoundAsync(PracticeRound current)
    {
        var done = current.Attempts.Length;
        var known = FindPracticeCard(current.Items[done]);
        var notebook = known is null ? null : await Task.Run(() => services.Notebooks.LoadAsync(known.Entry.Directory));
        if (notebook is null || notebook.NotebookId != current.Items[done].NotebookId || notebook.Revision != known!.Entry.Revision)
            practiceCards = await ReadPracticeCardsAsync(await services.Library.ListAsync());
        var missing = current.Items.Skip(done).Where(item => FindPracticeCard(item) is null).ToArray();
        if (missing.Length > 0)
        {
            // A card that a newer version was installed with was deleted from it, so older versions need not be asked for it.
            var wanted = missing.Select(item => (item.NotebookId, item.CardId)).ToHashSet();
            foreach (var entry in (await services.Library.ListAsync()).OrderBy(entry => entry.SupersededAt is not null)
                         .ThenByDescending(entry => entry.SupersededAt))
            {
                if (wanted.Any(card => card.NotebookId == entry.NotebookId) && !await CanReadAsync(entry))
                    return (false, string.Format(UiStrings.Get("UiPracticeNotebookUnavailable"), MainWindowViewModel.ShelfTitle(entry)));
                wanted.ExceptWith((entry.InstalledCardIds ?? []).Select(id => (entry.NotebookId, id)));
            }
        }

        // Saved clips and linked media that exist only by name are out of reach for now; a card without either has lost its audio.
        var silent = current.Items.Skip(done).Where(item => item.Kind == PracticeKind.Listening).Select(FindPracticeCard)
            .FirstOrDefault(card => card is { HasAudio: false, Entry: { AudioPath.Length: > 0 } or { MediaPath.Length: > 0 } });
        if (silent is not null)
            return (false, string.Format(UiStrings.Get("UiPracticeAudioUnavailable"), silent.Entry.Text));

        var (changed, skipped) = (0, 0);
        var updated = current;
        var items = current.Items.Take(done).ToList();
        for (var i = done; i < current.Items.Length; i++)
        {
            var item = current.Items[i];
            var card = FindPracticeCard(item);
            var print = card is null ? null : Fingerprint(card, CreateQuestion(card, item.Kind));
            if (print is not null)
                items.Add(item with { Revision = card!.Entry.Revision, Fingerprint = print });
            else
                skipped++;
            var edited = print is not null && item.Fingerprint is not null && item.Fingerprint != print;
            if (edited)
                changed++;
            if (i != done)
                continue;
            // The draft belongs to the question it was written for.
            if (edited || print is null)
                updated = updated with { Response = "", UsedHint = false, Revealed = false, Outcome = null, HintLevel = 0 };
            // An older round cannot tell whether this card was edited, so its answer is checked again.
            else if (item.Fingerprint is null && item.Revision != card!.Entry.Revision)
                updated = updated with { Revealed = false, Outcome = null };
        }
        if (!items.SequenceEqual(current.Items))
        {
            updated = updated with { Items = items.ToArray() };
            await services.Learning.SavePracticeRoundAsync(PracticeSlot, updated);
            round = resumableRound = updated;
        }
        return (true, changed + skipped == 0 ? null : string.Join(" ", new[]
        {
            changed > 0 ? string.Format(UiStrings.Get("UiPracticeCardsChanged"), changed) : null,
            skipped > 0 ? string.Format(UiStrings.Get("UiPracticeCardsSkipped"), skipped) : null,
        }.OfType<string>()));
    }

    private async Task<bool> CanReadAsync(LibraryEntry entry)
    {
        try
        {
            return (await Task.Run(() => services.Notebooks.LoadAsync(entry.Directory)))?.NotebookId == entry.NotebookId;
        }
        catch (Exception exception)
        {
            DesktopDiagnostics.Failure("Could not read a notebook of the practice round.", exception);
            return false;
        }
    }

    private async Task ShowPracticeItemAsync()
    {
        if (round is null) return;
        var (available, notice) = round.Complete ? (true, null) : await RefreshRoundAsync(round);
        if (!active || round is null) return;
        if (!available || round.Items.Length == 0)
        {
            ClearPracticeQuestion();
            NotifyPractice();
            Status = notice;
            return;
        }
        if (round.Complete)
        {
            Session = null;
            PracticeComplete = true;
            NotifyPractice();
            Status = notice;
            return;
        }
        var item = round.Items[round.Attempts.Length];
        var card = FindPracticeCard(item)!;
        var question = CreateQuestion(card, item.Kind)!;
        PracticeComplete = false;
        Session = new(card, question);
        PracticeResponse = round.Response;
        hintSteps = HintsFor(card, question, round.Id);
        PracticeHintLevel = Math.Min(round.UsedHint ? Math.Max(1, round.HintLevel) : 0, hintSteps.Count);
        PracticeAnswerShown = round.Revealed;
        Outcome = round.Outcome;
        PracticeFeedback = round.Revealed ? CompareResponse() : null;
        NotifyPractice();
        Status = notice;
    }

    [RelayCommand]
    private Task RevealPracticeAnswerAsync() => RunAsync(async () =>
    {
        if (Session is null || round is null || PracticeAnswerShown) return;
        PracticeAnswerShown = true;
        PracticeFeedback = ActiveAnswering ? CompareResponse() : null;
        if (ActiveAnswering && string.IsNullOrWhiteSpace(PracticeResponse) && Session.Question.Kind is PracticeKind.Cloze or PracticeKind.Listening)
            Outcome = PracticeOutcome.NotYet;
        await SaveRoundAsync();
    });

    private string? CompareResponse()
    {
        // A picked choice is right or wrong; other written answers are compared below where spelling matters.
        if (ActiveAnswering && Session is { } current && PracticeChoices.Contains(PracticeResponse.Trim()))
            return UiStrings.Get(PracticeAnswerComparison.Matches(PracticeResponse,
                PracticeHintGenerator.AnswerOf(current.Question, HintSource(current.Card)) ?? "")
                ? "UiPracticeChoiceRight" : "UiPracticeChoiceWrong");
        if (!ActiveAnswering || Session is null ||
            Session.Question.Kind is PracticeKind.Recall or PracticeKind.Reverse ||
            string.IsNullOrWhiteSpace(PracticeResponse)) return null;
        var reference = Session.Card.Entry.Text;
        if (PracticeAnswerComparison.Matches(PracticeResponse, reference)) return null;
        if (Session.Question.Kind == PracticeKind.Cloze) return UiStrings.Get("UiPracticeDifferent");
        var missing = PracticeAnswerComparison.MissingWords(PracticeResponse, reference);
        return missing.Count > 0
            ? string.Format(UiStrings.Get("UiPracticeListeningComparison"), string.Join(" · ", missing))
            : UiStrings.Get("UiPracticeListeningOrderDifference");
    }

    [RelayCommand]
    private Task UsePracticeHintAsync() => RunAsync(async () =>
    {
        if (Session is null || round is null || !CanUsePracticeHint) return;
        PracticeHintLevel++;
        round = round with { UsedHint = true, HintLevel = PracticeHintLevel };
        await SaveRoundAsync();
    });

    /// <summary>Answers with the picked choice and reveals the reference at once.</summary>
    [RelayCommand]
    private Task ChoosePracticeAnswerAsync(string? choice) => RunAsync(async () =>
    {
        if (Session is null || round is null || PracticeAnswerShown || choice is null || !PracticeChoices.Contains(choice)) return;
        PracticeResponse = choice;
        PracticeAnswerShown = true;
        PracticeFeedback = CompareResponse();
        await SaveRoundAsync();
    });

    private static PracticeHintSource HintSource(StudyResult card) =>
        new(card.Entry.Text, card.Entry.Explanation, card.Entry.Card?.Usage, card.Entry.Example);

    private IReadOnlyList<PracticeHintStep> HintsFor(StudyResult card, PracticeQuestion question, Guid roundId)
    {
        // Distractors are other cards' answers of the same kind; the seed keeps choices stable on resume.
        var others = practiceCards.Where(other => other.Entry.ItemId != card.Entry.ItemId)
            .Select(other => question.Kind == PracticeKind.Recall ? other.Entry.Explanation : other.Entry.Text)
            .Where(value => !string.IsNullOrWhiteSpace(value)).ToArray();
        var seed = BitConverter.ToInt32(roundId.ToByteArray(), 0) ^ BitConverter.ToInt32(card.Entry.ItemId.ToByteArray(), 0);
        return PracticeHintGenerator.Steps(question, HintSource(card), others, seed);
    }

    [RelayCommand]
    private Task AssessPracticeAsync(string assessment) => RunAsync(() => AssessAsync(assessment));

    /// <summary>Records the self-assessment and moves straight on to the next card.</summary>
    [RelayCommand]
    private async Task RatePracticeAsync(string assessment)
    {
        var advanced = false;
        await RunAsync(async () =>
        {
            await AssessAsync(assessment);
            if (CanAdvancePractice)
                advanced = await AdvanceAsync();
        });
        if (advanced)
            await AutoPlayListeningAsync();
    }

    private async Task AssessAsync(string assessment)
    {
        if (!PracticeAnswerShown || !Enum.TryParse<PracticeOutcome>(assessment, out var outcome) || outcome == PracticeOutcome.Viewed) return;
        // A hint prevents an independent result. A blank objective response is not an answer.
        if (outcome == PracticeOutcome.Independent && round?.UsedHint == true) outcome = PracticeOutcome.WithHelp;
        if (string.IsNullOrWhiteSpace(PracticeResponse) && Session?.Question.Kind is PracticeKind.Cloze or PracticeKind.Listening)
            outcome = PracticeOutcome.NotYet;
        Outcome = outcome;
        await SaveRoundAsync();
    }

    [RelayCommand]
    private async Task NextPracticeAsync()
    {
        var advanced = false;
        await RunAsync(async () => advanced = await AdvanceAsync());
        if (advanced)
            await AutoPlayListeningAsync();
    }

    private async Task<bool> AdvanceAsync()
    {
        if (!CanAdvancePractice || round is null || Session is null) return false;
        // The learner answered the card as shown, so the result counts even if the notebook was edited meanwhile.
        var card = Session.Card.Entry;
        var task = round.Items[round.Attempts.Length];
        if (task.ScheduledReview)
        {
            try
            {
                await services.Learning.RateAsync(card.NotebookId, card.ItemId, task.ReviewEventId!.Value,
                    task.PreviousReviewId, DateTimeOffset.UtcNow, Outcome switch
                    {
                        PracticeOutcome.Independent => ReviewRating.Good,
                        PracticeOutcome.WithHelp => ReviewRating.Hard,
                        _ => ReviewRating.Again,
                    });
            }
            catch (InvalidOperationException)
            {
                Status = UiStrings.Get("UiTodayReviewStale");
                return false;
            }
        }
        var attempt = new PracticeAttempt(task.ReviewEventId ?? Guid.NewGuid(), round.Id, card.NotebookId, card.ItemId, Session.Question.Kind,
            PracticeResponse, round.UsedHint, ActiveAnswering ? Outcome!.Value : PracticeOutcome.Viewed, DateTimeOffset.UtcNow);
        var next = round with { Attempts = [..round.Attempts, attempt], Response = "", UsedHint = false, Revealed = false, Outcome = null, HintLevel = 0 };
        await services.Learning.SavePracticeRoundAsync(PracticeSlot, next);
        round = resumableRound = next;
        services.AudioPlayer.Stop();
        await ShowPracticeItemAsync();
        return true;
    }

    [RelayCommand]
    private Task RetryUnfamiliarAsync() => RunAsync(async () =>
    {
        if (round is null) return;
        var items = round.Items.Zip(round.Attempts).Where(pair => pair.Second.Outcome is PracticeOutcome.WithHelp or PracticeOutcome.NotYet)
            .Select(pair => pair.First with { ScheduledReview = false, PreviousReviewId = null, ReviewEventId = null }).ToArray();
        if (items.Length == 0) return;
        ClearPracticeQuestion();
        round = new(Guid.NewGuid(), items, [], ActiveAnswering);
        await SaveRoundAsync();
        await ShowPracticeItemAsync();
    });

    private async Task SaveRoundAsync()
    {
        if (round is null) return;
        var checkpoint = round with { Response = PracticeResponse, Revealed = PracticeAnswerShown, Outcome = Outcome };
        await services.Learning.SavePracticeRoundAsync(PracticeSlot, checkpoint);
        round = resumableRound = checkpoint;
        NotifyPractice();
    }
    private void NotifyPractice()
    {
        foreach (var property in new[] { nameof(PracticeProgress), nameof(PracticeSummary), nameof(HasUnfamiliarCards),
            nameof(PracticeAdvanceLabel), nameof(CanAdvancePractice), nameof(ShowPracticeInput), nameof(CanResumePractice), nameof(PracticeTaskHint), nameof(OutcomeLabel),
            nameof(PracticeCompletedCount), nameof(PracticeTotalCount), nameof(CanUsePracticeHint),
            nameof(IsIndependentAssessment), nameof(IsAssistedAssessment), nameof(IsNotYetAssessment),
            nameof(ShowPracticeHint), nameof(PracticeUsedHint), nameof(CanAssessIndependently),
            nameof(PracticeHints), nameof(PracticeChoices), nameof(ShowPracticeChoices), nameof(PracticeHintLabel),
            nameof(PracticeMeaningCue), nameof(PracticeSubtitleTranslation), nameof(CanPlayPracticeSlowly), nameof(ShowPracticeResponseReview),
            nameof(PracticeNextIndependent), nameof(PracticeNextWithHelp), nameof(PracticeNextNotYet), nameof(ShowPracticeNextReview),
            nameof(PracticeIndependentTip), nameof(PracticeIndependentCount), nameof(PracticeWithHelpCount), nameof(PracticeNotYetCount),
            nameof(PracticeViewedCount), nameof(HasAssessedPractice), nameof(PracticeViewedSummary), nameof(ShowPracticeNextButton), nameof(ShowPracticeAudio),
            nameof(PracticeSlotAnswer), nameof(UseLetterSlots), nameof(PracticeResponseHelp), nameof(PracticeResumeSummary),
            nameof(PracticeUnfamiliarCount), nameof(PracticeRetryLabel), nameof(IsListeningQuestion), nameof(PracticeSourceLine) })
            OnPropertyChanged(property);
    }
    [RelayCommand]
    private void ChoosePractice() => ClearPracticeQuestion();
    [RelayCommand]
    private Task PlayPracticeAsync() => PlayAsync(Session?.Card);

    [RelayCommand]
    private Task PlayPracticeSlowlyAsync() => PlayAsync(Session?.Card, SlowTempo);

    [RelayCommand]
    private Task PausePracticeAsync() => RunAsync(async () =>
    {
        await SaveRoundAsync();
        ClearPracticeQuestion();
        Status = UiStrings.Get("UiPracticePaused");
    });

    [RelayCommand]
    private Task SavePracticeDraftAsync() => RunAsync(SaveRoundAsync);

    [RelayCommand]
    private Task ContinueAsFreePracticeAsync() => RunAsync(async () =>
    {
        if (round is null || round.Complete) return;
        round = round with { Items = round.Items.Select((item, index) => index == round.Attempts.Length
            ? item with { ScheduledReview = false, PreviousReviewId = null, ReviewEventId = null } : item).ToArray() };
        await SaveRoundAsync();
    });

}

/// <summary>A revealed hint with its localized label.</summary>
public sealed record PracticeHintView(string Label, string Text);
/// <summary>A localized option for the exercise picker.</summary>
public sealed record PracticeOption(PracticeKind Kind, string Label);
/// <summary>The selected card and its generated exercise.</summary>
public sealed record PracticeSession(StudyResult Card, PracticeQuestion Question);
