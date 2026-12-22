using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using NootBook.Application.Library;
using NootBook.Desktop.Services;
using NootBook.Desktop.ViewModels;
using NootBook.Package.Manifests;

namespace NootBook.Desktop.Views;

/// <summary>Main window. File dialogs live in the view because they need the window handle.</summary>
public partial class MainWindow : Window
{
    /// <summary>At or below this width the sidebar becomes a 64px icon rail (design §5.3).</summary>
    internal const double CompactRailWidth = 1080;

    private bool closingAfterPracticeSave;
    private bool openingNotebookEditor;
    /// <summary>Creates the window.</summary>
    public MainWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is not MainWindowViewModel model)
                return;
            model.ResumeGroupVideo = (notebook, source) => VideoStudyWindow.ShowForNotebookAsync(this, notebook, source);
            ToastService.Host = model.ShowToast;
        };
        SizeChanged += (_, _) => Sidebar.Classes.Set("compact", Bounds.Width <= CompactRailWidth);
    }

    /// <inheritdoc />
    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || closingAfterPracticeSave || DataContext is not MainWindowViewModel
            { CurrentPage: StudyLibraryViewModel { Session: not null, IsBusy: false } study }) return;
        e.Cancel = true;
        closingAfterPracticeSave = true;
        await study.SavePracticeDraftCommand.ExecuteAsync(null);
        Close();
    }

    private void OnShelfNotebook(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { DataContext: ShelfDisplayCard card } || DataContext is not MainWindowViewModel model)
            return;
        if (card.Group is { } group)
            model.OpenShelfGroup(group);
        else if (card.Entry is { } entry)
            model.LibrarySelection = entry;
    }

    private void OnOpenRecentNotebook(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel { RecentNotebook: { } entry } model)
            model.LibrarySelection = entry;
    }

    private async void OnContinueNotebook(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button button || DataContext is not MainWindowViewModel model)
            return;
        button.IsEnabled = false;
        try
        {
            await model.ContinueNotebookAsync((editor, source) => VideoStudyWindow.ShowForNotebookAsync(this, editor, source));
        }
        finally { button.IsEnabled = true; }
    }

    private async void OnBatchImportClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel model)
            await ShowSeriesBatchImportAsync(model, null);
    }

    /// <summary>Opens 批次匯入影集 for a series, or for a series named in the dialog when <paramref name="group"/> is null.</summary>
    internal async Task ShowSeriesBatchImportAsync(MainWindowViewModel model, NotebookGroupViewModel? group)
    {
        var focused = FocusManager?.GetFocusedElement() as Control;
        try { await new SeriesBatchImportWindow(model, group).ShowDialog(this); }
        finally { focused?.Focus(); }
    }

    /// <summary>Asks for a new series or course name and renames every member.</summary>
    internal async Task RenameGroupAsync(MainWindowViewModel model, NotebookGroupViewModel group)
    {
        try
        {
            if (await AskTitleAsync(this, group.Title, UiStrings.Get("UiMediaRenameGroup"),
                "UiMediaGroupName", "UiSaveNotebookChanges") is { } title && title != group.Title)
                await model.RenameNotebookGroupAsync(group, title);
        }
        catch (Exception exception)
        {
            model.StatusMessage = string.Format(UiStrings.Get("UiOperationFailed"), UiStrings.ErrorDetail(exception));
            DesktopDiagnostics.Failure(model.StatusMessage, exception);
        }
    }

    private void OnLibraryContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Control { DataContext: ShelfDisplayCard card } row) return;
        e.Handled = true;
        OpenShelfActions(row, (object?)card.Group ?? card.Entry);
    }

    private void OnBookActions(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: ShelfDisplayCard card } row)
            OpenShelfActions(row, (object?)card.Group ?? card.Entry);
    }

    private void OnCategoryActions(object? sender, RoutedEventArgs e)
    {
        if (sender is Control row && DataContext is MainWindowViewModel model)
            OpenShelfActions(row, model.ShelfCategory);
    }

    /// <summary>
    /// The ⋯ menu of a book, series/course or category (design §6 彈出選單). The same items serve the right-click menu.
    /// </summary>
    /// <param name="row">Control the menu opens under.</param>
    /// <param name="item">A <see cref="LibraryEntry"/>, <see cref="NotebookGroupViewModel"/> or <see cref="LibraryFolder"/>.</param>
    /// <param name="onGroupPage">The group menu is opened on that group's own page (no 查看所有單元).</param>
    internal void OpenShelfActions(Control row, object? item, bool onGroupPage = false)
    {
        if (DataContext is not MainWindowViewModel viewModel) return;

        var menu = new ContextMenu
        {
            Placement = PlacementMode.BottomEdgeAlignedRight,
        };
        switch (item)
        {
            case LibraryEntry entry:
                if (OperatingSystem.IsWindows() && LocalVideoLinks.Find(entry.NotebookId) is not null)
                    AddAction("UiContinueWatching", "IconPlay", () => viewModel.ResumeGroupMemberAsync(entry));
                AddAction("UiOpenNotebook", "IconNotebook", () => viewModel.OpenGroupMemberAsync(entry));
                AddAction("UiEditNotebook", "IconSettings", () => ShowShelfNotebookEditorAsync(viewModel, entry, row));
                menu.Items.Add(new Separator());
                AddCoverActions(CoverSearch.SuggestedTitle(entry), entry.CoverPath is not null,
                    path => viewModel.SetNotebookCoverAsync(entry, path), image => viewModel.SetNotebookCoverImageAsync(entry, image),
                    viewModel.IsGroupMember(entry) ? "UiUseGroupCover" : "UiRemoveCover");
                menu.Items.Add(new Separator());
                AddAction("UiRemoveNotebook", "IconTrash", () => viewModel.RemoveNotebookAsync(entry), danger: true);
                break;
            case NotebookGroupViewModel group:
                if (!onGroupPage)
                    AddAction(group.IsSeries ? "UiMediaViewEpisodes" : "UiMediaViewUnits", "IconNotebook", () =>
                    {
                        viewModel.OpenShelfGroup(group);
                        return Task.CompletedTask;
                    });
                AddAction("UiMediaRenameGroup", "IconEdit", () => RenameGroupAsync(viewModel, group));
                if (group.IsSeries && !onGroupPage)
                    AddAction("UiSeriesBatchImportEpisodes", "IconImport", () => ShowSeriesBatchImportAsync(viewModel, group));
                menu.Items.Add(new Separator());
                AddCoverActions(group.Title, viewModel.HasGroupCover(group),
                    path => viewModel.SetGroupCoverAsync(group, path), image => viewModel.SetGroupCoverImageAsync(group, image),
                    "UiRemoveCover");
                break;
            case LibraryFolder folder:
                AddAction("UiExportCategory", "IconExport", () => ExportLibraryFolderAsync(viewModel, folder), "UiExportCategoryHint");
                AddAction("UiCreateThemedCopy", "IconCopy", () => CreateThemedFolderAsync(viewModel, folder), "UiCreateThemedCopyHint");
                break;
            default:
                return;
        }

        // Keep a hover-only ⋯ visible while its menu is open.
        row.Classes.Add("open");
        menu.Closed += (_, _) => row.Classes.Remove("open");
        menu.Open(row);

        void AddCoverActions(string query, bool hasCover, Func<string?, Task> setFile, Func<byte[], Task> setImage,
            string removeLabel)
        {
            AddAction("UiChooseCover", "IconImage", () => ChooseCoverAsync(setFile));
            AddAction("UiSearchCover", "IconSearch", () => ShowCoverSearchAsync(query, setImage, pasteImmediately: false));
            AddAction("UiPasteCover", "IconCopy", () => ShowCoverSearchAsync(query, setImage, pasteImmediately: true));
            if (hasCover)
                AddAction(removeLabel, "IconClose", () => setFile(null));
        }

        void AddAction(string label, string icon, Func<Task> action, string? subtitle = null, bool danger = false)
        {
            var item = MenuItems.Create(this, UiStrings.Get(label), subtitle is null ? null : UiStrings.Get(subtitle), icon, danger);
            item.Click += async (_, _) => await action();
            menu.Items.Add(item);
        }
    }

    private async Task CreateThemedFolderAsync(MainWindowViewModel viewModel, LibraryFolder folder)
    {
        if (await AskThemedTitleAsync(this, folder.Name) is { } title)
            await viewModel.CreateThemedFolderAsync(folder, title);
    }

    private async Task ChooseCoverAsync(Func<string?, Task> apply)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = UiStrings.Get("UiChooseCover"), AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(UiStrings.Get("UiCoverImage"))
                { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp"], MimeTypes = ["image/png", "image/jpeg", "image/webp"] }],
        });
        if (files.FirstOrDefault()?.TryGetLocalPath() is { } path)
            await apply(path);
    }

    internal static Task<string?> AskThemedTitleAsync(Window owner, string suggested, string? dialogTitle = null) =>
        AskTitleAsync(owner, suggested, dialogTitle ?? UiStrings.Get("UiCreateThemedCopy"), "UiNotebookName", "UiCreate");

    internal static Task<string?> AskTitleAsync(Window owner, string suggested, string dialogTitle, string labelKey, string submitKey)
    {
        var label = UiStrings.Get(labelKey);
        var input = new TextBox { Text = suggested, PlaceholderText = label };
        AutomationProperties.SetName(input, label);
        var cancel = DialogShell.Cancel();
        var create = DialogShell.Primary(UiStrings.Get(submitKey));
        var dialog = DialogShell.Create(dialogTitle, new StackPanel
        {
            Spacing = 6, Children = { new TextBlock { Text = label, Classes = { "fieldLabel" } }, input },
        }, [cancel, create]);
        create.Click += (_, _) => { if (!string.IsNullOrWhiteSpace(input.Text)) dialog.Close(input.Text.Trim()); };
        cancel.Click += (_, _) => dialog.Close(null);
        dialog.Opened += (_, _) => { input.Focus(); input.SelectAll(); };
        return dialog.ShowDialog<string?>(owner);
    }

    internal async Task ShowShelfNotebookEditorAsync(MainWindowViewModel model, LibraryEntry entry, Control opener)
    {
        if (openingNotebookEditor)
            return;
        openingNotebookEditor = true;
        try
        {
            var notebook = await model.LoadNotebookEditorAsync(entry);
            if (notebook.IsBusy)
                throw new UiException("UiNotebookBusy");
            var editor = new NotebookEditorWindow(notebook, model, false, OperatingSystem.IsWindows(),
                notebook.CanAddSubtitleSource, false, false);
            var action = await editor.ShowDialog<NotebookEditorAction>(this);
            if (action == NotebookEditorAction.Original)
                notebook.AddSubtitleSource?.Invoke();
            else if (action == NotebookEditorAction.Video)
                await VideoStudyWindow.ShowForNotebookAsync(this, notebook, editor.SelectedSourceId, chooseVideo: true);
            else
                opener.Focus();
        }
        catch (Exception exception)
        {
            model.StatusMessage = string.Format(UiStrings.Get("UiOperationFailed"), UiStrings.ErrorDetail(exception));
            DesktopDiagnostics.Failure(model.StatusMessage, exception);
        }
        finally { openingNotebookEditor = false; }
    }

    private async Task ExportLibraryFolderAsync(MainWindowViewModel viewModel, LibraryFolder folder)
    {
        var safeName = string.Concat(folder.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = UiStrings.Get("UiExportCategory"),
            SuggestedFileName = safeName.Trim().TrimEnd('.'),
            DefaultExtension = "zip",
            FileTypeChoices = [new FilePickerFileType("ZIP") { Patterns = ["*.zip"] }],
        });
        if (file?.TryGetLocalPath() is { } path)
            await viewModel.ExportFolderAsync(folder, path);
    }

    internal static async Task ShowManualSpeechSettingsAsync(Window owner)
    {
        var settings = new LocalSpeechSettings();
        var status = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        SpeechSettings? saved = null;
        try
        {
            saved = await settings.LoadAsync();
        }
        catch (Exception exception)
        {
            status.Text = string.Format(UiStrings.Get("UiSpeechReadFailed"), UiStrings.ErrorDetail(exception));
        }

        var executable = new TextBox { Text = saved?.Executable, PlaceholderText = UiStrings.Get("UiPiperExecutableHint") };
        var model = new TextBox { Text = saved?.Model, PlaceholderText = UiStrings.Get("UiPiperModel") };
        AutomationProperties.SetName(executable, UiStrings.Get("UiPiperExecutable"));
        AutomationProperties.SetName(model, UiStrings.Get("UiPiperModel"));
        var browse = new Button { Content = UiStrings.Get("UiPiperChooseModel") };
        var close = DialogShell.Cancel();
        var save = DialogShell.Primary(UiStrings.Get("UiSave"));
        Grid.SetColumn(browse, 1);
        status.Bind(TextBlock.ForegroundProperty, status.GetResourceObservable("DangerBrush"));
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        var dialog = DialogShell.Create(UiStrings.Get("UiSpeechSettings"), new StackPanel
        {
            Spacing = 16,
            Children =
            {
                new TextBlock { Text = UiStrings.Get("UiPiperManualHelp"), Classes = { "muted" }, TextWrapping = TextWrapping.Wrap },
                new StackPanel { Spacing = 6, Children = { new TextBlock { Text = UiStrings.Get("UiPiperExecutable"), Classes = { "fieldLabel" } }, executable } },
                new StackPanel
                {
                    Spacing = 6,
                    Children =
                    {
                        new TextBlock { Text = UiStrings.Get("UiPiperModel"), Classes = { "fieldLabel" } },
                        new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8, Children = { model, browse } },
                    },
                },
                status,
            },
        }, [close, save]);
        status.IsVisible = !string.IsNullOrEmpty(status.Text);
        status.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBlock.TextProperty)
                status.IsVisible = !string.IsNullOrEmpty(status.Text);
        };
        browse.Click += async (_, _) =>
        {
            var files = await dialog.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = UiStrings.Get("UiPiperChooseModel"),
                FileTypeFilter = [new FilePickerFileType(UiStrings.Get("UiPiperModel")) { Patterns = ["*.onnx"] }],
            });
            if (files is [var file])
                model.Text = file.TryGetLocalPath();
        };
        save.Click += async (_, _) =>
        {
            save.IsEnabled = false;
            try
            {
                await settings.SaveAsync(new SpeechSettings(executable.Text, model.Text, saved?.Voices));
                dialog.Close();
            }
            catch (Exception exception)
            {
                status.Text = string.Format(UiStrings.Get("UiSpeechOperationFailed"), UiStrings.ErrorDetail(exception));
                save.IsEnabled = true;
            }
        };
        close.Click += (_, _) => dialog.Close();
        await dialog.ShowDialog(owner);
    }

    private async void OnImportPackageClick(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = UiStrings.Get("UiStudyPackageChoose"),
            FileTypeFilter = [new FilePickerFileType(UiStrings.Get("UiStudyPackageFile"))
            {
                Patterns = ["*" + PinPackManifest.FileExtension],
            }],
        });
        if (files is not [var file] || file.TryGetLocalPath() is not { } path || DataContext is not MainWindowViewModel viewModel)
            return;
        await viewModel.PreviewPackageAsync(path);
        if (viewModel.PendingPackage is null)
            return;

        // 匯入教材包 preview: cancel · replace (only with one matching notebook) · import (primary).
        var cancel = DialogShell.Cancel();
        var replace = DialogShell.Secondary(UiStrings.Get("UiReplaceLibraryEntry"));
        replace.IsVisible = viewModel.CanReplacePackage;
        ToolTip.SetTip(replace, UiStrings.Get("UiReplaceLibraryHelp"));
        var import = DialogShell.Primary(UiStrings.Get("UiImportToLibrary"));
        var body = new StackPanel
        {
            Spacing = 12, Children = { new SelectableTextBlock { Text = viewModel.PackagePreview, TextWrapping = TextWrapping.Wrap } },
        };
        if (viewModel.PackageOlderWarning is { } older)
        {
            var warning = new SelectableTextBlock { Text = older, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold };
            warning.Bind(TextBlock.ForegroundProperty, warning.GetResourceObservable("WarnBrush"));
            body.Children.Add(warning);
        }
        if (viewModel.PackageUpdateNotes is { } notes)
            body.Children.Add(new SelectableTextBlock { Text = notes, TextWrapping = TextWrapping.Wrap });
        var dialog = DialogShell.Create(UiStrings.Get("UiImportPackTitle"), body, [cancel, replace, import]);
        cancel.Click += (_, _) => dialog.Close("cancel");
        replace.Click += (_, _) => dialog.Close("replace");
        import.Click += (_, _) => dialog.Close("import");
        var choice = await dialog.ShowDialog<string?>(this);
        if (choice == "import")
            await viewModel.ConfirmPackageCommand.ExecuteAsync(null);
        else if (choice == "replace")
            await viewModel.ReplacePackageCommand.ExecuteAsync(null);
        else
            viewModel.CancelPackageCommand.Execute(null);
    }

    private async void OnOpenFolderClick(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = UiStrings.Get("UiOpenNotebookFolder") });
        if (folders is [var folder] && folder.TryGetLocalPath() is { } path && DataContext is MainWindowViewModel viewModel)
        {
            await viewModel.OpenFolderAsync(path);
        }
    }
}
