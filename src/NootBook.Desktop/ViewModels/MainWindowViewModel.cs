using System.Collections.ObjectModel;
using System.IO.Compression;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NootBook.Application.Common;
using NootBook.Application.Learning;
using NootBook.Application.Library;
using NootBook.Application.Persistence;
using NootBook.Desktop.Services;
using NootBook.Domain.Media;
using NootBook.Domain.Notebooks;
using NootBook.Package.Manifests;
using NootBook.Package.Readers;
using NootBook.Package.Sqlite;
using NootBook.Package.Writers;

namespace NootBook.Desktop.ViewModels;

/// <summary>Shell: Library on the left, the current page (new notebook or notebook editor) on the right.</summary>
/// <param name="services">Composition root.</param>
public partial class MainWindowViewModel(AppServices services) : ViewModelBase
{
    private readonly Dictionary<string, NotebookViewModel> busyNotebooks = new(StringComparer.OrdinalIgnoreCase);
    private bool isImporting;
    private string? replacementDirectory;
    private bool updatingLibrary;
    private int navigationVersion;
    private bool exportingFolder;
    private string? busyStartMessage;

    /// <summary>Whether the library contains any notebooks before applying shelf filters.</summary>
    [ObservableProperty]
    public partial bool HasNotebooks { get; private set; }

    /// <summary>The most recent notebook, independent of the collection filters.</summary>
    [ObservableProperty]
    public partial LibraryEntry? RecentNotebook { get; private set; }

    /// <summary>Last playback position of the recent notebook's linked video ("上次看到 03:12 / 12:00"); null without a video.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RecentDetail))]
    public partial string? RecentVideoLabel { get; private set; }

    /// <summary>One line under the recent notebook's title: material, status and last position.</summary>
    public string? RecentDetail => string.Join(" · ", new[] { RecentMaterialLabel, RecentVideoLabel }.Where(part => !string.IsNullOrEmpty(part)));

    internal async Task ContinueNotebookAsync(Func<NotebookViewModel, Guid, Task> showVideo) => await RunSafeAsync(async () =>
    {
        if (RecentNotebook is not { } entry)
            return;
        var linked = OperatingSystem.IsWindows() ? LocalVideoLinks.Find(entry.NotebookId) : null;
        if (linked is null)
        {
            var notebook = await OpenShelfEntryAsync(entry);
            notebook?.ResumeSubtitleStudy();
            return;
        }
        await services.Library.MarkOpenedAsync(entry, DateTimeOffset.UtcNow);
        var editor = await OpenAsync(entry.Directory, register: false);
        if (ReferenceEquals(CurrentPage, editor) && editor.Snapshot.NotebookId == entry.NotebookId)
            await showVideo(editor, linked.SourceId);
    });

    internal async Task OpenPracticeVideoAsync(StudyCardEntry result, Func<NotebookViewModel, Guid?, Guid, Task> showVideo)
    {
        var page = CurrentPage as StudyLibraryViewModel;
        try
        {
            var editor = await OpenAsync(result.Directory, register: false, present: false);
            var dialogueId = result.Card is { } card ? card.SourceIds.FirstOrDefault() : result.ItemId;
            if (editor.Snapshot.NotebookId != result.NotebookId || editor.Snapshot.Revision != result.Revision ||
                string.IsNullOrEmpty(result.SourceText) || !editor.Snapshot.Dialogues.Any(line => line.Id == dialogueId))
                throw new UiException("UiVideoSourceChanged");
            if (ReferenceEquals(CurrentPage, page))
                await showVideo(editor, result.VideoSourceId, dialogueId);
        }
        catch (Exception exception)
        {
            if (ReferenceEquals(CurrentPage, page))
                page?.ReportVideoError(exception);
        }
    }

    /// <summary>Books matching the shelf search, category and sort selection.</summary>
    public ObservableCollection<LibraryEntry> ShelfBooks { get; } = [];

    /// <summary>Visible books grouped under explicit category headings.</summary>
    public ObservableCollection<LibraryFolder> ShelfGroups { get; } = [];

