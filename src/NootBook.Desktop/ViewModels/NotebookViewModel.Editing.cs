using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NootBook.Application.Persistence;
using NootBook.Application.Subtitles;
using NootBook.Domain.Media;
using NootBook.Domain.Notebooks;
using NootBook.Desktop.Services;

namespace NootBook.Desktop.ViewModels;

public partial class NotebookViewModel
{
    private const int HistoryLimit = 20;
    private readonly List<Notebook> undo = [];
    private readonly List<Notebook> redo = [];
    private SubtitleSources? subtitleSources;

    /// <summary>Source-language cues near the selected dialogue, for comparison.</summary>
    public ObservableCollection<SubtitleCueItemViewModel> NearbySources { get; } = [];

    /// <summary>Nearby translation cues; checked cues are used by manual alignment.</summary>
    public ObservableCollection<SubtitleCueItemViewModel> TranslationCandidates { get; } = [];

    /// <summary>Status of the local subtitle source file.</summary>
    [ObservableProperty]
    public partial string AlignmentMessage { get; set; } = UiStrings.Get("UiAlignmentNotLoaded");

    /// <summary>Whether the explicit split form is open.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmSplitCommand))]
    public partial bool IsSplitVisible { get; set; }

    /// <summary>Explicit split time; never estimated from the text length.</summary>
    [ObservableProperty]
    public partial string SplitTime { get; set; } = "";

    /// <summary>Original text of the first new line.</summary>
    [ObservableProperty]
    public partial string SplitFirstText { get; set; } = "";

    /// <summary>Original text of the second new line.</summary>
    [ObservableProperty]
    public partial string SplitSecondText { get; set; } = "";

    /// <summary>Manually allocated translation for the first new line.</summary>
    [ObservableProperty]
    public partial string SplitFirstTranslation { get; set; } = "";

    /// <summary>Manually allocated translation for the second new line.</summary>
    [ObservableProperty]
    public partial string SplitSecondTranslation { get; set; } = "";

    /// <summary>Whether the user is confirming a merge with the actual next notebook line.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmMergeCommand))]
    public partial bool IsMergeConfirmationVisible { get; set; }

    /// <summary>Text of the actual next line, including when hidden by the review filter.</summary>
    [ObservableProperty]
    public partial string MergePreview { get; set; } = "";

    private bool CanSplit => HasSelection && IsSplitVisible;

    private bool CanMerge => HasSelection && Selected is { } item && item.Number < all.Count;

    private bool CanConfirmMerge => CanMerge && IsMergeConfirmationVisible;

    private bool CanUndo => !IsBusy && undo.Count > 0;

    private bool CanRedo => !IsBusy && redo.Count > 0;

    internal async Task<string?> FindBuildVideoAsync(CancellationToken token) =>
        (await workStore.LoadAsync(Directory, token))?.Request?.MediaPath;

    internal Task RelinkBuildVideoAsync(string previousPath, string newPath) =>
        createHandler().RelinkMediaPathAsync(Directory, previousPath, newPath);

    internal NewNotebookViewModel CreatePlayerSubtitleImport(string? videoPath, string? videoHash) =>
        new(createHandler, async path =>
        {
            var updated = await repository.LoadAsync(path)
                ?? throw new FileNotFoundException("The imported notebook could not be read.");
            Load(updated);
            await LoadSubtitleSourcesAsync();
        }, existingDirectory: Directory, sourceLanguage: Snapshot.SourceLanguage, targetLanguage: Snapshot.TargetLanguage)
        {
            Title = Title,
            Kind = Snapshot.Kind,
            MediaDetails = Snapshot.MediaDetails,
            VideoPath = videoPath,
            ExpectedVideoHash = videoHash,
            ExpectedEmptyNotebook = (Snapshot.NotebookId, Snapshot.Revision),
        };

