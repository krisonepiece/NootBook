using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NootBook.Application.Learning;
using NootBook.Application.Library;
using NootBook.Desktop.Services;
using NootBook.Package.Sqlite;

namespace NootBook.Desktop.ViewModels;

/// <summary>Personal pins, practice, and scheduled review.</summary>
public partial class StudyLibraryViewModel : ViewModelBase, ISpeechPlaybackModel
{
    private readonly AppServices services;
    private readonly Func<StudyCardEntry, Task> open;
    private readonly StudyCardCatalog cards;
    private readonly List<ReviewEvent> history = [];
    private Guid eventId;
    private Guid? previousEvent;
    private bool active = true;
    private int? smallReviewRemaining;

    internal StudyLibraryViewModel(AppServices services, Func<StudyCardEntry, Task> open)
    {
        this.services = services;
        this.open = open;
        cards = new StudyCardCatalog(services.Notebooks);
    }

    /// <summary>The current study destination.</summary>
    public StudyPage Page { get; init; }

    /// <summary>Whether the personal collection is visible.</summary>
    public bool IsPins => Page == StudyPage.Pins;
    /// <summary>Whether free practice is visible.</summary>
    public bool IsPractice => Page is StudyPage.Practice or StudyPage.Today;
    /// <summary>Whether a mixed daily round is visible.</summary>
    public bool IsToday => Page == StudyPage.Today;
    /// <summary>Whether scheduled review is visible.</summary>
    public bool IsReview => Page == StudyPage.Review;
    /// <summary>Localized label for the current study destination.</summary>
    public string PageTitle => UiStrings.Get(Page switch
    {
        StudyPage.Pins => "UiMyPins",
        StudyPage.Practice => "UiPractice",
        StudyPage.Today => "UiToday",
        StudyPage.Review => "UiStudyReview",
        _ => throw new ArgumentOutOfRangeException(nameof(Page)),
    });

    /// <summary>Available notebook filters.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<StudyFilter> Sources { get; private set; } = [];
    /// <summary>Active source filter.</summary>
    [ObservableProperty]
    public partial StudyFilter? Source { get; set; }
    /// <summary>Pinned cards currently available in the library, including cards due later.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPins), nameof(ReviewEmptyMessage))]
    public partial IReadOnlyList<StudyResult> MyPins { get; private set; } = [];
    /// <summary>Focused item in the personal collection.</summary>
    [ObservableProperty]
    public partial StudyResult? SelectedPin { get; set; }
    /// <summary>Whether the library contains any pinned cards.</summary>
    public bool HasPins => MyPins.Count > 0;
    /// <summary>Explains how to get started or when the current queue is complete.</summary>
    public string ReviewEmptyMessage => !HasPins ? UiStrings.Get("UiReviewNoPinsBody")
        : SmallReviewComplete && RemainingDueCount > 0 ? string.Format(UiStrings.Get("UiReviewRoundCompleteBody"), RemainingDueCount)
        : UiStrings.Get("UiReviewAllCompleteBody");
    /// <summary>Card currently being reviewed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReviewPrompt), nameof(ReviewAnswer), nameof(CanRate), nameof(NeedsReviewAudio), nameof(CanRevealReview), nameof(HasReviewCard), nameof(ShowReviewRatings), nameof(ShowReviewReveal))]
    public partial StudyResult? ReviewCard { get; private set; }
    /// <summary>Whether to reveal the answer.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReviewPrompt), nameof(CanRate), nameof(ShowReviewRatings), nameof(ShowReviewReveal))]
    public partial bool AnswerShown { get; set; }
    /// <summary>Hide the front text for cards with original audio.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReviewPrompt), nameof(ReviewAnswer), nameof(NeedsReviewAudio), nameof(CanRevealReview), nameof(CanRate), nameof(ShowReviewRatings), nameof(ShowReviewReveal))]
    public partial bool Listening { get; set; }
    /// <summary>Page operation state.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRate), nameof(CanRevealReview))]
    public partial bool IsBusy { get; private set; }
    /// <summary>Study operation feedback.</summary>
    [ObservableProperty]
    public partial string? Status { get; private set; }