    [ObservableProperty]
    public partial string ShelfQuery { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasShelfCategory))]
    public partial LibraryFolder? ShelfCategory { get; set; }

    /// <summary>Whether a category filter is applied (shows its clearable chip).</summary>
    public bool HasShelfCategory => ShelfCategory is not null;

    [ObservableProperty]
    public partial int ShelfSort { get; set; }

    partial void OnShelfQueryChanged(string value) => RefreshShelf();

    [RelayCommand]
    private void ClearShelfKind() => SelectedShelfKindIndex = 0;
    partial void OnShelfCategoryChanged(LibraryFolder? value) => RefreshShelf();
    partial void OnShelfSortChanged(int value) => RefreshShelf();

    [RelayCommand]
    private void AllShelfCategories() => ShelfCategory = null;

    [RelayCommand]
    private void ResetShelfFilters()
    {
        ShelfQuery = "";
        ShelfCategory = null;
        SelectedShelfKindIndex = 0;
    }

    private void RefreshShelf()
    {
        var query = ShelfQuery.Trim();
        var kind = SelectedShelfKindIndex is >= 1 and <= 5 ? (MediaKind?)(SelectedShelfKindIndex - 1) : null;
        var books = Notebooks.Where(book =>
            (ShelfCategory is null || string.Equals(book.Category, ShelfCategory.Category, StringComparison.OrdinalIgnoreCase)) &&
            (kind is null || (book.Kind ?? MediaKind.Video) == kind) &&
            (query.Length == 0 || book.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                book.MediaDetails?.GroupName?.Contains(query, StringComparison.OrdinalIgnoreCase) == true ||
                book.MediaDetails?.SectionTitle?.Contains(query, StringComparison.OrdinalIgnoreCase) == true));
        ShelfBooks.Clear();
        foreach (var book in ShelfSort == 1 ? books.OrderBy(book => book.Title, StringComparer.CurrentCultureIgnoreCase) : books.OrderByDescending(book => book.LastOpenedAt))
            ShelfBooks.Add(book);
        ShelfGroups.Clear();
        foreach (var group in ShelfBooks.GroupBy(book => book.Category, StringComparer.OrdinalIgnoreCase)
                     .OrderBy(group => group.Key is null).ThenBy(group => group.Key, StringComparer.CurrentCultureIgnoreCase))
            ShelfGroups.Add(new LibraryFolder(group.Key ?? UiStrings.Get("UiUncategorized"), group.Key, group.ToArray()));
        RefreshShelfDisplays();
    }

    /// <summary>Highlights library navigation while browsing or opening books.</summary>
    public bool IsLibraryPage => CurrentPage is null or NotebookViewModel or NewNotebookViewModel or NotebookGroupViewModel;

    /// <summary>Highlights review navigation.</summary>
    public bool IsReviewPage => CurrentPage is StudyLibraryViewModel { IsReview: true };

    /// <summary>Displays the shelf return action while editing a notebook.</summary>
    public bool ShowBackToShelf => CurrentPage is NotebookViewModel or NewNotebookViewModel or NotebookGroupViewModel;

    /// <summary>Whether My Pins is the current destination.</summary>
    public bool IsPinsPage => CurrentPage is StudyLibraryViewModel { IsPins: true };

    /// <summary>Whether Practice is the current destination.</summary>
    public bool IsPracticePage => CurrentPage is StudyLibraryViewModel { Page: StudyPage.Practice };

    /// <summary>Whether settings is visible.</summary>
    public bool IsSettingsPage => CurrentPage is SettingsViewModel;

    /// <summary>Package preview waiting for confirmation.</summary>
    [ObservableProperty]
    public partial StagedPinPack? PendingPackage { get; private set; }

    /// <summary>Describes validated contents and any notebook identity conflict.</summary>
    [ObservableProperty]
    public partial string? PackagePreview { get; private set; }

    /// <summary>Whether the package already has a notebook identity in the library.</summary>
    [ObservableProperty]
    public partial bool HasPackageConflict { get; private set; }

    /// <summary>Whether there is one unambiguous library entry to update.</summary>
    [ObservableProperty]
    public partial bool CanReplacePackage { get; private set; }

    /// <summary>Warns that the package is older than the shelf's version; null otherwise.</summary>
    [ObservableProperty]
    public partial string? PackageOlderWarning { get; private set; }

    /// <summary>What updating the shelf would change about the current entry; null when both have the same content.</summary>
    [ObservableProperty]
    public partial string? PackageUpdateNotes { get; private set; }

    /// <summary>Folder that receives imported packages.</summary>
    internal string ImportRoot { get; init; } = LocalApplicationStorage.GetPath("Imported");

    /// <summary>Validates a chosen package before asking the user to import it.</summary>
    public Task PreviewPackageAsync(string path) => RunSafeAsync(async () =>
    {
        if (isImporting)
            return;
        isImporting = true;
        try
        {
            CancelPackage();
            StatusMessage = UiStrings.Get("UiStudyPackageVerifying");
            var entries = await services.Library.ListAsync();
            var pack = await Task.Run(() => new PinPackReader().OpenAsync(path, ImportRoot));
            PendingPackage = pack;
            var matches = entries.Where(e => e.NotebookId == pack.Notebook.NotebookId).ToArray();
            HasPackageConflict = matches.Length > 0;
            // Versions kept by earlier updates are not candidates while a current one exists.
            var current = matches.Where(e => e.SupersededAt is null).ToArray();
            var candidates = current.Length > 0 ? current : matches;
            replacementDirectory = candidates.Length == 1 ? candidates[0].Directory : null;
            if (replacementDirectory is not null)
                (PackageOlderWarning, PackageUpdateNotes, _) = await DescribeUpdateAsync(replacementDirectory, pack.Notebook);
            CanReplacePackage = replacementDirectory is not null;
            var mode = pack.Manifest.ExportMode == "with-audio" ? UiStrings.Get("UiPackWithAudio") : UiStrings.Get("UiPackTextOnly");
            var cardCount = string.Format(UiStrings.Get("UiPackCardCount"), pack.Notebook.PinCards.Count);
            PackagePreview = string.Format(UiStrings.Get("UiPackPreviewSummary"), pack.Notebook.Title, pack.Notebook.Dialogues.Count, cardCount, mode, pack.Notebook.Revision) +
                string.Format(UiStrings.Get("UiPackPreviewProvenance"), pack.Manifest.Source ?? UiStrings.Get("UiPackSourceUnspecified"), pack.Manifest.RightsStatus) +
                (HasPackageConflict ? UiStrings.Get("UiPackConflictHint") : "");
            StatusMessage = UiStrings.Get("UiPackValidated");
        }
        finally
        {
            isImporting = false;
        }
    });

    [RelayCommand]
    private Task ConfirmPackageAsync() => CommitPackageAsync(null);

    [RelayCommand]
    private Task ReplacePackageAsync() => replacementDirectory is { } directory
        ? CommitPackageAsync(directory) : Task.CompletedTask;

    private Task CommitPackageAsync(string? replace) => RunSafeAsync(async () =>
    {
        if (isImporting || PendingPackage is not { } pack)
            return;

        isImporting = true;
        try
        {
            if (replace is not null && busyNotebooks.ContainsKey(replace))
                throw new IOException("The source notebook is busy. Wait for the operation to finish before updating the shelf.");
            if (replace is not null)
            {
                await UpdateShelfEntryAsync(pack, replace);
                return;
            }

            var directory = pack.Commit();
            PendingPackage = null;
            PackagePreview = null;

            try
            {
                await OpenAsync(directory);
                await ApplyPackageCoverAsync(pack, directory);
            }
            catch
            {
                await services.Library.RemoveAsync(directory);
                Directory.Delete(directory, recursive: true);
                throw;
            }
        }
        finally
        {
            isImporting = false;
        }
    });

    private async Task UpdateShelfEntryAsync(StagedPinPack pack, string replace)
    {
        var page = CurrentPage;
        var versions = (await services.Library.ListAsync()).Where(entry => entry.NotebookId == pack.Notebook.NotebookId).ToArray();
        var original = versions.FirstOrDefault(entry => entry.Directory == replace) ?? throw new UiException("UiNotebookChanged");
        var (_, notes, retainedCards) = await DescribeUpdateAsync(replace, pack.Notebook);
        var keepPrevious = notes is not null;
        var directory = pack.Commit();
        PendingPackage = null;
        PackagePreview = null;
        var replaced = false;
        try
        {
            await services.Library.ReplaceAsync(replace, LibraryEntry.For(pack.Notebook, directory, DateTimeOffset.UtcNow), keepPrevious,
                retainedCards, NotebookUpdateLosses.CardIds(pack.Notebook));
            replaced = true;
            await OpenAsync(directory, register: false);
            await ApplyPackageCoverAsync(pack, directory);
        }
        catch
        {
            if (replaced)
            {
                await services.Library.UndoReplaceAsync(directory, versions);
                CurrentPage = page;
                await RefreshAsync();
            }
            Directory.Delete(directory, recursive: true);
            throw;
        }
        if (keepPrevious)
            StatusMessage = string.Format(UiStrings.Get("UiPackUpdatedKeptPrevious"), PreviousVersionTitle(original.Title));
    }

    /// <summary>The lines and cards of a notebook that have a private note, pin or practice mark.</summary>
    private async Task<HashSet<Guid>> LoadPersonalIdsAsync(Guid notebookId) =>
    [
        .. (await services.Learning.LoadAsync(notebookId)).Keys,
        .. (await services.Learning.LoadMyPinsAsync([notebookId])).Select(pin => pin.CardId),
        .. (await services.Learning.LoadDifficultDialoguesAsync(notebookId)).Select(line => line.DialogueId),
    ];

    /// <summary>
    /// Describes what updating the shelf entry in <paramref name="directory"/> would take away. Notes are null when both have
    /// the same content; otherwise the previous version has to stay on the shelf. RetainedCards are the cards only that
    /// version has, or null when it cannot be read.
    /// </summary>
    private async Task<(string? Older, string? Notes, IReadOnlyList<Guid>? RetainedCards)> DescribeUpdateAsync(string directory, Notebook pack)
    {
        Notebook? shelf = null;
        try
        {
            shelf = await Task.Run(() => services.Notebooks.LoadAsync(directory));
        }
        catch (Exception exception)
        {
            // An update may be the way to repair a damaged notebook, so it stays available.
            DesktopDiagnostics.Failure("Could not compare the shelf notebook with the study package.", exception);
        }

        var notes = new List<string>();
        string? older = null;
        IReadOnlyList<Guid>? retainedCards = null;
        if (shelf?.NotebookId != pack.NotebookId)
        {
            notes.Add(UiStrings.Get("UiPackUpdateUnreadable"));
        }
        else
        {
            if (pack.Revision < shelf.Revision)
                older = string.Format(UiStrings.Get("UiPackOlderWarning"), pack.Revision, shelf.Revision);
            HashSet<Guid>? personalIds = null;
            try
            {
                personalIds = await LoadPersonalIdsAsync(shelf.NotebookId);
            }
            catch (Exception exception)
            {
                DesktopDiagnostics.Failure("Could not check the private learning records against the study package.", exception);
            }
            var losses = await Task.Run(() => NotebookUpdateLosses.Compare(shelf, pack, personalIds));
            retainedCards = losses.MissingCardIds;
            if (older is null && !losses.Any && !losses.ContentDiffers && personalIds is not null)
                return (null, null, null);
            if (losses.Any)
                notes.Add(UiStrings.Get("UiPackUpdateLosses"));
            AddLoss("UiPackLossCards", losses.MissingCards);
            AddLoss("UiPackLossCardContent", losses.ChangedCards);
            AddLoss("UiPackLossLines", losses.Lines);
            AddLoss("UiPackLossExplanations", losses.Explanations);
            AddLoss("UiPackLossAudio", losses.Audio);
            AddLoss("UiPackLossPersonal", losses.PersonalRecords);
            if (losses.DetailsDiffer)
                notes.Add(string.Format(UiStrings.Get("UiPackLossDetails"), shelf.Title));
            if (!losses.Any && losses.ContentDiffers)
                notes.Add(UiStrings.Get("UiPackOtherDifferences"));
            if (personalIds is null)
                notes.Add(UiStrings.Get("UiPackPersonalUnreadable"));
        }
        notes.Add(string.Format(UiStrings.Get("UiPackPreviousKept"), PreviousVersionTitle(shelf?.Title ?? pack.Title)));
        return (older, string.Join('\n', notes), retainedCards);

        void AddLoss(string key, IReadOnlyList<string> items)
        {
            if (items.Count == 0)
                return;
            var examples = string.Join(UiStrings.Get("UiPackLossSeparator"), items.Take(3).Select(text =>
            {
                text = text.ReplaceLineEndings(" ");
                return string.Format(UiStrings.Get("UiPackLossExample"), text.Length > 40 ? text[..40] + "…" : text);
            }));
            notes.Add(string.Format(UiStrings.Get(key), items.Count, items.Count > 3 ? examples + "…" : examples));
        }
    }

    [RelayCommand]
    private void CancelPackage()
    {
        PendingPackage?.Dispose();
        PendingPackage = null;
        PackagePreview = null;
        PackageOlderWarning = null;
        PackageUpdateNotes = null;
        CanReplacePackage = false;
        HasPackageConflict = false;
        replacementDirectory = null;
    }

    /// <summary>Notebooks in the Library.</summary>
    public ObservableCollection<LibraryEntry> Notebooks { get; } = [];

    /// <summary>Category folders shown in the bookshelf.</summary>
    public ObservableCollection<LibraryFolder> LibraryFolders { get; } = [];

    /// <summary>The selected folder or notebook in the bookshelf tree.</summary>
    [ObservableProperty]
    public partial object? LibrarySelection { get; set; }

    /// <summary>Selected Library entry; selecting opens it.</summary>
    [ObservableProperty]
    public partial LibraryEntry? SelectedNotebook { get; set; }

    /// <summary>Page shown on the right.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLibraryPage), nameof(ShowBackToShelf), nameof(IsReviewPage), nameof(IsPinsPage), nameof(IsPracticePage), nameof(IsSettingsPage))]
    public partial ViewModelBase? CurrentPage { get; set; }

    /// <summary>Last status or error message.</summary>
    [ObservableProperty]
    public partial string? StatusMessage { get; set; }

    /// <summary>Loads the Library.</summary>
    public Task LoadAsync() => RunSafeAsync(RefreshAsync);

    [RelayCommand]
    private void ShowLibrary()
    {
        groupReturn = null;
        LibrarySelection = null;
        CurrentPage = null;
        _ = RunSafeAsync(async () =>
        {
            await RefreshShelfProgressAsync();
            RefreshShelf();
            await RefreshRecentVideoAsync();
        });
    }

    /// <summary>Opens a notebook folder chosen by the user and registers it in the Library.</summary>
    [RelayCommand]
    public Task OpenFolderAsync(string directory) => RunSafeAsync(() => OpenAsync(directory));

    [RelayCommand]
    private void NewNotebook()
    {
        LibrarySelection = null;
        groupReturn = null;
        NewNotebookViewModel? form = null;
        form = new NewNotebookViewModel(services.CreateBuildHandler, async directory =>
        {
            var editor = await OpenAsync(directory);
            await ApplyNewNotebookCategoryAsync(directory, form?.Category);
            // Hand the chosen AI follow-ups to the new notebook page, which runs them with the usual confirmations.
            editor.PendingAfterBuild = form?.AfterBuild;
        })
        {
            MediaGroups = GetAllMediaGroups(),
            CheckMediaPosition = (kind, details) => CheckGroupPosition(kind, details),
            ImportSubtitles = false,
            CategoryNames = CategoryNames,
            GroupCategory = GroupCategory,
        };
        CurrentPage = form;
    }

    [RelayCommand]
    private Task SettingsAsync() => OpenSettingsAsync(showUpdates: false);

    private Task OpenSettingsAsync(bool showUpdates) => RunSafeAsync(async () =>
    {
        LibrarySelection = null;
        var settings = new AiSettingsViewModel(services.AiSettings, services.Analyzers);
        CurrentPage = new SettingsViewModel(settings, services.Learning) { ShowUpdates = showUpdates };
        await settings.LoadAsync();
    });

    /// <summary>Notice shown after the start-up check finds a newer release; null when there is nothing to announce.</summary>
    [ObservableProperty]
    public partial string? UpdateNotice { get; set; }

    /// <summary>Runs the automatic update check once the library has loaded, unless the user turned it off.</summary>
    internal async Task CheckForUpdatesOnStartupAsync()
    {
        if (!DesktopPreferences.Load().CheckUpdatesOnStartup)
            return;
        await Task.Delay(AppUpdater.StartupDelay);
        if (await AppUpdater.Shared.CheckOnStartupAsync() is { } notice)
            UpdateNotice = notice;
    }

    [RelayCommand]
    private Task OpenUpdate()
    {
        UpdateNotice = null;
        return OpenSettingsAsync(showUpdates: true);
    }

    [RelayCommand]
    private void DismissUpdateNotice() => UpdateNotice = null;

    partial void OnCurrentPageChanging(ViewModelBase? value)
    {
        if (CurrentPage is not null) CurrentPage.PropertyChanged -= OnPageStatusChanged;
        // Pinning, unpinning and reviewing change the due count shown in the sidebar.
        if (CurrentPage is StudyLibraryViewModel or NotebookViewModel)
            _ = RefreshReviewDueAsync();
        if (CurrentPage is StudyLibraryViewModel study)
            study.Leave();
        if (CurrentPage is NotebookViewModel notebook)
        {
            notebook.CancelSpeech();
            services.AudioPlayer.Stop();
        }

        if (CurrentPage is SettingsViewModel { Ai: var settings })
        {
            settings.TestConnectionCancelCommand.Execute(null);
            settings.TestBasicChatCancelCommand.Execute(null);
            settings.ApiKey = "";
        }

    }

    partial void OnCurrentPageChanged(ViewModelBase? value)
    {
        if (value is not null) value.PropertyChanged += OnPageStatusChanged;
        RefreshWindowStatus();
    }

    private void OnPageStatusChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null or "Message" or "Status" or "IsBusy" or "CurrentBatchLabel") RefreshWindowStatus();
        if (!ReferenceEquals(sender, CurrentPage))
            return;
        // New page messages become toasts; while work runs they stay in the job bar, and the last one shows when it ends.
        if (e.PropertyName is "Message" or "Status" && !IsWorking)
            ShowToast(PageMessage);
        if (e.PropertyName == nameof(NotebookViewModel.IsBusy) && sender is NotebookViewModel notebook)
        {
            if (notebook.IsBusy)
                busyStartMessage = notebook.Message;
            else if (notebook.Message != busyStartMessage)
                ShowToast(notebook.Message);
        }
        if (e.PropertyName == nameof(StudyLibraryViewModel.RemainingDueCount) && sender is StudyLibraryViewModel { IsReview: true } review)
            ReviewDueCount = review.RemainingDueCount;
    }

    partial void OnStatusMessageChanged(string? value)
    {
        OnPropertyChanged(nameof(WindowStatus));
        if (!IsWorking)
            ShowToast(value);
    }

    private void RefreshWindowStatus()
    {
        OnPropertyChanged(nameof(WindowStatus));
        OnPropertyChanged(nameof(IsWorking));
        OnPropertyChanged(nameof(WindowCancelCommand));
    }

    /// <summary>Single window status area, shared by playback and work progress.</summary>
    public string? WindowStatus => CurrentPage is NotebookViewModel notebook
        ? notebook.IsBusy && notebook.CurrentBatchLabel is { } batch
            ? $"{batch} · {notebook.Message}" : notebook.Message ?? StatusMessage
        : CurrentPage is StudyLibraryViewModel study ? study.Status ?? StatusMessage : StatusMessage;

    /// <summary>Whether the visible notebook has work in progress.</summary>
    public bool IsWorking => CurrentPage is NotebookViewModel { IsBusy: true };

    internal bool HasActiveNotebookJobs => busyNotebooks.Count > 0;

    /// <summary>Cancellation for the visible notebook job.</summary>
    public IRelayCommand? WindowCancelCommand => (CurrentPage as NotebookViewModel)?.CancelRebuildCommand;

    [RelayCommand]
    private Task ReviewAsync() => OpenStudyPageAsync(StudyPage.Review);

    [RelayCommand]
    private Task MyPinsAsync() => OpenStudyPageAsync(StudyPage.Pins);

    [RelayCommand]
    private Task PracticeAsync() => OpenStudyPageAsync(StudyPage.Practice);

    private async Task OpenStudyPageAsync(StudyPage page)
    {
        LibrarySelection = null;
        var study = new StudyLibraryViewModel(services, OpenStudyCardAsync) { Page = page };
        CurrentPage = study;
        await study.LoadAsync();
    }

    private async Task OpenStudyCardAsync(StudyCardEntry result)
    {
        var snapshot = await services.Notebooks.LoadAsync(result.Directory);
        if (snapshot?.NotebookId != result.NotebookId || snapshot.Revision != result.Revision)
            throw new UiException("UiNotebookChanged");
        var editor = await OpenAsync(result.Directory, register: false);
        if (editor.Snapshot.NotebookId != result.NotebookId)
            throw new UiException("UiNotebookChanged");
        editor.OpenStudyCard(result.ItemId);
    }

    /// <summary>Removes the notebook from the library while keeping the work folder.</summary>
    public Task RemoveNotebookAsync(LibraryEntry entry) => RunSafeAsync(async () =>
    {
        await services.Library.RemoveAsync(entry.Directory);
        if ((CurrentPage as NotebookViewModel)?.Directory == entry.Directory)
            CurrentPage = null;
        await RefreshAsync();
        RefreshOrCloseOpenGroup();
        ShowUndoToast(string.Format(UiStrings.Get("UiLibraryEntryRemoved"), entry.Title),
            () => RestoreNotebookAsync(entry));
    });

    private async Task RestoreNotebookAsync(LibraryEntry entry)
    {
        await services.Library.UpsertAsync(entry);
        await RefreshAsync();
        RefreshOrCloseOpenGroup();
        ShowToast(UiStrings.Get("UiUndoCompleted"));
    }

    partial void OnSelectedNotebookChanged(LibraryEntry? value)
    {
        if (!updatingLibrary)
            LibrarySelection = value;
    }

    partial void OnLibrarySelectionChanged(object? value)
    {
        if (updatingLibrary)
            return;

        var version = ++navigationVersion;
        var entry = value as LibraryEntry;
        updatingLibrary = true;
        SelectedNotebook = entry;
        updatingLibrary = false;
        if (entry is not null && (CurrentPage as NotebookViewModel)?.Directory != entry.Directory)
            _ = RunSafeAsync(() => OpenAsync(entry.Directory, register: false, selectionVersion: version));
    }

    private async Task<NotebookViewModel> OpenAsync(string directory, bool register = true, int? selectionVersion = null, bool present = true)
    {
        var version = present ? selectionVersion ?? ++navigationVersion : navigationVersion;
        directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        if (busyNotebooks.TryGetValue(directory, out var running))
        {
            if (!present)
                throw new UiException("UiNotebookBusy");
            CurrentPage = running;
            LibrarySelection = Notebooks.FirstOrDefault(e => string.Equals(e.Directory, directory, StringComparison.OrdinalIgnoreCase));
            StatusMessage = string.Format(UiStrings.Get("UiNotebookOpened"), running.Title);
            return running;
        }

        var notebook = await services.Notebooks.LoadAsync(directory);
        if (notebook is null)
        {
            var state = await services.WorkStore.LoadAsync(directory);
            var request = state?.Request ?? throw new InvalidOperationException($"No notebook or resumable job was found in {directory}.");
            await Task.Run(() => services.CreateBuildHandler().PrepareAsync(request with { WorkDirectory = directory }));
            notebook = await services.Notebooks.LoadAsync(directory)
                ?? throw new InvalidOperationException("The imported notebook could not be read.");
        }

        var indexed = Notebooks.FirstOrDefault(e => string.Equals(e.Directory, directory, StringComparison.OrdinalIgnoreCase));
        if (register || indexed is { DurationMs: null })
        {
            await services.Library.UpsertAsync(LibraryEntry.For(notebook, directory, indexed?.LastOpenedAt ?? DateTimeOffset.UtcNow));
        }
        var analysis = await CreateAnalysisAsync(
            string.Format(UiStrings.Get("UiNotebookAnalysisScope"), notebook.Dialogues.Count));
        var editor = new NotebookViewModel(directory, notebook, services.Notebooks, services.WorkStore, services.AudioPlayer,
            services.CreateBuildHandler, analysis, services.Learning, services.Speech);
        editor.CreateThemedCopy = (title, ids) => CreateThemedNotebookAsync(title,
            [new NotebookSelection(editor.Snapshot, directory, ids)]);
        editor.AddSubtitleSource = () =>
        {
            CurrentPage = new NewNotebookViewModel(services.CreateBuildHandler, async path => await OpenAsync(path),
                existingDirectory: directory, sourceLanguage: editor.Snapshot.SourceLanguage, targetLanguage: editor.Snapshot.TargetLanguage)
            {
                Title = editor.Title,
                Kind = editor.Snapshot.Kind,
                MediaDetails = editor.Snapshot.MediaDetails,
                ExpectedEmptyNotebook = (editor.Snapshot.NotebookId, editor.Snapshot.Revision),
            };
        };
        editor.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName != nameof(NotebookViewModel.IsBusy))
            {
                return;
            }

            if (editor.IsBusy)
            {
                busyNotebooks[directory] = editor;
            }
            else if (busyNotebooks.GetValueOrDefault(directory) == editor)
            {
                busyNotebooks.Remove(directory);
            }
        };
        await editor.LoadSubtitleSourcesAsync();
        await editor.LoadLearningAsync();
        editor.ApplyStudyProgress(shelfProgress.GetValueOrDefault(notebook.NotebookId));
        if (!present || version != navigationVersion)
            return editor;
        if (selectionVersion is not null && SelectedNotebook is { } entry && entry.NotebookId == notebook.NotebookId)
            await services.Library.MarkOpenedAsync(entry, DateTimeOffset.UtcNow);
        var entries = await ListLibraryAsync();
        if (version != navigationVersion)
            return editor;
        CurrentPage = editor;
        UpdateLibrary(entries, directory);
        UpdateNotebookNavigation(editor);
        StatusMessage = string.Format(UiStrings.Get("UiNotebookOpened"), notebook.Title);
        return editor;
    }

    private async Task<AnalysisRunViewModel> CreateAnalysisAsync(string scope)
    {
        var analysis = new AnalysisRunViewModel(services.Analyzers, services.AiSettings, services.CreateBuildHandler, scope);
        await analysis.LoadAsync();
        return analysis;
    }

    private async Task RefreshAsync()
    {
        await RefreshShelfProgressAsync();
        await RefreshGroupCoversAsync();
        var entries = await ListLibraryAsync();
        UpdateLibrary(entries, (CurrentPage as NotebookViewModel)?.Directory);
        await RefreshRecentVideoAsync();
    }

    private async Task RefreshRecentVideoAsync()
    {
        var recent = RecentNotebook;
        RecentVideoLabel = null;
        if (!OperatingSystem.IsWindows() || recent is null || LocalVideoLinks.Find(recent.NotebookId) is not { } link)
            return;
        long? position;
        try
        {
            position = await Task.Run(() => services.Learning.LoadVideoPositionAsync(recent.NotebookId, link.SourceId, link.Sha256));
        }
        catch (Exception exception) when (SqliteLearningStore.IsCorruption(exception))
        {
            // Loading the shelf progress has already reported it.
            return;
        }
        if (ReferenceEquals(RecentNotebook, recent))
        {
            var time = ClockLabel(position.GetValueOrDefault());
            RecentVideoLabel = string.Format(UiStrings.Get("UiVideoShelfPosition"),
                recent.DurationMs is > 0 and var total ? $"{time} / {ClockLabel(total)}" : time);
        }
    }

    /// <summary>Creates a themed notebook from all notebooks in the selected category.</summary>
    public Task CreateThemedFolderAsync(LibraryFolder folder, string title) => RunSafeAsync(async () =>
    {
        var selections = new List<NotebookSelection>();
        // A version kept after an update repeats the lines and cards of the current one.
        foreach (var entry in folder.Notebooks.Where(item => item.SupersededAt is null))
        {
            var snapshot = await services.Notebooks.LoadAsync(entry.Directory) ?? throw new FileNotFoundException(entry.Title);
            if (snapshot.NotebookId != entry.NotebookId)
                throw new UiException("UiNotebookChanged");
            if (snapshot.Dialogues.Count > 0 || snapshot.PinCards.Count > 0)
                selections.Add(new(snapshot, entry.Directory));
        }
        await CreateThemedNotebookAsync(title, selections);
    });

    private async Task CreateThemedNotebookAsync(string title, IReadOnlyList<NotebookSelection> selections)
    {
        var destination = Path.Combine(LocalApplicationStorage.GetPath("Collections"), Guid.NewGuid().ToString("N"));
        await Task.Run(() => new ThemedNotebookWriter().WriteAsync(title, selections, destination));
        await OpenAsync(destination);
    }

    private void UpdateLibrary(IReadOnlyList<LibraryEntry> entries, string? selectedDirectory)
    {
        updatingLibrary = true;
        try
        {
            Notebooks.Clear();
            LibraryFolders.Clear();
            foreach (var entry in entries)
                Notebooks.Add(entry);
            foreach (var group in entries.GroupBy(e => e.Category, StringComparer.OrdinalIgnoreCase))
                LibraryFolders.Add(new LibraryFolder(group.Key ?? UiStrings.Get("UiUncategorized"), group.Key, group.ToArray()));
            HasNotebooks = entries.Count > 0;
            RecentNotebook = entries.MaxBy(entry => entry.LastOpenedAt);
            SelectedNotebook = Notebooks.FirstOrDefault(e => string.Equals(e.Directory, selectedDirectory, StringComparison.OrdinalIgnoreCase));
            LibrarySelection = SelectedNotebook;
            if (ShelfCategory is { } category)
                ShelfCategory = LibraryFolders.FirstOrDefault(folder => string.Equals(folder.Category, category.Category, StringComparison.OrdinalIgnoreCase));
            RefreshShelf();
        }
        finally
        {
            updatingLibrary = false;
        }
    }

    /// <summary>Saves a notebook's name and shelf category.</summary>
    public Task OrganizeNotebookAsync(LibraryEntry entry, string title, string? category) => RunSafeAsync(async () =>
    {
        title = title.Trim();
        if (title.Length == 0)
            throw new UiException("UiNotebookNameRequired");
        if (busyNotebooks.ContainsKey(entry.Directory))
            throw new UiException("UiNotebookBusy");

        if (CurrentPage is NotebookViewModel editor && string.Equals(editor.Directory, entry.Directory, StringComparison.OrdinalIgnoreCase))
            await editor.RenameAsync(title);
        else
        {
            var snapshot = await services.Notebooks.LoadAsync(entry.Directory) ?? throw new FileNotFoundException(entry.Title);
            if (snapshot.NotebookId != entry.NotebookId)
                throw new UiException("UiNotebookChanged");
            if (snapshot.Title != title)
                await services.Notebooks.EditAsync(entry.Directory, snapshot.Revision, current => current with { Title = title });
        }
        await services.Library.UpdateOrganizationAsync(entry with { Title = title, Category = category });
        await ApplyGroupCategoryAsync(entry, category);
        UpdateLibrary(await ListLibraryAsync(), (CurrentPage as NotebookViewModel)?.Directory ?? entry.Directory);
        StatusMessage = UiStrings.Get("UiNotebookOrganized");
    });

    internal async Task<NotebookViewModel> LoadNotebookEditorAsync(LibraryEntry entry)
    {
        var editor = CurrentPage is NotebookViewModel current &&
            string.Equals(current.Directory, entry.Directory, StringComparison.OrdinalIgnoreCase)
                ? current : await OpenAsync(entry.Directory, register: false, present: false);
        if (editor.Snapshot.NotebookId != entry.NotebookId)
            throw new UiException("UiNotebookChanged");
        return editor;
    }

    internal async Task SaveNotebookMetadataAsync(NotebookViewModel editor, long expectedRevision, string title,
        string sourceLanguage, string targetLanguage, MediaKind kind, string? category, NotebookMediaDetails? mediaDetails = null)
    {
        if (busyNotebooks.ContainsKey(editor.Directory))
            throw new UiException("UiNotebookBusy");

        var entry = Notebooks.FirstOrDefault(item => item.NotebookId == editor.Snapshot.NotebookId &&
            string.Equals(item.Directory, editor.Directory, StringComparison.OrdinalIgnoreCase));
        var previous = editor.Snapshot.MediaDetails;
        if (editor.Snapshot.Kind != kind || (previous?.GroupId, previous?.SectionNumber, previous?.ItemNumber) !=
            (mediaDetails?.GroupId, mediaDetails?.SectionNumber, mediaDetails?.ItemNumber))
            CheckGroupPosition(kind, mediaDetails, editor.Snapshot.NotebookId);
        mediaDetails = UseRegisteredGroupName(kind, mediaDetails);
        await editor.SaveMetadataAsync(expectedRevision, title, sourceLanguage, targetLanguage, kind, mediaDetails);
        if (entry is null)
            return;

        var saved = editor.Snapshot;
        var organized = entry with
        {
            Title = saved.Title, Category = category,
            SourceLanguage = saved.SourceLanguage, TargetLanguage = saved.TargetLanguage,
            Kind = saved.Kind, MediaDetails = saved.MediaDetails,
        };
        await services.Library.UpdateOrganizationAsync(organized);
        await ApplyGroupCategoryAsync(organized, category);
        UpdateLibrary(await ListLibraryAsync(), (CurrentPage as NotebookViewModel)?.Directory);
        RefreshOpenGroup();
        StatusMessage = UiStrings.Get("UiNotebookChangesSaved");
    }

    /// <summary>Imports or removes an app-owned cover without changing notebook content.</summary>
    public Task SetNotebookCoverAsync(LibraryEntry entry, string? sourcePath) =>
        UpdateNotebookCoverAsync(entry, () => sourcePath is null ? null : NotebookCoverStorage.Import(sourcePath));

    internal Task SaveNotebookCoverForEditorAsync(LibraryEntry entry, string? sourcePath) =>
        SaveNotebookCoverAsync(entry, () => sourcePath is null ? null : NotebookCoverStorage.Import(sourcePath));

    /// <summary>Saves a previewed clipboard image as a local cover.</summary>
    internal Task SetNotebookCoverImageAsync(LibraryEntry entry, byte[] image) =>
        UpdateNotebookCoverAsync(entry, () =>
        {
            using var stream = new MemoryStream(image, writable: false);
            return NotebookCoverStorage.Import(stream);
        });

    private Task UpdateNotebookCoverAsync(LibraryEntry entry, Func<string?> import) =>
        RunSafeAsync(() => SaveNotebookCoverAsync(entry, import));

    private async Task SaveNotebookCoverAsync(LibraryEntry entry, Func<string?> import)
    {
        var cover = await Task.Run(import);
        try
        {
            await services.Library.UpdateCoverAsync(entry, cover);
        }
        catch
        {
            NotebookCoverStorage.Remove(cover);
            throw;
        }
        UpdateLibrary(await services.Library.ListAsync(), (CurrentPage as NotebookViewModel)?.Directory);
        RemoveUnusedCover(entry.CoverPath);
        StatusMessage = UiStrings.Get(cover is null ? "UiCoverRemoved" : "UiCoverUpdated");
    }

    /// <summary>Exports a folder as a ZIP of text-only PinPacks.</summary>
    public Task ExportFolderAsync(LibraryFolder folder, string path) => RunSafeAsync(async () =>
    {
        if (exportingFolder)
            return;
        exportingFolder = true;
        try
        {
            StatusMessage = UiStrings.Get("UiExportingCategory");
            var count = await Task.Run(() => WriteCategoryArchiveAsync(folder, path));
            StatusMessage = count > 0 ? string.Format(UiStrings.Get("UiCategoryExported"), count) : UiStrings.Get("UiCategoryEmpty");
        }
        finally
        {
            exportingFolder = false;
        }
    });

    /// <summary>Uses a package's cover for a newly imported notebook that has no local cover yet.</summary>
    private async Task ApplyPackageCoverAsync(StagedPinPack pack, string directory)
    {
        if (pack.CoverPath(directory) is not { } packaged || !File.Exists(packaged))
            return;
        var entry = (await services.Library.ListAsync()).FirstOrDefault(item =>
            item.NotebookId == pack.Notebook.NotebookId && string.Equals(item.Directory, directory, StringComparison.OrdinalIgnoreCase));
        if (entry is not { CoverPath: null })
            return;
        var cover = await Task.Run(() => NotebookCoverStorage.Import(packaged));
        await services.Library.UpdateCoverAsync(entry, cover);
        UpdateLibrary(await services.Library.ListAsync(), (CurrentPage as NotebookViewModel)?.Directory);
    }

    /// <summary>The cover shown for a notebook: its own, or its series or course cover.</summary>
    internal string? CoverFor(string directory) =>
        Notebooks.FirstOrDefault(entry => string.Equals(entry.Directory, directory, StringComparison.OrdinalIgnoreCase)) is { } entry
            ? EffectiveCover(entry) : null;

    private async Task<int> WriteCategoryArchiveAsync(LibraryFolder folder, string path)
    {
        var target = Path.GetFullPath(path);
        if (!string.Equals(Path.GetExtension(target), ".zip", StringComparison.OrdinalIgnoreCase) ||
            folder.Notebooks.Any(entry => WorkDirectoryLayout.IsReserved(entry.Directory, target)))
            throw new UiException("UiCategoryZipRequired");
        var staging = Directory.CreateTempSubdirectory("nootbook-category-");
        var temporary = $"{target}.{Guid.NewGuid():N}.tmp";
        try
        {
            var writer = new PinPackWriter();
            var exported = 0;
            foreach (var entry in folder.Notebooks.Where(item => item.SupersededAt is null))
            {
                var snapshot = await services.Notebooks.LoadAsync(entry.Directory) ?? throw new FileNotFoundException(entry.Title);
                if (snapshot.NotebookId != entry.NotebookId)
                    throw new UiException("UiNotebookChanged");
                if (snapshot.PinCards.Count == 0)
                    continue;
                var name = string.Concat(snapshot.Title.Take(80).Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c))
                    .Trim().TrimEnd('.');
                var filename = $"{++exported:D3} - {name}{PinPackManifest.FileExtension}";
                await writer.WriteAsync(snapshot, Path.Combine(staging.FullName, filename), entry.Directory,
                    new PinPackExportOptions(IncludeAudio: false) { CoverPath = EffectiveCover(entry) });
            }
            if (exported > 0)
            {
                await ZipFile.CreateFromDirectoryAsync(staging.FullName, temporary, CompressionLevel.NoCompression, false);
                File.Move(temporary, target, overwrite: true);
            }
            return exported;
        }
        finally
        {
            File.Delete(temporary);
            staging.Delete(recursive: true);
        }
    }

    // UI handlers must never crash the app; failures become a status message.
    private async Task RunSafeAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception exception)
        {
            StatusMessage = string.Format(UiStrings.Get("UiOperationFailed"), UiStrings.ErrorDetail(exception));
        }
    }
}