    /// <summary>Loads local parsed subtitle tracks; missing/invalid files disable candidates with an explicit explanation.</summary>
    public async Task LoadSubtitleSourcesAsync()
    {
        HasBuildSource = File.Exists(Path.Combine(Directory, WorkDirectoryLayout.JobsDatabase)) ||
            File.Exists(Path.Combine(Directory, WorkDirectoryLayout.JobState));
        if (!HasBuildSource)
        {
            subtitleSources = null;
            AlignmentMessage = UiStrings.Get("UiAlignmentExistingDialogueHint");
            RefreshCandidates();
            await Expressions.RefreshAsync();
            return;
        }

        try
        {
            subtitleSources = await workStore.ReadSubtitleSourcesAsync(Directory);
            AlignmentMessage = UiStrings.Get("UiAlignmentWindowHint");
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            subtitleSources = null;
            AlignmentMessage = string.Format(UiStrings.Get("UiAlignmentCandidatesFailed"), UiStrings.ErrorDetail(exception));
        }

        RefreshCandidates();
        await Expressions.RefreshAsync();
        await RestoreAnalysisAsync();
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task ApplyAlignmentAsync()
    {
        if (Selected is not { } item)
        {
            return;
        }

        if (HasUnsavedChanges())
        {
            Message = UiStrings.Get("UiAlignmentSaveFirst");
            return;
        }

        var cues = TranslationCandidates.Where(c => c.IsSelected).Select(c => c.Cue).ToArray();
        await CommitEditAsync(n => n.AlignDialogue(item.Dialogue.Id, cues),
            UiStrings.Get("UiAlignmentSaved"), UiStrings.Get("UiEditAlignFailed"));
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void RequestSplit()
    {
        if (HasUnsavedChanges())
        {
            Message = UiStrings.Get("UiSplitSaveFirst");
            return;
        }

        IsDeleteConfirmationVisible = false;
        IsMergeConfirmationVisible = false;
        SplitTime = "";
        SplitFirstText = EditOriginal;
        SplitSecondText = "";
        SplitFirstTranslation = EditTranslation;
        SplitSecondTranslation = "";
        IsSplitVisible = true;
    }

    [RelayCommand]
    private void CancelSplit() => IsSplitVisible = false;

    [RelayCommand(CanExecute = nameof(CanSplit))]
    private async Task ConfirmSplitAsync()
    {
        if (!CanSplit || Selected is not { } item)
        {
            return;
        }

        if (HasUnsavedChanges())
        {
            Message = UiStrings.Get("UiSplitSaveFirst");
            return;
        }

        try
        {
            var time = ParseTime(SplitTime);
            var first = SplitFirstText;
            var second = SplitSecondText;
            var firstTranslation = SplitFirstTranslation;
            var secondTranslation = SplitSecondTranslation;
            await CommitEditAsync(n => n.SplitDialogue(item.Dialogue.Id, time, first, second, firstTranslation, secondTranslation),
                UiStrings.Get("UiSplitCompleted"), UiStrings.Get("UiEditSplitFailed"));
        }
        catch (FormatException exception)
        {
            Message = string.Format(UiStrings.Get("UiSplitFailed"), UiStrings.ErrorDetail(exception));
        }
    }

    [RelayCommand(CanExecute = nameof(CanMerge))]
    private void RequestMerge()
    {
        if (HasUnsavedChanges())
        {
            Message = UiStrings.Get("UiMergeSaveFirst");
            return;
        }

        IsDeleteConfirmationVisible = false;
        IsSplitVisible = false;
        IsMergeConfirmationVisible = true;
    }

    [RelayCommand]
    private void CancelMerge() => IsMergeConfirmationVisible = false;

    [RelayCommand(CanExecute = nameof(CanConfirmMerge))]
    private async Task ConfirmMergeAsync()
    {
        if (HasUnsavedChanges())
        {
            Message = UiStrings.Get("UiMergeSaveFirst");
            return;
        }

        if (CanConfirmMerge && Selected is { } item)
        {
            await CommitEditAsync(n => n.MergeWithNext(item.Dialogue.Id),
                UiStrings.Get("UiMergeCompleted"), UiStrings.Get("UiEditMergeFailed"));
        }
    }

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private Task UndoAsync() => RestoreHistoryAsync(undo, redo, UiStrings.Get("UiUndoCompleted"));

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private Task RedoAsync() => RestoreHistoryAsync(redo, undo, UiStrings.Get("UiRedoCompleted"));

    internal async Task SaveMetadataAsync(long expectedRevision, string title, string sourceLanguage, string targetLanguage,
        MediaKind kind, NotebookMediaDetails? details)
    {
        if (IsBusy)
            throw new UiException("UiNotebookBusy");
        if (notebook.Revision != expectedRevision)
            throw new UiException("UiNotebookChanged");
        if (Expressions.HasUnsavedChanges || Expressions.IsBusy)
            throw new UiException("UiDialogueSaveExpressionsFirst");

        var updated = notebook.UpdateMetadata(title, sourceLanguage, targetLanguage, kind, details);
        if (updated == notebook)
            return;
        IsBusy = true;
        try
        {
            var expectedId = notebook.NotebookId;
            notebook = await Task.Run(() => repository.EditAsync(Directory, expectedRevision,
                current => current.NotebookId == expectedId
                    ? current.UpdateMetadata(title, sourceLanguage, targetLanguage, kind, details)
                    : throw new UiException("UiNotebookChanged")));
            Title = notebook.Title;
            UpdateSummary();
            Expressions.SetNotebook(notebook);
            OnPropertyChanged(nameof(GroupLabel));
            OnPropertyChanged(nameof(GroupPositionLabel));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RestoreHistoryAsync(List<Notebook> from, List<Notebook> to, string message)
    {
        if (IsBusy || from.Count == 0)
        {
            return;
        }

        if (HasUnsavedChanges() || Expressions.HasUnsavedChanges || Expressions.IsBusy)
        {
            Message = UiStrings.Get("UiHistorySaveFirst");
            return;
        }

        var before = notebook;
        var snapshot = from[^1];
        IsBusy = true;
        try
        {
            audioPlayer.Stop();
            var restored = await Task.Run(() => repository.EditAsync(Directory, before.Revision,
                _ => snapshot.UpdateMetadata(before.Title, before.SourceLanguage, before.TargetLanguage, before.Kind, before.MediaDetails)));
            from.RemoveAt(from.Count - 1);
            to.Add(before);
            await ReloadEditedNotebookAsync(restored);
            Selected ??= VisibleDialogues.FirstOrDefault();
            Message = message;
        }
        catch (Exception exception)
        {
            Message = string.Format(UiStrings.Get("UiHistoryActionFailed"), UiStrings.ErrorDetail(exception));
        }
        finally
        {
            IsBusy = false;
            NotifyHistoryCommands();
        }
    }

    private async Task<bool> CommitEditAsync(Func<Notebook, Notebook> edit, string successMessage, string errorPrefix, bool expressionEdit = false)
    {
        if (IsBusy)
        {
            return false;
        }

        if (!expressionEdit && (Expressions.HasUnsavedChanges || Expressions.IsBusy))
        {
            Message = UiStrings.Get("UiDialogueSaveExpressionsFirst");
            return false;
        }

        var before = notebook;
        var selectedId = Selected?.Dialogue.Id;
        var index = Selected is null ? 0 : VisibleDialogues.IndexOf(Selected);
        IsBusy = true;
        try
        {
            audioPlayer.Stop();
            var committed = await Task.Run(() => repository.EditAsync(Directory, before.Revision, edit));
            undo.Add(before);
            if (undo.Count > HistoryLimit)
            {
                undo.RemoveAt(0);
            }

            redo.Clear();
            await ReloadEditedNotebookAsync(committed);
            Selected = VisibleDialogues.FirstOrDefault(d => d.Dialogue.Id == selectedId)
                ?? (VisibleDialogues.Count == 0 ? null : VisibleDialogues[Math.Clamp(index, 0, VisibleDialogues.Count - 1)]);
            IsDeleteConfirmationVisible = false;
            IsSplitVisible = false;
            IsMergeConfirmationVisible = false;
            Message = successMessage;
            return true;
        }
        catch (Exception exception)
        {
            Message = string.Format(UiStrings.Get("UiEditOperationFailed"), errorPrefix, UiStrings.ErrorDetail(exception));
            return false;
        }
        finally
        {
            IsBusy = false;
            NotifyHistoryCommands();
        }
    }

    private async Task ReloadEditedNotebookAsync(Notebook updated)
    {
        var previous = SelectedLearningCard;
        Load(updated);
        if (await RestoreAnalysisAsync())
            ApplyLearningCardFilter(previous);
    }

    private void RefreshCandidates()
    {
        NearbySources.Clear();
        TranslationCandidates.Clear();
        if (Selected is not { } item)
        {
            return;
        }

        var start = item.Dialogue.Start - alignmentWindow;
        var end = item.Dialogue.End + alignmentWindow;
        var source = notebook.Sources.FirstOrDefault(itemSource => itemSource.DialogueOrigins.ContainsKey(item.Dialogue.Id));
        var original = source?.ReplacementOriginalCues ?? notebook.ReplacementOriginalCues;
        if (original.Count == 0 && notebook.Sources.Count <= 1)
            original = subtitleSources?.Original ?? [];
        foreach (var cue in original.Where(c => c.Start <= end && c.End >= start).OrderBy(c => c.Start))
        {
            NearbySources.Add(new SubtitleCueItemViewModel(cue));
        }

        var linked = item.Dialogue.TranslationCueSequences.ToHashSet();
        foreach (var cue in TranslationCuesFor(source)
            .Where(c => (c.Start <= end && c.End >= start) || linked.Contains(c.Sequence)).OrderBy(c => c.Start))
        {
            TranslationCandidates.Add(new SubtitleCueItemViewModel(cue) { IsSelected = linked.Contains(cue.Sequence) });
        }
    }

    private bool HasUnsavedChanges() => Selected is { } item &&
        (EditStart != DialogueItemViewModel.FormatTime(item.Dialogue.Start) ||
         EditEnd != DialogueItemViewModel.FormatTime(item.Dialogue.End) ||
         EditOriginal != item.Dialogue.OriginalText || EditTranslation != (item.Dialogue.Translation ?? ""));

    private void NotifyHistoryCommands()
    {
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
    }
}