    internal void ReportVideoError(Exception exception) => Status = UiStrings.ErrorDetail(exception);
    /// <summary>Today's due cards and completed review activity.</summary>
    [ObservableProperty]
    public partial string? ReviewSummary { get; private set; }
    /// <summary>Whether the answer is ready to rate.</summary>
    public bool CanRate => !IsBusy && AnswerShown && ReviewCard is not null && !NeedsReviewAudio;
    /// <summary>Visible front text or listening instruction.</summary>
    public string? ReviewPrompt => NeedsReviewAudio ? null : ReviewQuestion?.Prompt ?? (ReviewCard is null ? null : UiStrings.Get("UiStudyListenPrompt"));
    /// <summary>Answer text for a revealed card.</summary>
    public string ReviewAnswer => ReviewQuestion?.Answer ?? UiStrings.Get("UiStudyNoExplanation");

    private PracticeQuestion? ReviewQuestion => ReviewCard is { } card && !NeedsReviewAudio
        ? QuestionGenerator.Create(Listening ? PracticeKind.Listening : PracticeKind.Recall,
            card.Entry.Text, card.Entry.Explanation, null, card.HasAudio)
        : null;

    internal Task LoadAsync() => RunAsync(async () =>
    {
        var library = await services.Library.ListAsync();
        if (IsReview || IsPins)
            await LoadQueueAsync(library);
        else if (IsPractice)
            await LoadPracticeCardsAsync(library);
    });

    [RelayCommand]
    private Task RefreshQueueAsync() => RunAsync(async () =>
    {
        smallReviewRemaining = null;
        smallReviewSize = 0;
        await LoadQueueAsync(await services.Library.ListAsync());
    });

    [RelayCommand]
    private void RevealAnswer()
    {
        if (CanRevealReview) AnswerShown = true;
    }

    [RelayCommand]
    private Task OpenPinSourceAsync() => SelectedPin is { } item ? RunAsync(() => open(item.Entry)) : Task.CompletedTask;

    [RelayCommand]
    private Task UnpinAsync() => RunAsync(async () =>
    {
        if (SelectedPin is not { Entry: var item })
            return;
        await Task.Run(() => services.Learning.SetCardPinnedAsync(item.NotebookId, item.ItemId, false));
        await LoadQueueAsync(await services.Library.ListAsync());
        Status = UiStrings.Get("UiUnpinned");
        ToastService.ShowUndo(Status, () => RunAsync(async () =>
        {
            await Task.Run(() => services.Learning.SetCardPinnedAsync(item.NotebookId, item.ItemId, true));
            await LoadQueueAsync(await services.Library.ListAsync());
            Status = UiStrings.Get("UiUndoCompleted");
        }));
    });

    [RelayCommand]
    private Task PlayPinnedAsync() => PlayAsync(SelectedPin);

    /// <summary>Speech rate shared by original text and examples.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(IncreaseSpeechSpeedCommand))]
    [NotifyCanExecuteChangedFor(nameof(DecreaseSpeechSpeedCommand))]
    public partial double SpeechSpeed { get; set; } = DesktopPreferences.Load().SpeechSpeed;

    private bool CanIncreaseSpeechSpeed => SpeechSpeed < 2;
    private bool CanDecreaseSpeechSpeed => SpeechSpeed > 0.5;

    [RelayCommand(CanExecute = nameof(CanIncreaseSpeechSpeed))]
    private void IncreaseSpeechSpeed() => SpeechSpeed = Math.Min(2, Math.Round(SpeechSpeed + 0.1, 1));

    [RelayCommand(CanExecute = nameof(CanDecreaseSpeechSpeed))]
    private void DecreaseSpeechSpeed() => SpeechSpeed = Math.Max(0.5, Math.Round(SpeechSpeed - 0.1, 1));

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task ReadAloudAsync(string? text, CancellationToken token)
    {
        if (SelectedPin is not { Entry: var entry } || string.IsNullOrWhiteSpace(text))
            return;
        try
        {
            services.AudioPlayer.Stop();
            var notebook = await Task.Run(() => services.Notebooks.LoadAsync(entry.Directory, token), token);
            if (notebook?.NotebookId != entry.NotebookId || notebook.Revision != entry.Revision)
            {
                Status = UiStrings.Get("UiNotebookChanged");
                return;
            }
            var path = await Task.Run(() => services.Speech.SynthesizeAsync(text, notebook.SourceLanguage,
                SpeechSpeed, token), token);
            token.ThrowIfCancellationRequested();
            if (active && ReferenceEquals(SelectedPin?.Entry, entry))
                services.AudioPlayer.Play(path);
        }
        catch (OperationCanceledException) { }
        catch (Exception exception)
        {
            Status = string.Format(UiStrings.Get("UiReadAloudFailed"), UiStrings.ErrorDetail(exception));
            DesktopDiagnostics.Failure(Status, exception);
        }
    }

