using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NootBook.Application.Analysis;
using NootBook.Application.Media;
using NootBook.Application.Notebooks.BuildNotebook;
using NootBook.Application.Persistence;
using NootBook.Desktop.Services;
using NootBook.Domain.Dialogues;
using NootBook.Domain.Notebooks;
using NootBook.Package.Sqlite;

namespace NootBook.Desktop.ViewModels;

/// <summary>Notebook editor: dialogue list, review filter, line editor, audio preview and resumable rebuild.</summary>
public partial class NotebookViewModel : ViewModelBase, ISpeechPlaybackModel
{
    internal const int PinCardsTabIndex = 0;
    internal const int SubtitlesTabIndex = 1;
    internal const int AiSuggestionsTabIndex = 2;

    private readonly INotebookRepository repository;
    private readonly IWorkStore workStore;
    private readonly IAudioPlayer audioPlayer;
    private readonly Func<BuildNotebookHandler> createHandler;
    private readonly TimeSpan alignmentWindow;
    private Notebook notebook;
    private List<DialogueItemViewModel> all = [];
    private CancellationTokenSource? cancellation;

    /// <summary>Creates the editor for a committed notebook.</summary>
    public NotebookViewModel(
        string directory,
        Notebook notebook,
        INotebookRepository repository,
        IWorkStore workStore,
        IAudioPlayer audioPlayer,
        Func<BuildNotebookHandler> createHandler,
        AnalysisRunViewModel? analysis = null,
        SqliteLearningStore? learning = null,
        ITtsService? speech = null)
    {
        Directory = directory;
        this.repository = repository;
        this.workStore = workStore;
        this.audioPlayer = audioPlayer;
        this.createHandler = createHandler;
        this.notebook = notebook;
        Analysis = analysis;
        if (Analysis is not null)
        {
            Analysis.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(AnalysisRunViewModel.UsesProvider))
                {
                    RebuildCommand.NotifyCanExecuteChanged();
                    OnPropertyChanged(nameof(CanRebuild));
                }
            };
        }
        this.learning = learning;
        this.speech = speech;
        var preferences = DesktopPreferences.Load();
        SpeechSpeed = preferences.SpeechSpeed;
        alignmentWindow = TimeSpan.FromSeconds(preferences.AlignmentWindowSeconds);
        Expressions = new ExpressionManagerViewModel(directory, workStore, CommitExpressionAsync, NavigateToExpressionSource);
        Load(notebook);
    }

    /// <summary>Work directory.</summary>
    public string Directory { get; }

    /// <summary>Snapshot of the committed teaching content.</summary>
    public Notebook Snapshot => notebook;

    /// <summary>Per-run remote analysis disclosure; never part of the persisted Notebook.</summary>
    public AnalysisRunViewModel? Analysis { get; }

    /// <summary>Notebook-scoped human expressions and local AI drafts.</summary>
    public ExpressionManagerViewModel Expressions { get; }

    /// <summary>Whether there is a subtitle timeline for shadowing.</summary>
    public bool HasDialogues => notebook.Dialogues.Count > 0;

    /// <summary>Whether generated suggestions are available, regardless of the current filter.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowOrganizerSuggestions))]
    public partial bool HasAiSuggestions { get; private set; }

    /// <summary>Whether this notebook has subtitles and a local job for generating suggestions.</summary>
    public bool ShowsAiGeneration => HasDialogues && HasBuildSource;

    /// <summary>Selected notebook tab.</summary>
    [ObservableProperty]
    public partial int SelectedTab { get; set; }

    /// <summary>Curated cards whose source subtitles still match.</summary>
    public ObservableCollection<LearningCardItemViewModel> LearningCards { get; } = [];

    /// <summary>Filter options for estimated card difficulty.</summary>
    public IReadOnlyList<string> CardLevels { get; } = [UiStrings.Get("UiAnyLevel"), ..LearningCard.CefrLevels, UiStrings.Get("UiUnratedLevel")];

    /// <summary>The active CEFR filter.</summary>
    [ObservableProperty]
    public partial string CardLevelFilter { get; set; } = UiStrings.Get("UiAnyLevel");

    /// <summary>Cards shown under the active filter.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoCardsForSelectedLevel))]
    public partial IReadOnlyList<LearningCardItemViewModel> VisibleLearningCards { get; private set; } = [];

    /// <summary>Whether cards exist but none match the current level.</summary>
    public bool HasNoCardsForSelectedLevel => LearningCards.Count > 0 && VisibleLearningCards.Count == 0;

    /// <summary>Filtered and total learning card counts.</summary>
    [ObservableProperty]
    public partial string LearningCardCount { get; private set; } = "";

    /// <summary>Card selected for reading, playback or source navigation.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PlayLearningCardCommand))]
    [NotifyCanExecuteChangedFor(nameof(GoToLearningCardSourceCommand))]
    public partial LearningCardItemViewModel? SelectedLearningCard { get; set; }

    /// <summary>Explains an empty card list or source changes that require an update.</summary>
    [ObservableProperty]
    public partial string? LearningCardsHint { get; set; }

    /// <summary>Dialogues after filtering.</summary>
    public ObservableCollection<DialogueItemViewModel> VisibleDialogues { get; } = [];

    /// <summary>Notebook title.</summary>
    [ObservableProperty]
    public partial string Title { get; set; } = "";

    /// <summary>Language pair and counts.</summary>
    [ObservableProperty]
    public partial string Summary { get; set; } = "";

    /// <summary>Number of lines waiting for review.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPendingReview), nameof(PendingReviewLabel), nameof(PendingReviewFilterLabel))]
    public partial int PendingReviewCount { get; private set; }

    /// <summary>Whether any line waits for review.</summary>
    public bool HasPendingReview => PendingReviewCount > 0;

    /// <summary>Highlighted header text such as 「3 句待審閱」.</summary>
    public string PendingReviewLabel => string.Format(UiStrings.Get("UiNotebookPendingReview"), PendingReviewCount);

    /// <summary>Label of the 「待審閱 N」 filter toggle.</summary>
    public string PendingReviewFilterLabel => string.Format(UiStrings.Get("UiSubtitlePendingToggle"), PendingReviewCount);

    /// <summary>Show only lines that need review.</summary>
    [ObservableProperty]
    public partial bool OnlyNeedsReview { get; set; }

    /// <summary>Text that visible lines must contain in the original or the translation.</summary>
    [ObservableProperty]
    public partial string SubtitleSearch { get; set; } = "";

    /// <summary>Whether a search or filter hides some lines.</summary>
    public bool HasSubtitleFilter => OnlyNeedsReview || OnlyFavorites || !string.IsNullOrWhiteSpace(SubtitleSearch);

    /// <summary>Selected dialogue.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyCanExecuteChangedFor(nameof(PlayCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyAlignmentCommand))]
    [NotifyCanExecuteChangedFor(nameof(RequestSplitCommand))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmSplitCommand))]
    [NotifyCanExecuteChangedFor(nameof(RequestMergeCommand))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmMergeCommand))]
    public partial DialogueItemViewModel? Selected { get; set; }

    /// <summary>Editor: start time (<c>hh:mm:ss.fff</c>).</summary>
    [ObservableProperty]
    public partial string EditStart { get; set; } = "";

    /// <summary>Editor: end time (<c>hh:mm:ss.fff</c>).</summary>
    [ObservableProperty]
    public partial string EditEnd { get; set; } = "";

    /// <summary>Editor: original text.</summary>
    [ObservableProperty]
    public partial string EditOriginal { get; set; } = "";

    /// <summary>Editor: translation.</summary>
    [ObservableProperty]
    public partial string EditTranslation { get; set; } = "";

    /// <summary>Last status or error message.</summary>
    [ObservableProperty]
    public partial string? Message { get; set; }

    /// <summary>True while saving, deleting or rebuilding.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RebuildCommand))]
    [NotifyPropertyChangedFor(nameof(CanRebuild))]
    [NotifyCanExecuteChangedFor(nameof(AttachMediaCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelRebuildCommand))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyCanExecuteChangedFor(nameof(PlayCommand))]
    [NotifyCanExecuteChangedFor(nameof(PlayLearningCardCommand))]
    [NotifyCanExecuteChangedFor(nameof(GoToLearningCardSourceCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyAlignmentCommand))]
    [NotifyCanExecuteChangedFor(nameof(RequestSplitCommand))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmSplitCommand))]
    [NotifyCanExecuteChangedFor(nameof(RequestMergeCommand))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmMergeCommand))]
    [NotifyCanExecuteChangedFor(nameof(UndoCommand))]
    [NotifyCanExecuteChangedFor(nameof(RedoCommand))]
    public partial bool IsBusy { get; set; }

    partial void OnOnlyNeedsReviewChanged(bool value) => ApplyFilter();

    partial void OnSubtitleSearchChanged(string value) => ApplyFilter();

    partial void OnSelectedChanged(DialogueItemViewModel? value)
    {
        OnPropertyChanged(nameof(SelectedSourceTitle));
        ReadAloudCancelCommand.Execute(null);
        IsSplitVisible = false;
        IsMergeConfirmationVisible = false;
        EditStart = value is null ? "" : DialogueItemViewModel.FormatTime(value.Dialogue.Start);
        EditEnd = value is null ? "" : DialogueItemViewModel.FormatTime(value.Dialogue.End);
        EditOriginal = value?.Dialogue.OriginalText ?? "";
        EditTranslation = value?.Dialogue.Translation ?? "";
        ShowLearningNote(value?.Dialogue.Id);
        FinalExplanation = value is null ? "" : notebook.FinalExplanations.GetValueOrDefault(value.Dialogue.Id) ?? "";
        RefreshCandidates();
        MergePreview = value is null ? "" : all.ElementAtOrDefault(value.Number)?.OriginalText ?? "";
        _ = RememberSubtitlePositionAsync(value);
    }

    private bool HasSelection => Selected is not null && !IsBusy;

    private bool CanPlay => Selected?.HasAudio == true && !IsBusy;

    private bool CanPlayLearningCard => SelectedLearningCard?.Audio is not null && !IsBusy;

    private bool CanGoToLearningCardSource => SelectedLearningCard is not null && !IsBusy;

    /// <summary>Whether AI suggestions can be generated from this notebook's subtitles.</summary>
    public bool CanRebuild => !IsBusy && HasBuildSource;

    /// <summary>Whether the notebook has a resumable subtitle build.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RebuildCommand))]
    [NotifyPropertyChangedFor(nameof(CanRebuild))]
    [NotifyPropertyChangedFor(nameof(CanAddSubtitleSource))]
    [NotifyPropertyChangedFor(nameof(ShowsAiGeneration), nameof(CanAddSubtitleSource))]
    public partial bool HasBuildSource { get; set; } = true;

    private bool CanAttachMedia => !IsBusy && CanLinkLocalMedia;

    /// <summary>Whether the notebook has a single media timeline that can be linked to local media.</summary>
    public bool CanLinkLocalMedia => notebook.Sources.Count <= 1;

    /// <summary>The source title of the selected subtitle in a themed notebook.</summary>
    public string? SelectedSourceTitle => Selected is { } item
        ? notebook.Sources.FirstOrDefault(source => source.DialogueOrigins.ContainsKey(item.Dialogue.Id))?.Title : null;

    private bool CanCancelRebuild => IsBusy && cancellation is not null;

    /// <summary>
    /// Deletes the selected line right away (no confirmation) and offers 復原 in a toast. The undo only runs while the
    /// deletion is still the latest edit of this notebook; <paramref name="canUndo"/> lets the view refuse it after the page
    /// was left.
    /// </summary>
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task DeleteAsync(Func<bool>? canUndo)
    {
        if (!HasSelection || Selected is not { } item)
        {
            return;
        }

        IsSplitVisible = false;
        IsMergeConfirmationVisible = false;
        var message = string.Format(UiStrings.Get("UiEditLineDeleted"), item.Number);
        if (!await CommitEditAsync(n => n.RemoveDialogue(item.Dialogue.Id), message, UiStrings.Get("UiEditDeleteLineFailed")))
        {
            return;
        }

        var deleted = notebook;
        ToastService.ShowUndo(message, async () =>
        {
            if (ReferenceEquals(notebook, deleted) && canUndo?.Invoke() != false && UndoCommand.CanExecute(null))
                await UndoCommand.ExecuteAsync(null);
            else
                Message = UiStrings.Get("UiEditDeleteUndoUnavailable");
        });
    }

    /// <summary>Saves the editor as a reviewed edit; stale analysis/audio is dropped by the domain rule.</summary>
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task SaveAsync()
    {
        if (Selected is not { } item)
        {
            return;
        }

        try
        {
            var edited = item.Dialogue.Edit(ParseTime(EditStart), ParseTime(EditEnd), EditOriginal, EditTranslation);
            var message = edited.Audio is null && item.HasAudio
                ? UiStrings.Get("UiEditAudioRefreshRequired")
                : UiStrings.Get("UiEditLineConfirmed");
            await CommitEditAsync(n => n.UpdateDialogue(edited), message, UiStrings.Get("UiEditSaveLineFailed"));
        }
        catch (Exception exception) when (exception is FormatException or InvalidDataException or IOException or KeyNotFoundException)
        {
            Message = string.Format(UiStrings.Get("UiNotebookSaveFailed"), UiStrings.ErrorDetail(exception));
        }
    }

    [RelayCommand(CanExecute = nameof(CanPlay))]
    private void Play() => PlayAudio(Selected?.Dialogue.Audio);

    [RelayCommand(CanExecute = nameof(CanPlayLearningCard))]
    private void PlayLearningCard() => PlayAudio(SelectedLearningCard?.Audio);

    [RelayCommand(CanExecute = nameof(CanGoToLearningCardSource))]
    private void GoToLearningCardSource()
    {
        if (SelectedLearningCard is { } item)
        {
            NavigateToExpressionSource(item.SourceId);
        }
    }

    private void PlayAudio(AudioClip? audio)
    {
        ReadAloudCancelCommand.Execute(null);
        if (audio is not null)
        {
            try
            {
                audioPlayer.Play(Path.Combine(Directory, audio.Path));
            }
            catch (FileNotFoundException exception)
            {
                Message = string.Format(UiStrings.Get("UiAudioPlayFailed"), UiStrings.ErrorDetail(exception));
            }
        }
    }

    [RelayCommand(CanExecute = nameof(CanAttachMedia))]
    private Task AttachMediaAsync(string? path) => AttachMediaWithPaddingAsync(path, null);

    internal async Task<int> AudioPaddingForNotebookAsync() =>
        (await workStore.LoadAsync(Directory))?.Request?.PaddingMs ?? DesktopPreferences.Load().AudioPaddingMs;

    internal async Task AttachMediaWithPaddingAsync(string? path, int? paddingMs)
    {
        if (string.IsNullOrWhiteSpace(path) || !CanAttachMedia)
        {
            return;
        }

        if (HasUnsavedChanges() || Expressions.HasUnsavedChanges || Expressions.IsBusy)
        {
            Message = UiStrings.Get("UiAudioSaveFirst");
            return;
        }

        cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        IsBusy = true;
        IsBatchExpanded = false;
        var uiContext = SynchronizationContext.Current as AvaloniaSynchronizationContext;
        Message = UiStrings.Get("UiAudioReadingMedia");
        try
        {
            audioPlayer.Stop();
            var handler = createHandler();
            var (updated, summary) = await Task.Run(() => handler.AttachMediaAsync(Directory, path, notebook.Revision,
                line =>
                {
                    DesktopDiagnostics.Progress(line);
                    if (uiContext is null)
                    {
                        Message = line;
                    }
                    else
                    {
                        uiContext.Send(_ => Message = line, null);
                    }
                }, token, paddingMs), token);
            Load(updated);
            undo.Clear();
            redo.Clear();
            NotifyHistoryCommands();
            await LoadSubtitleSourcesAsync();
            Message = string.Format(UiStrings.Get("UiAudioExtractionReady"), summary.AudioClips, summary.CachedAudioClips);
        }
        catch (OperationCanceledException)
        {
            Message = UiStrings.Get("UiAudioExtractionCancelled");
        }
        catch (Exception exception)
        {
            Message = string.Format(UiStrings.Get("UiAttachAudioFailed"), UiStrings.ErrorDetail(exception));
            DesktopDiagnostics.Failure(Message, exception);
        }
        finally
        {
            IsBusy = false;
            cancellation.Dispose();
            cancellation = null;
        }
    }

    /// <summary>Generates or resumes AI suggestions from this notebook’s subtitles.</summary>
    [RelayCommand(CanExecute = nameof(CanRebuild))]
    private Task RebuildAsync() => GenerateSuggestionsAsync();

    internal async Task RenameAsync(string title)
    {
        if (notebook.Title == title)
            return;
        if (IsBusy)
            throw new UiException("UiNotebookBusy");

        IsBusy = true;
        try
        {
            notebook = await Task.Run(() => repository.EditAsync(Directory, notebook.Revision, current => current with { Title = title }));
            Title = notebook.Title;
        }
        finally
        {
            IsBusy = false;
        }
    }

    internal Task GenerateSelectedSuggestionsAsync(IReadOnlyList<DialogueItemViewModel> selected)
    {
        if (selected.Count == 0)
        {
            Message = UiStrings.Get("UiAnalysisSelectLines");
            return Task.CompletedTask;
        }

        var positions = selected.Select(item => item.Number).Distinct().Order().ToArray();
        if (positions[^1] - positions[0] + 1 != positions.Length)
        {
            Message = UiStrings.Get("UiAnalysisContiguousLines");
            return Task.CompletedTask;
        }

        return GenerateSuggestionsAsync(positions[0], positions[^1]);
    }

    internal Func<BuildNotebookRequest, CancellationToken, Task<ConfirmedAnalysis?>>? ConfirmAnalysis { get; set; }

    private async Task GenerateSuggestionsAsync(int? from = null, int? to = null)
    {
        if (!CanRebuild)
            return;

        var kinds = string.Join(",", new[] { SuggestWords ? "word" : null, SuggestPhrases ? "phrase" : null,
            SuggestSentences ? "sentence" : null }.OfType<string>());
        if (kinds.Length == 0 && ConfirmAnalysis is null)
        {
            Message = UiStrings.Get("UiAnalysisSelectType");
            return;
        }

        if (Expressions.IsBusy || Expressions.HasUnsavedChanges)
        {
            Message = UiStrings.Get("UiAnalysisSaveExpressions");
            return;
        }

        if (HasUnsavedChanges())
        {
            Message = UiStrings.Get("UiAnalysisSaveDialogue");
            return;
        }

        IsSplitVisible = false;
        IsMergeConfirmationVisible = false;
        cancellation = new CancellationTokenSource();
        IsBusy = true;
        var draftsRefreshed = false;
        var uiContext = SynchronizationContext.Current as AvaloniaSynchronizationContext;
        skippedSentences = 0;
        CurrentBatchLabel = null;
        IsBatchExpanded = true;
        Message = UiStrings.Get("UiAnalysisPreparing");
        try
        {
            var state = await workStore.LoadAsync(Directory) ?? throw new UiException("UiAnalysisNoJob");
            var token = cancellation.Token;
            var request = state.Request with
            {
                WorkDirectory = Directory, From = from, To = to, Title = notebook.Title,
                Source = state.Request.Source with { Language = notebook.SourceLanguage },
                ExplanationLanguage = notebook.TargetLanguage, MediaKind = notebook.Kind,
                MediaDetails = notebook.MediaDetails,
                CardKinds = kinds == "word,phrase,sentence" ? null : kinds,
            };
            if (Analysis is not null)
            {
                request = request with
                {
                    BatchSize = Analysis.Options.BatchSize ?? AnalysisRunViewModel.RemoteBatchSize,
                    MaxPromptTokens = Analysis.Options.MaxPromptTokens,
                };
            }

            BuildNotebookHandler? handler;
            if (ConfirmAnalysis is { } confirm)
            {
                var selection = await confirm(request, token);
                token.ThrowIfCancellationRequested();
                if (selection is null)
                {
                    Message = UiStrings.Get("UiAnalysisNotStarted");
                    return;
                }
                handler = selection.Handler;
                request = selection.Request;
                var selectedKinds = request.CardKinds?.Split(',');
                SuggestWords = selectedKinds is null || selectedKinds.Contains("word");
                SuggestPhrases = selectedKinds is null || selectedKinds.Contains("phrase");
                SuggestSentences = selectedKinds is null || selectedKinds.Contains("sentence");
            }
            else
            {
                handler = Analysis is null ? createHandler() : await Analysis.CreateHandlerAsync(token);
                if (Analysis is not null)
                    request = request with { BatchSize = Analysis.Options.BatchSize ?? AnalysisRunViewModel.RemoteBatchSize, MaxPromptTokens = Analysis.Options.MaxPromptTokens };
            }
            if (handler is null)
            {
                Message = UiStrings.Get("UiSuggestionsNeedProvider");
                return;
            }

            var (rebuilt, summary) = await Task.Run(
                () => handler.HandleAsync(request, line =>
                {
                    DesktopDiagnostics.Progress(line);
                    if (!line.StartsWith("Analysis ", StringComparison.Ordinal))
                    {
                        OnUi(() => Message = line);
                    }
                }, token, batch => OnUi(() => ApplyBatchProgress(batch))), token);
            Load(rebuilt);
            undo.Clear();
            redo.Clear();
            NotifyHistoryCommands();
            await LoadSubtitleSourcesAsync();
            draftsRefreshed = true;
            IsBatchExpanded = false;
            Message = string.Format(UiStrings.Get("UiAnalysisComplete"), LearningCards.Count, summary.AnalysisBatches,
                summary.CachedAnalysisBatches, summary.AudioClips, summary.CachedAudioClips);
            if (skippedSentences > 0)
            {
                Message += " " + string.Format(UiStrings.Get("UiBatchSkippedSentences"), skippedSentences);
            }
        }
        catch (OperationCanceledException)
        {
            Message = UiStrings.Get("UiAnalysisCancelled");
        }
        catch (Exception exception)
        {
            Message = string.Format(UiStrings.Get("UiAnalysisError"), UiStrings.ErrorDetail(exception));
            DesktopDiagnostics.Failure(Message, exception);
        }
        finally
        {
            if (!draftsRefreshed)
            {
                await Expressions.RefreshAsync();
            }
            IsBusy = false;
            cancellation.Dispose();
            cancellation = null;
        }

        void OnUi(Action update)
        {
            if (uiContext is null)
            {
                update();
            }
            else
            {
                uiContext.Send(_ => update(), null);
            }
        }
    }

    [RelayCommand(CanExecute = nameof(CanCancelRebuild))]
    private void CancelRebuild() => cancellation?.Cancel();

    private void Load(Notebook notebook)
    {
        this.notebook = notebook;
        var selectedCard = SelectedSavedCard?.Id;
        SavedCards = GetSavedCards(notebook);
        savedSuggestionKeys = SavedCards.SelectMany(SuggestionKeys).ToHashSet();
        ApplySavedCardFilters(selectedCard);
        OnPropertyChanged(nameof(CanAddSubtitleSource));
        OnPropertyChanged(nameof(CanLinkLocalMedia));
        if (!HasDialogues && SelectedTab == SubtitlesTabIndex)
            SelectedTab = PinCardsTabIndex;
        OnPropertyChanged(nameof(HasDialogues));
        OnPropertyChanged(nameof(CanImportTranslationFile));
        OnPropertyChanged(nameof(HasTranslation));
        OnPropertyChanged(nameof(GroupLabel));
        OnPropertyChanged(nameof(GroupPositionLabel));
        OnPropertyChanged(nameof(ResumeStudyLabel));
        OnPropertyChanged(nameof(ShowsAiGeneration));
        OnPropertyChanged(nameof(SelectedSourceTitle));
        AttachMediaCommand.NotifyCanExecuteChanged();
        Title = notebook.Title;
        all = notebook.Dialogues.Select((d, i) => new DialogueItemViewModel(d, i + 1)).ToList();
        ApplyFilter();
        LoadLearningCards(notebook);
        UpdateSummary(notebook);
        Expressions.SetNotebook(notebook);
    }

    private static PinCard[] GetSavedCards(Notebook notebook) =>
        notebook.PinCards.Concat(notebook.Expressions.Where(entry => !notebook.PinCards.Any(card => card.Id == entry.Id))
            .Select(entry => new PinCard(entry.Id, entry.Quote)
            {
                DictionaryForm = entry.DictionaryForm,
                Meaning = entry.Meaning,
                SourceIds = [entry.DialogueId],
                SourceFingerprint = notebook.Dialogues.FirstOrDefault(d => d.Id == entry.DialogueId && d.OriginalText == entry.SourceText) is { } source
                    ? LearningCardSources.Fingerprint([source]) : null,
            })).ToArray();

    private void LoadLearningCards(Notebook notebook)
    {
        var previous = SelectedLearningCard;
        LearningCards.Clear();
        var hasStaleCards = false;
        var dismissed = notebook.DismissedExpressions.ToHashSet();
        for (var index = 0; index < notebook.Dialogues.Count; index++)
        {
            var dialogue = notebook.Dialogues[index];
            foreach (var card in dialogue.Analysis?.Cards ?? [])
            {
                if (dismissed.Contains(new(dialogue.Id, card.Quote)))
                {
                    continue;
                }

                if (LearningCardSources.Resolve(notebook.Dialogues, index, card) is { } sources)
                {
                    LearningCards.Add(CreateSuggestion(card, sources));
                }
                else
                {
                    hasStaleCards = true;
                }
            }
        }

        ApplyLearningCardFilter(previous);
        LearningCardsHint = hasStaleCards ? UiStrings.Get("UiSuggestionsStale") : null;
        if (LearningCards.Count == 0 && LearningCardsHint is null)
        {
            LearningCardsHint = notebook.Dialogues.Any(d => d.Analysis?.Cards is not null)
                ? UiStrings.Get("UiSuggestionsNoResults")
                : Analysis?.UsesProvider == false ? null : UiStrings.Get("UiSuggestionsNotGenerated");
        }
    }

    partial void OnCardLevelFilterChanged(string value) => ApplyLearningCardFilter(SelectedLearningCard);

    [RelayCommand]
    private void ResetCardLevelFilter() => CardLevelFilter = CardLevels[0];

    private void ApplyLearningCardFilter(LearningCardItemViewModel? previous)
    {
        VisibleLearningCards = string.IsNullOrEmpty(CardLevelFilter) || CardLevelFilter == CardLevels[0]
            ? LearningCards.ToArray()
            : LearningCards.Where(item => item.LevelLabel == CardLevelFilter).ToArray();
        SelectedLearningCard = VisibleLearningCards.FirstOrDefault(item => previous is not null &&
            item.SourceId == previous.SourceId && item.Card.Kind == previous.Card.Kind && item.Card.Quote == previous.Card.Quote)
            ?? VisibleLearningCards.FirstOrDefault();
        if (LearningCards.Count == 0 && SelectedTab == AiSuggestionsTabIndex)
            SelectedTab = PinCardsTabIndex;
        HasAiSuggestions = LearningCards.Count > 0;
        LearningCardCount = string.Format(UiStrings.Get("UiSuggestionCount"), VisibleLearningCards.Count, LearningCards.Count);
    }

    private Task<bool> CommitExpressionAsync(Func<Notebook, Notebook> edit)
    {
        if (HasUnsavedChanges())
        {
            Message = UiStrings.Get("UiExpressionSaveDialogueFirst");
            return Task.FromResult(false);
        }

        return CommitEditAsync(edit, UiStrings.Get("UiEditExpressionSaved"), UiStrings.Get("UiEditExpressionFailed"), expressionEdit: true);
    }

    private void NavigateToExpressionSource(Guid id)
    {
        if (HasUnsavedChanges())
        {
            Message = UiStrings.Get("UiGoSourceSaveDialogue");
            return;
        }

        OnlyNeedsReview = false;
        OnlyFavorites = false;
        Selected = all.FirstOrDefault(d => d.Dialogue.Id == id);
        SelectedTab = SubtitlesTabIndex;
    }

    private void ApplyFilter()
    {
        var selectedId = Selected?.Dialogue.Id;
        VisibleDialogues.Clear();
        var search = SubtitleSearch.Trim();
        foreach (var item in all.Where(d => (!OnlyNeedsReview || d.RequiresReview) &&
            (!OnlyFavorites || notes.GetValueOrDefault(d.Dialogue.Id)?.IsPinned == true) &&
            (search.Length == 0 || d.Dialogue.OriginalText.Contains(search, StringComparison.CurrentCultureIgnoreCase) ||
             d.Dialogue.Translation?.Contains(search, StringComparison.CurrentCultureIgnoreCase) == true)))
        {
            VisibleDialogues.Add(item);
        }

        Selected = VisibleDialogues.FirstOrDefault(d => d.Dialogue.Id == selectedId);
        OnPropertyChanged(nameof(HasSubtitleFilter));
    }

    private void UpdateSummary(Notebook? notebook = null)
    {
        notebook ??= this.notebook;
        var languages = $"{notebook.SourceLanguage} → {notebook.TargetLanguage}";
        Summary = string.Format(UiStrings.Get("UiNotebookSummary"), languages, all.Count, all.Count(d => d.HasAudio));
        PendingReviewCount = all.Count(d => d.RequiresReview);
    }

    private static TimeSpan ParseTime(string value) =>
        TimeSpan.TryParseExact(value.Trim(), [@"hh\:mm\:ss\.fff", @"h\:mm\:ss\.fff", @"mm\:ss\.fff"], CultureInfo.InvariantCulture, out var time)
            ? time
            : throw new FormatException($"Enter a time in hh:mm:ss.fff format. Received: {value}.");
}
