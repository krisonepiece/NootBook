using CommunityToolkit.Mvvm.ComponentModel;
using NootBook.Application.Learning;
using NootBook.Desktop.Services;
using NootBook.Package.Sqlite;

namespace NootBook.Desktop.ViewModels;

public partial class StudyLibraryViewModel
{
    /// <summary>Delay after the last keystroke before a personal note is saved.</summary>
    internal static readonly TimeSpan NoteAutosaveDelay = TimeSpan.FromMilliseconds(700);

    private HashSet<(Guid NotebookId, Guid CardId)> unscheduledPins = [];
    private CancellationTokenSource? pendingNoteSave;
    private StudyResult? noteOwner;
    private string pendingNoteText = "";
    private bool loadingPinNote;
    private bool loadingReviewSwitch;

    /// <summary>Private note for the currently selected pin. Saved automatically after typing pauses.</summary>
    [ObservableProperty]
    public partial string PinNote { get; set; } = "";

    /// <summary>Whether the selected pin's note is ready to edit.</summary>
    [ObservableProperty]
    public partial bool PinNoteReady { get; private set; }

    /// <summary>Short autosave feedback shown next to the note.</summary>
    [ObservableProperty]
    public partial string? PinNoteStatus { get; private set; }

    /// <summary>Whether the selected pin appears in scheduled review.</summary>
    [ObservableProperty]
    public partial bool SelectedPinReviewScheduled { get; set; } = true;

    /// <summary>Text search over the collection.</summary>
    [ObservableProperty]
    public partial string PinSearch { get; set; } = "";

    /// <summary>Pins that match the search, as list rows.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoMatchingPins))]
    public partial IReadOnlyList<PinRow> VisiblePins { get; private set; } = [];

    /// <summary>Selected list row; mirrors <see cref="SelectedPin"/>.</summary>
    [ObservableProperty]
    public partial PinRow? SelectedPinRow { get; set; }

    /// <summary>Whether the search hides every pin.</summary>
    public bool HasNoMatchingPins => HasPins && VisiblePins.Count == 0;

    /// <summary>Number of pins, shown next to the search box.</summary>
    public string PinCountLabel => string.Format(UiStrings.Get("UiPinCount"), MyPins.Count);

    partial void OnMyPinsChanged(IReadOnlyList<StudyResult> value)
    {
        OnPropertyChanged(nameof(PinCountLabel));
        ApplyPinFilter();
    }

    partial void OnPinSearchChanged(string value)
    {
        ApplyPinFilter();
        if (SelectedPinRow is null && VisiblePins.Count > 0)
            SelectedPin = VisiblePins[0].Result;
    }

    private void ApplyPinFilter()
    {
        var search = PinSearch.Trim();
        VisiblePins = MyPins.Where(item => search.Length == 0 ||
                new[] { item.Entry.Text, item.Entry.Explanation, item.Entry.Card?.DictionaryForm }.Any(value =>
                    value?.Contains(search, StringComparison.CurrentCultureIgnoreCase) == true))
            .Select(item => new PinRow(item) { IsReviewScheduled = IsReviewScheduled(item.Entry) }).ToArray();
        SelectedPinRow = VisiblePins.FirstOrDefault(row => ReferenceEquals(row.Result, SelectedPin));
    }

    partial void OnSelectedPinRowChanged(PinRow? value)
    {
        if (value is not null && !ReferenceEquals(value.Result, SelectedPin))
            SelectedPin = value.Result;
    }

    /// <summary>Whether a pin takes part in scheduled review.</summary>
    internal bool IsReviewScheduled(StudyCardEntry card) => !unscheduledPins.Contains((card.NotebookId, card.ItemId));

    private void RememberReviewSchedule(IEnumerable<MyPin> pins) =>
        unscheduledPins = pins.Where(pin => !pin.IsReviewScheduled).Select(pin => (pin.NotebookId, pin.CardId)).ToHashSet();

    partial void OnSelectedPinChanged(StudyResult? value)
    {
        ReadAloudCancelCommand.Execute(null);
        if (!IsPins)
            return;
        services.AudioPlayer.Stop();
        _ = FlushPinNoteAsync();
        SelectedPinRow = VisiblePins.FirstOrDefault(row => ReferenceEquals(row.Result, value));
        loadingReviewSwitch = true;
        SelectedPinReviewScheduled = value is null || IsReviewScheduled(value.Entry);
        loadingReviewSwitch = false;
        _ = LoadPinNoteAsync(value);
    }

    partial void OnSelectedPinReviewScheduledChanged(bool value)
    {
        if (loadingReviewSwitch || SelectedPin is not { Entry: var card })
            return;
        _ = SaveReviewScheduleAsync(card.NotebookId, card.ItemId, value);
    }