    [RelayCommand]
    private Task PlayReviewAsync()
    {
        ReviewHeard = true;
        return PlayAsync(ReviewCard);
    }

    /// <summary>Playback rate of the slow listening button.</summary>
    internal const double SlowTempo = 0.75;

    private Task PlayAsync(StudyResult? item, double tempo = 1) => RunAsync(async () =>
    {
        if (item is null || !item.HasAudio)
        {
            Status = UiStrings.Get("UiStudyNoAudio");
            return;
        }
        var notebook = await Task.Run(() => services.Notebooks.LoadAsync(item.Entry.Directory));
        if (notebook?.NotebookId != item.Entry.NotebookId || notebook.Revision != item.Entry.Revision)
        {
            Status = UiStrings.Get("UiNotebookChanged");
            return;
        }
        string? path;
        try
        {
            path = item.AudioFile ?? await PracticeAudioCache.GetAsync(item.Entry);
            if (path is not null && tempo != 1)
                path = await PracticeAudioCache.SlowAsync(path, tempo);
        }
        catch (Exception exception)
        {
            Status = string.Format(UiStrings.Get("UiStudyMediaAudioFailed"), UiStrings.ErrorDetail(exception));
            DesktopDiagnostics.Failure(Status, exception);
            return;
        }
        if (path is null)
            Status = UiStrings.Get("UiStudyNoAudio");
        else if (active)
            services.AudioPlayer.Play(path);
    });

    /// <summary>Whether playing this card first needs FFmpeg to cut audio from linked media.</summary>
    internal static bool NeedsMediaCut(StudyResult? item) => item is { AudioFile: null, CanCutFromMedia: true } &&
        !PracticeAudioCache.Contains(item.Entry);

    internal Task RateAsync(ReviewRating rating) => RunAsync(async () =>
    {
        if (!AnswerShown || NeedsReviewAudio || ReviewCard is not { Entry: var card })
            return;
        var id = eventId;
        var previous = previousEvent;
        var now = DateTimeOffset.UtcNow;
        ReviewEvent recorded;
        try
        {
            recorded = await Task.Run(() => services.Learning.RateAsync(card.NotebookId, card.ItemId, id, previous, now, rating));
        }
        catch (InvalidOperationException)
        {
            await LoadQueueAsync(await services.Library.ListAsync());
            Status = UiStrings.Get("UiStudyReviewChanged");
            return;
        }
        history.Add(recorded);
        if (smallReviewRemaining is > 0) smallReviewRemaining--;
        if (active)
            services.AudioPlayer.Stop();
        UpdateQueue(now);
    });

    internal Task BackupAsync(string path) => RunAsync(async () =>
    {
        await Task.Run(() => services.Learning.BackupAsync(path));
        Status = UiStrings.Get("UiStudyBackupSaved");
    });

    internal Task RestoreAsync(string path) => RunAsync(async () =>
    {
        await Task.Run(() => services.Learning.RestoreAsync(path));
        await LoadQueueAsync(await services.Library.ListAsync());
        Status = UiStrings.Get("UiStudyBackupRestored");
    });

    internal void Leave()
    {
        _ = FlushPinNoteAsync();
        active = false;
        ReadAloudCancelCommand.Execute(null);
        services.AudioPlayer.Stop();
    }

