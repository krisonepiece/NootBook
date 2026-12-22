using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NootBook.Application.Media;
using NootBook.Desktop.Services;
using NootBook.Package.Sqlite;

namespace NootBook.Desktop.ViewModels;

public partial class NotebookViewModel
{
    private readonly SqliteLearningStore? learning;
    private readonly ITtsService? speech;
    private Dictionary<Guid, LearningNote> notes = [];

    /// <summary>Whether personal learning tools are available.</summary>
    public bool HasLearningStore => learning is not null;

    internal SqliteLearningStore? LearningStore => learning;

    /// <summary>Personal favorite state for the selected dialogue.</summary>
    [ObservableProperty]
    public partial bool Favorite { get; set; }

    /// <summary>Personal note for the selected dialogue.</summary>
    [ObservableProperty]
    public partial string PersonalNote { get; set; } = "";

    /// <summary>Human-approved explanation for the selected dialogue.</summary>
    [ObservableProperty]
    public partial string FinalExplanation { get; set; } = "";

    [RelayCommand]
    private Task SaveFinalExplanationAsync()
    {
        if (!HasSelection || Selected is not { } selected)
            return Task.CompletedTask;

        var id = selected.Dialogue.Id;
        var explanation = FinalExplanation?.Trim() ?? "";
        return CommitEditAsync(current =>
        {
            var approved = new Dictionary<Guid, string>(current.FinalExplanations);
            if (explanation.Length == 0)
                approved.Remove(id);
            else
                approved[id] = explanation;
            return current with { FinalExplanations = approved };
        }, UiStrings.Get("UiExplanationSaved"), UiStrings.Get("UiEditExplanationFailed"));
    }

    internal Task ConfirmDialoguesAsync(IReadOnlyCollection<Guid> ids)
    {
        if (ids.Count == 0 || IsBusy)
            return Task.CompletedTask;
        if (HasUnsavedChanges())
        {
            Message = UiStrings.Get("UiVerifySaveFirst");
            return Task.CompletedTask;
        }

        var selected = ids.ToHashSet();
        return CommitEditAsync(current => current with
        {
            Dialogues = current.Dialogues.Select(dialogue => selected.Contains(dialogue.Id)
                ? dialogue with { AlignmentStatus = NootBook.Domain.Dialogues.AlignmentStatus.Reviewed }
                : dialogue).ToArray(),
        }, string.Format(UiStrings.Get("UiDialoguesVerified"), selected.Count), UiStrings.Get("UiEditVerifyLinesFailed"));
    }

    /// <summary>Shows only favorited dialogues.</summary>
    [ObservableProperty]
    public partial bool OnlyFavorites { get; set; }

    /// <summary>Speed of synthesized speech.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(IncreaseSpeechSpeedCommand))]
    [NotifyCanExecuteChangedFor(nameof(DecreaseSpeechSpeedCommand))]
    public partial double SpeechSpeed { get; set; } = 1;

    private bool CanIncreaseSpeechSpeed => SpeechSpeed < 2;
    private bool CanDecreaseSpeechSpeed => SpeechSpeed > 0.5;

    [RelayCommand(CanExecute = nameof(CanIncreaseSpeechSpeed))]
    private void IncreaseSpeechSpeed() => SpeechSpeed = Math.Min(2, Math.Round(SpeechSpeed + 0.1, 1));

    [RelayCommand(CanExecute = nameof(CanDecreaseSpeechSpeed))]
    private void DecreaseSpeechSpeed() => SpeechSpeed = Math.Max(0.5, Math.Round(SpeechSpeed - 0.1, 1));

    partial void OnSelectedLearningCardChanged(LearningCardItemViewModel? value) => ReadAloudCancelCommand.Execute(null);

    internal void CancelSpeech() => ReadAloudCancelCommand.Execute(null);

    internal void StopAudioPlayback()
    {
        CancelSpeech();
        audioPlayer.Stop();
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task ReadAloudAsync(string? text, CancellationToken token)
    {
        if (speech is null)
        {
            Message = UiStrings.Get("UiSpeechSelectModelFirst");
            return;
        }
        if (string.IsNullOrWhiteSpace(text))
            return;

        try
        {
            audioPlayer.Stop();
            Message = UiStrings.Get("UiSpeechSynthesizingLocal");
            var path = await Task.Run(() => speech.SynthesizeAsync(text, notebook.SourceLanguage, SpeechSpeed, token), token);
            token.ThrowIfCancellationRequested();
            audioPlayer.Play(path);
            Message = UiStrings.Get("UiSpeechPlayingSynthesized");
        }
        catch (OperationCanceledException)
        {
            Message = UiStrings.Get("UiSpeechSynthesisCancelled");
        }
        catch (Exception exception)
        {
            Message = string.Format(UiStrings.Get("UiReadAloudFailed"), UiStrings.ErrorDetail(exception));
            DesktopDiagnostics.Failure(Message, exception);
        }
    }

    partial void OnOnlyFavoritesChanged(bool value) => ApplyFilter();

    internal async Task LoadLearningAsync()
    {
        if (learning is null)
            return;

        try
        {
            notes = new(await Task.Run(() => learning.LoadAsync(notebook.NotebookId)));
            ShowLearningNote(Selected?.Dialogue.Id);
        }
        catch (Exception exception)
        {
            Message = string.Format(UiStrings.Get("UiLearningRecordLoadFailed"), UiStrings.LearningErrorDetail(exception));
        }
    }

    private void ShowLearningNote(Guid? id)
    {
        var note = id is { } dialogueId ? notes.GetValueOrDefault(dialogueId) : null;
        Favorite = note?.IsPinned ?? false;
        PersonalNote = note?.Note ?? "";
    }

    [RelayCommand]
    private async Task SaveLearningAsync()
    {
        if (learning is null || Selected is not { } selected)
            return;

        var id = selected.Dialogue.Id;
        var note = new LearningNote(Favorite, PersonalNote ?? "");
        try
        {
            await Task.Run(() => learning.SaveAsync(notebook.NotebookId, id, note));
            notes[id] = note;
            if (OnlyFavorites)
                ApplyFilter();
            Message = UiStrings.Get("UiLearningRecordSaved");
        }
        catch (Exception exception)
        {
            Message = string.Format(UiStrings.Get("UiLearningRecordSaveFailed"), UiStrings.LearningErrorDetail(exception));
        }
    }
}
