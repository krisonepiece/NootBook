using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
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
    [NotifyPropertyChangedFor(nameof(PracticeAvailability), nameof(CanStartPractice), nameof(PracticeUnavailableText))]
    public partial PracticeOption? PracticeMode { get; set; }
    /// <summary>Supported short round sizes.</summary>
    public IReadOnlyList<int> RoundSizes { get; } = [3, 5, 10];
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PracticeAvailability))]
    public partial int RoundSize { get; set; } = 5;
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
    /// <summary>bool CanStartPractice.</summary>
    public bool CanStartPractice => EligibleCards.Count > 0;
    private IReadOnlyList<StudyResult> EligibleCards => PracticeCards.Where(card =>
        IsToday || CreateQuestion(card, PracticeMode?.Kind ?? PracticeKind.Recall) is not null).ToArray();
    /// <summary>Why no card fits the chosen exercise, with the listening requirement spelled out.</summary>
    public string PracticeUnavailableText => UiStrings.Get(PracticeMode?.Kind == PracticeKind.Listening
        ? "UiPracticeUnavailableListening" : "UiPracticeUnavailable");
    /// <summary>string PracticeAvailability.</summary>
    public string PracticeAvailability => string.Format(UiStrings.Get("UiPracticeAvailability"), EligibleCards.Count,
        Math.Min(RoundSize, EligibleCards.Count), Math.Max(1, Math.Min(RoundSize, EligibleCards.Count)));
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
    public bool HasUnfamiliarCards => round?.Attempts.Any(a => a.Outcome is PracticeOutcome.WithHelp or PracticeOutcome.NotYet) == true;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAdvancePractice), nameof(ShowPracticeInput), nameof(CanUsePracticeHint), nameof(ShowPracticeHint))]
    public partial bool PracticeAnswerShown { get; private set; }
    [ObservableProperty]
    public partial string PracticeResponse { get; set; } = "";
    [ObservableProperty]
    public partial string? PracticeFeedback { get; private set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUsePracticeHint), nameof(ShowPracticeHint))]
    public partial string? PracticeHint { get; private set; }
    /// <summary>Hints are relevant before revealing the reference answer.</summary>
    public bool ShowPracticeHint => !PracticeAnswerShown && !string.IsNullOrEmpty(PracticeHint);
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
    public string? PracticePrompt => Session is { } current ? current.Question.Prompt ?? UiStrings.Get("UiStudyListenPrompt") : null;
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
    /// <summary>Short response guidance appropriate to the chosen task.</summary>
    public string PracticeResponseHelp => UiStrings.Get(Session?.Question.Kind switch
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
    public bool CanUsePracticeHint => Session is { } session && !PracticeAnswerShown &&
        string.IsNullOrEmpty(PracticeHint) && HintFor(session.Card, session.Question) is not null;

    /// <summary>Private note for the currently selected pin.</summary>
    [ObservableProperty]
    public partial string PinNote { get; set; } = "";

    /// <summary>Whether the selected pin's note is ready to edit.</summary>
    [ObservableProperty]
    public partial bool PinNoteReady { get; private set; }

    partial void OnSelectedPinChanged(StudyResult? value)
    {
        ReadAloudCancelCommand.Execute(null);
        if (IsPins)
            services.AudioPlayer.Stop();
        if (IsPins)
            _ = LoadPinNoteAsync(value);
    }

    private async Task LoadPinNoteAsync(StudyResult? item)
    {
        PinNoteReady = false;
        PinNote = "";
        if (item is not { Entry: var card })
            return;

        try
        {
            var note = await Task.Run(() => services.Learning.LoadCardNoteAsync(card.NotebookId, card.ItemId));
            if (!active || !ReferenceEquals(SelectedPin, item))
                return;
            PinNote = note?.Note ?? "";
            PinNoteReady = note?.IsPinned == true;
        }
        catch (Exception exception)
        {
            if (active && ReferenceEquals(SelectedPin, item))
                Status = UiStrings.Get("UiStudyFailed");
            DesktopDiagnostics.Failure("Could not load the pin note.", exception);
        }
    }

    [RelayCommand]
    private Task SavePinNoteAsync() => RunAsync(async () =>
    {
        if (SelectedPin is not { Entry: var card } || !PinNoteReady)
            return;
        var note = PinNote;
        await Task.Run(() => services.Learning.SaveCardNoteAsync(card.NotebookId, card.ItemId, note));
        Status = UiStrings.Get("UiNoteSaved");
    });

    private async Task LoadPracticeCardsAsync(IReadOnlyList<LibraryEntry> library)
    {
        practiceCards = await Task.Run(async () => StudyResult.WithLinkedMedia(await cards.ListAsync(library)));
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
                    { SourceText = line.OriginalText, VideoSourceId = reference.SourceId,
                      EndMs = line.Range.EndMs, MediaSourceId = reference.SourceId }));
            }
        }
        practiceCards = StudyResult.WithLinkedMedia(waiting.Select(item => item.Entry)).Concat(practiceCards).DistinctBy(c => (c.Entry.NotebookId, c.Entry.ItemId)).ToArray();
        if (IsToday)
        {
            var pins = await services.Learning.LoadMyPinsAsync(library.Select(e => e.NotebookId));
            var progress = ReviewScheduler.GetProgress(await services.Learning.LoadReviewsAsync(), TimeZoneInfo.Local);
            var day = ReviewScheduler.LocalDay(DateTimeOffset.UtcNow, TimeZoneInfo.Local);
            var due = pins.Where(p => !progress.TryGetValue((p.NotebookId, p.CardId), out var state) || state.DueOn <= day)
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
        PracticeFeedback = PracticeHint = null;
        Outcome = null;
        if (!IsBusy) Status = null;
    }

    [RelayCommand]
    private Task StartPracticeAsync() => RunAsync(StartPracticeRoundAsync);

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
                review ? todayReviews[(c.Entry.NotebookId, c.Entry.ItemId)] : null, review ? Guid.NewGuid() : null);
        }).ToArray();
        ClearPracticeQuestion();
        round = new(Guid.NewGuid(), items, [], ActiveAnswering);
        await SaveRoundAsync();
        await ShowPracticeItemAsync();
    }

    [RelayCommand]
    private Task ResumePracticeAsync() => RunAsync(async () =>
    {
        if (resumableRound is not { Complete: false }) return;
        round = resumableRound;
        ActiveAnswering = round.ActiveAnswering;
        await ShowPracticeItemAsync();
    });

    private async Task ShowPracticeItemAsync()
    {
        if (round is null) return;
        if (round.Complete)
        {
            Session = null;
            PracticeComplete = true;
            NotifyPractice();
            return;
        }
        var item = round.Items[round.Attempts.Length];
        var card = practiceCards.FirstOrDefault(c => c.Entry.NotebookId == item.NotebookId && c.Entry.ItemId == item.CardId);
        var notebook = card is null ? null : await Task.Run(() => services.Notebooks.LoadAsync(card.Entry.Directory));
        if (!active) return;
        if (card is null || notebook?.NotebookId != item.NotebookId || notebook.Revision != item.Revision ||
            CreateQuestion(card, item.Kind) is not { } question)
        {
            ClearPracticeQuestion();
            Status = UiStrings.Get("UiNotebookChanged");
            return;
        }
        PracticeComplete = false;
        Session = new(card, question);
        PracticeResponse = round.Response;
        PracticeHint = round.UsedHint ? HintFor(card, question) : null;
        PracticeAnswerShown = round.Revealed;
        Outcome = round.Outcome;
        PracticeFeedback = round.Revealed ? CompareResponse() : null;
        NotifyPractice();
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
        PracticeHint = HintFor(Session.Card, Session.Question);
        round = round with { UsedHint = true };
        await SaveRoundAsync();
    });
    private static string? HintFor(StudyResult card, PracticeQuestion question)
    {
        var hint = PracticeHintGenerator.Create(question, card.Entry.Text, card.Entry.Explanation);
        return hint is null ? null : string.Format(UiStrings.Get(hint.IsMeaningCue
            ? "UiPracticeMeaningCue" : "UiPracticeAnswerCue"), hint.Text);
    }

    [RelayCommand]
    private Task AssessPracticeAsync(string assessment) => RunAsync(async () =>
    {
        if (!PracticeAnswerShown || !Enum.TryParse<PracticeOutcome>(assessment, out var outcome) || outcome == PracticeOutcome.Viewed) return;
        // A hint prevents an independent result. A blank objective response is not an answer.
        if (outcome == PracticeOutcome.Independent && round?.UsedHint == true) outcome = PracticeOutcome.WithHelp;
        if (string.IsNullOrWhiteSpace(PracticeResponse) && Session?.Question.Kind is PracticeKind.Cloze or PracticeKind.Listening)
            outcome = PracticeOutcome.NotYet;
        Outcome = outcome;
        await SaveRoundAsync();
    });

    [RelayCommand]
    private Task NextPracticeAsync() => RunAsync(async () =>
    {
        if (!CanAdvancePractice || round is null || Session is null) return;
        var card = Session.Card.Entry;
        var notebook = await services.Notebooks.LoadAsync(card.Directory);
        if (notebook?.NotebookId != card.NotebookId || notebook.Revision != card.Revision)
        {
            Status = UiStrings.Get("UiNotebookChanged");
            return;
        }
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
                return;
            }
        }
        var attempt = new PracticeAttempt(task.ReviewEventId ?? Guid.NewGuid(), round.Id, card.NotebookId, card.ItemId, Session.Question.Kind,
            PracticeResponse, round.UsedHint, ActiveAnswering ? Outcome!.Value : PracticeOutcome.Viewed, DateTimeOffset.UtcNow);
        var next = round with { Attempts = [..round.Attempts, attempt], Response = "", UsedHint = false, Revealed = false, Outcome = null };
        await services.Learning.SavePracticeRoundAsync(PracticeSlot, next);
        round = resumableRound = next;
        services.AudioPlayer.Stop();
        await ShowPracticeItemAsync();
    });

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
            nameof(ShowPracticeHint), nameof(PracticeUsedHint), nameof(CanAssessIndependently) })
            OnPropertyChanged(property);
    }
    [RelayCommand]
    private void ChoosePractice() => ClearPracticeQuestion();
    [RelayCommand]
    private Task PlayPracticeAsync() => PlayAsync(Session?.Card);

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

/// <summary>A localized option for the exercise picker.</summary>
public sealed record PracticeOption(PracticeKind Kind, string Label);
/// <summary>The selected card and its generated exercise.</summary>
public sealed record PracticeSession(StudyResult Card, PracticeQuestion Question);