    private async Task LoadQueueAsync(IReadOnlyList<LibraryEntry> library)
    {
        var selected = SelectedPin?.Entry;
        var result = await Task.Run(async () =>
        {
            var pins = await services.Learning.LoadMyPinsAsync(library.Select(item => item.NotebookId));
            var pinnedIds = pins.Select(pin => (pin.NotebookId, pin.CardId)).ToHashSet();
            var pinnedNotebooks = pins.Select(pin => pin.NotebookId).ToHashSet();
            var pinnedCards = (await cards.ListAsync(library.Where(item => pinnedNotebooks.Contains(item.NotebookId))))
                .Where(card => pinnedIds.Contains((card.NotebookId, card.ItemId)))
                .DistinctBy(card => (card.NotebookId, card.ItemId)).ToArray();
            return (Pins: pins, Cards: pinnedCards, History: IsReview ? await services.Learning.LoadReviewsAsync() : []);
        });
        RememberReviewSchedule(result.Pins);
        MyPins = StudyResult.WithLinkedMedia(result.Cards);
        SelectedPin = MyPins.FirstOrDefault(item => item.Entry.NotebookId == selected?.NotebookId &&
            item.Entry.ItemId == selected?.ItemId) ?? MyPins.FirstOrDefault();
        history.Clear();
        history.AddRange(result.History);
        if (IsReview)
            UpdateQueue(DateTimeOffset.UtcNow);
    }

    private void UpdateQueue(DateTimeOffset now)
    {
        var zone = TimeZoneInfo.Local;
        var day = ReviewScheduler.LocalDay(now, zone);
        var progress = ReviewScheduler.GetProgress(history, zone);
        var due = MyPins.Select(item => item.Entry).Where(IsReviewScheduled)
            .Select(card => (Card: card, Progress: progress.GetValueOrDefault((card.NotebookId, card.ItemId))))
            .Where(item => item.Progress is null || item.Progress.DueOn <= day)
            .Select(item => (item.Card, Previous: item.Progress?.LastReview))
            .OrderBy(item => item.Previous?.Rating == ReviewRating.Again && ReviewScheduler.LocalDay(item.Previous.ReviewedUtc, zone) == day)
            .ThenBy(item => item.Previous?.ReviewedUtc).ToArray();
        var next = due.FirstOrDefault();
        eventId = Guid.NewGuid();
        previousEvent = next.Previous?.Id;
        AnswerShown = false;
        ReviewCard = next.Card is null ? null : new(next.Card);
        if (smallReviewRemaining == 0) ReviewCard = null;
        var today = history.Where(item => ReviewScheduler.LocalDay(item.ReviewedUtc, zone) == day).ToArray();
        var completed = today.Where(item => item.Rating != ReviewRating.Again).Select(item => (item.NotebookId, item.CardId)).Distinct().Count();
        ReviewSummary = string.Format(UiStrings.Get("UiStudyReviewSummary"), due.Length, completed, history.Count);
        RemainingDueCount = due.Length;
        NotifyReviewState();
        ReviewHeard = false;
        UpdateReviewLog(today);
        foreach (var property in new[] { nameof(AgainNext), nameof(HardNext), nameof(GoodNext), nameof(EasyNext) })
            OnPropertyChanged(property);
    }

    /// <summary>When the card comes back if rated again.</summary>
    public string AgainNext => NextReview(ReviewRating.Again);
    /// <summary>When the card comes back if rated hard.</summary>
    public string HardNext => NextReview(ReviewRating.Hard);
    /// <summary>When the card comes back if rated good.</summary>
    public string GoodNext => NextReview(ReviewRating.Good);
    /// <summary>When the card comes back if rated easy.</summary>
    public string EasyNext => NextReview(ReviewRating.Easy);

    private string NextReview(ReviewRating rating)
    {
        if (ReviewCard is not { Entry: var card }) return "";
        var previous = history.LastOrDefault(item => item.NotebookId == card.NotebookId && item.CardId == card.ItemId);
        return IntervalLabel(ReviewScheduler.Record(Guid.Empty, card.NotebookId, card.ItemId, DateTimeOffset.UtcNow, rating, previous).IntervalDays);
    }

    [RelayCommand]
    private Task SmallReviewAsync() => RunAsync(async () =>
    {
        smallReviewRemaining = null;
        await LoadQueueAsync(await services.Library.ListAsync());
        smallReviewSize = Math.Min(5, RemainingDueCount);
        smallReviewRemaining = smallReviewSize;
        UpdateQueue(DateTimeOffset.UtcNow);
    });