    private async Task SaveReviewScheduleAsync(Guid notebook, Guid card, bool scheduled)
    {
        try
        {
            await Task.Run(() => services.Learning.SetCardReviewScheduledAsync(notebook, card, scheduled));
            if (scheduled)
                unscheduledPins.Remove((notebook, card));
            else
                unscheduledPins.Add((notebook, card));
            foreach (var row in VisiblePins.Where(row => row.Result.Entry.NotebookId == notebook && row.Result.Entry.ItemId == card))
                row.IsReviewScheduled = scheduled;
            Status = UiStrings.Get(scheduled ? "UiPinReviewOn" : "UiPinReviewOff");
        }
        catch (Exception exception)
        {
            Status = UiStrings.Get("UiStudyFailed");
            DesktopDiagnostics.Failure("Could not change the review schedule of a pin.", exception);
            if (SelectedPin is { Entry: var shown } && shown.NotebookId == notebook && shown.ItemId == card)
            {
                loadingReviewSwitch = true;
                SelectedPinReviewScheduled = !scheduled;
                loadingReviewSwitch = false;
            }
        }
    }

    partial void OnPinNoteChanged(string value)
    {
        if (loadingPinNote || !PinNoteReady || SelectedPin is null)
            return;
        noteOwner = SelectedPin;
        pendingNoteText = value;
        PinNoteStatus = null;
        pendingNoteSave?.Cancel();
        var pending = pendingNoteSave = new CancellationTokenSource();
        _ = SaveNoteLaterAsync(pending.Token);
    }

    private async Task SaveNoteLaterAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(NoteAutosaveDelay, token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        await FlushPinNoteAsync();
    }

    /// <summary>Saves a note that is still waiting for its autosave delay.</summary>
    internal async Task FlushPinNoteAsync()
    {
        if (noteOwner is not { Entry: var card } owner)
            return;
        pendingNoteSave?.Cancel();
        pendingNoteSave = null;
        noteOwner = null;
        var note = pendingNoteText;
        try
        {
            await Task.Run(() => services.Learning.SaveCardNoteAsync(card.NotebookId, card.ItemId, note));
            if (ReferenceEquals(SelectedPin, owner))
                PinNoteStatus = UiStrings.Get("UiNoteAutosaved");
        }
        catch (Exception exception)
        {
            Status = string.Format(UiStrings.Get("UiNoteSaveFailed"), UiStrings.LearningErrorDetail(exception));
            DesktopDiagnostics.Failure(Status, exception);
        }
    }

    private async Task LoadPinNoteAsync(StudyResult? item)
    {
        loadingPinNote = true;
        PinNoteReady = false;
        PinNote = "";
        PinNoteStatus = null;
        loadingPinNote = false;
        if (item is not { Entry: var card })
            return;

        try
        {
            var note = await Task.Run(() => services.Learning.LoadCardNoteAsync(card.NotebookId, card.ItemId));
            if (!active || !ReferenceEquals(SelectedPin, item))
                return;
            loadingPinNote = true;
            PinNote = note?.Note ?? "";
            loadingPinNote = false;
            PinNoteReady = note?.IsPinned == true;
        }
        catch (Exception exception)
        {
            loadingPinNote = false;
            if (active && ReferenceEquals(SelectedPin, item))
                Status = UiStrings.Get("UiStudyFailed");
            DesktopDiagnostics.Failure("Could not load the pin note.", exception);
        }
    }
}

/// <summary>One row of the personal collection list.</summary>
public sealed partial class PinRow(StudyResult result) : ObservableObject
{
    /// <summary>The pinned card.</summary>
    public StudyResult Result { get; } = result;

    /// <summary>Whether the card appears in scheduled review.</summary>
    [ObservableProperty]
    public partial bool IsReviewScheduled { get; set; }

    // List items use this as their accessible name.
    /// <inheritdoc />
    public override string ToString() => string.IsNullOrWhiteSpace(Result.Entry.Explanation)
        ? Result.Entry.Text : $"{Result.Entry.Text} · {Result.Entry.Explanation}";

    /// <summary>Localized type of the card.</summary>
    public string Kind => Result.Kind;

    /// <summary>CEFR level, or the unrated label.</summary>
    public string Level => NotebookViewModel.SavedCardLevel(Result.Entry.Card?.Level) ?? UiStrings.Get("UiUnratedLevel");

    /// <summary>· and the part of speech, or nothing.</summary>
    public string? PartOfSpeech => NootBook.Desktop.Views.CardDocument.PartOfSpeechLabel(Result.Entry.Card?.Vocabulary?.PartOfSpeech)
        is { } label ? "· " + label : null;

    /// <summary>Dictionary form, only when it differs from the original text.</summary>
    public string? DictionaryForm => Result.Entry.Card is { } card ? NootBook.Desktop.Views.CardDocument.DistinctDictionaryForm(card) : null;

    /// <summary>Current text of the source lines, or the source name when the lines no longer match.</summary>
    public string SourceText => Result.Entry.SourceText is { Length: > 0 } text ? text : Result.SourceLabel;

    /// <summary>Time span of the source lines and their translation.</summary>
    public string? SourceMeta
    {
        get
        {
            var entry = Result.Entry;
            if (entry.SourceText is not { Length: > 0 } || entry.StartMs is not { } start)
                return null;
            var time = NootBook.Desktop.Views.PinCardPreview.FormatTime(TimeSpan.FromMilliseconds(start));
            if (entry.EndMs is { } end && end > start && entry.Card?.SourceIds.Count > 1)
                time += " – " + NootBook.Desktop.Views.PinCardPreview.FormatTime(TimeSpan.FromMilliseconds(end));
            return string.IsNullOrWhiteSpace(entry.SourceTranslation) ? time : time + " · " + entry.SourceTranslation;
        }
    }
}