    // Study pages also read notebooks, so a corruption error alone does not say which file is damaged.
    private async Task<bool> IsLearningDataCorruptAsync(Exception exception)
    {
        if (exception is LearningDataCorruptException || !SqliteLearningStore.IsCorruption(exception))
            return exception is LearningDataCorruptException;
        try
        {
            return await Task.Run(() => services.Learning.IsCorruptAsync());
        }
        catch (Exception failure)
        {
            DesktopDiagnostics.Failure("Could not check the private learning data.", failure);
            return false;
        }
    }

    private async Task RunAsync(Func<Task> action)
    {
        if (IsBusy || !active)
            return;
        IsBusy = true;
        // Work in progress is shown by disabled controls, not a toast; only results and failures are announced.
        Status = null;
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            var message = UiStrings.Get(await IsLearningDataCorruptAsync(ex) ? "UiLearningDataCorrupt" : "UiStudyFailed");
            DesktopDiagnostics.Failure(message, ex);
            Status = message;
        }
        finally { IsBusy = false; }
    }
}

/// <summary>Localized filter option.</summary>
public sealed record StudyFilter(string Display, string? Value)
{
    /// <inheritdoc />
    public override string ToString() => Display;
}

/// <summary>Study card presentation and safe local audio resolution.</summary>
public sealed record StudyResult(StudyCardEntry Entry)
{
    /// <summary>Whether the practice entry has a recorded subtitle position.</summary>
    public bool HasVideoSource => OperatingSystem.IsWindows() && Entry.StartMs.HasValue;

    /// <summary>Source and category for scanning the personal collection, without playback timing.</summary>
    public string CollectionSourceLabel => string.Join(" · ", new[]
        { Entry.Source, Entry.Title == Entry.Source ? "" : Entry.Title, Entry.Category }.Where(value => value.Length > 0));

    /// <summary>Source name, shelf category and start time when available.</summary>
    public string SourceLabel => string.Join(" · ", new[] { Entry.Source, Entry.Title == Entry.Source ? "" : Entry.Title, Entry.Category,
        Entry.StartMs is { } start ? DialogueItemViewModel.FormatTime(TimeSpan.FromMilliseconds(start)) : "" }
        .Where(value => value.Length > 0));

    /// <summary>Localized category of the saved card.</summary>
    public string Kind => UiStrings.Get(Entry.Card?.Kind switch { "word" => "UiWord", "sentence" => "UiSentence", _ => "UiPhrase" });

    /// <summary>Whether the original audio is available, as a saved clip or from local media linked to the notebook.</summary>
    public bool HasAudio => AudioFile is not null || CanCutFromMedia;

    /// <summary>Whether the subtitle span can be cut from a local video or audio file linked on this device.</summary>
    internal bool CanCutFromMedia => Entry is { MediaPath: { Length: > 0 } media, StartMs: { } start, EndMs: { } end } &&
        start < end && File.Exists(media);

    /// <summary>Wraps catalog entries and resolves each notebook source's linked local media once.</summary>
    internal static StudyResult[] WithLinkedMedia(IEnumerable<StudyCardEntry> entries)
    {
        var links = new Dictionary<(Guid, Guid), string?>();
        return entries.Select(entry =>
        {
            if (entry.EndMs is null)
                return new StudyResult(entry);
            var key = (entry.NotebookId, entry.MediaSourceId ?? Guid.Empty);
            if (!links.TryGetValue(key, out var media))
                links[key] = media = LocalVideoLinks.Find(key.Item1, key.Item2)?.Path;
            return new StudyResult(media is null ? entry : entry with { MediaPath = media });
        }).ToArray();
    }

    internal string? AudioFile
    {
        get
        {
            if (Entry.AudioPath is not { Length: > 0 } relative || Path.IsPathRooted(relative))
                return null;
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Entry.Directory)) + Path.DirectorySeparatorChar;
            var path = Path.GetFullPath(Path.Combine(root, relative));
            return path.StartsWith(root, StringComparison.OrdinalIgnoreCase) && File.Exists(path) ? path : null;
        }
    }
}
