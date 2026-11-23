using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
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
    private bool sidebarVisible = true;
    private bool compactLayout;
    private bool closingAfterPracticeSave;
    private bool openingNotebookEditor;
    /// <summary>Creates the window.</summary>
    public MainWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is MainWindowViewModel model)
                model.ResumeGroupVideo = (notebook, source) => VideoStudyWindow.ShowForNotebookAsync(this, notebook, source);
        };
        SizeChanged += (_, _) =>
        {
            var compact = Bounds.Width < 1000;
            if (compact == compactLayout) return;
            compactLayout = compact;
            sidebarVisible = !compact;
            UpdateSidebar();
        };
    }

    private void OnToggleSidebar(object? sender, RoutedEventArgs e)
    {
        sidebarVisible = !sidebarVisible;
        UpdateSidebar(focusToggle: true);
    }

    private void UpdateSidebar(bool focusToggle = false)
    {
        NavigationShell.IsPaneOpen = sidebarVisible;
        SidebarBrand.IsVisible = sidebarVisible;
        Sidebar.Padding = new Avalonia.Thickness(sidebarVisible ? 12 : 8, 16);
        foreach (var button in NavigationItems.Children.OfType<Button>())
        {
            if (button.Content is not Grid grid) continue;
            grid.ColumnSpacing = sidebarVisible ? 12 : 0;
            grid.ColumnDefinitions[1].Width = sidebarVisible ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            foreach (var label in grid.Children.OfType<TextBlock>()) label.IsVisible = sidebarVisible;
        }
        var labelKey = sidebarVisible ? "UiCollapseSidebar" : "UiExpandSidebar";
        AutomationProperties.SetName(CollapseSidebar, UiStrings.Get(labelKey));
        ToolTip.SetTip(CollapseSidebar, UiStrings.Get(labelKey));
        if (focusToggle) CollapseSidebar.Focus();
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

    internal void OpenShelfActions(Control row, object? item)
    {
        if (DataContext is not MainWindowViewModel viewModel) return;

        var menu = new ContextMenu
        {
            Placement = PlacementMode.Bottom,
        };
        switch (item)
        {
            case LibraryEntry entry:
                AddAction("UiEditNotebook", "IconEdit", () => ShowShelfNotebookEditorAsync(viewModel, entry, row));
                AddCoverActions(entry.Title, CoverSearch.SuggestedTitle(entry), entry.CoverPath is not null,
                    path => viewModel.SetNotebookCoverAsync(entry, path), image => viewModel.SetNotebookCoverImageAsync(entry, image),
                    viewModel.IsGroupMember(entry) ? "UiUseGroupCover" : "UiRemoveCover");
                menu.Items.Add(new Separator());
                AddAction("UiRemoveNotebook", "IconTrash", () => viewModel.RemoveNotebookAsync(entry));
                break;
            case NotebookGroupViewModel group:
                AddCoverActions(group.Title, group.Title, viewModel.HasGroupCover(group),
                    path => viewModel.SetGroupCoverAsync(group, path), image => viewModel.SetGroupCoverImageAsync(group, image),
                    "UiRemoveCover");
                break;
            case LibraryFolder folder:
                AddAction("UiExportCategory", "IconExport", () => ExportLibraryFolderAsync(viewModel, folder));
                AddAction("UiCreateThemedCopy", "IconNotebook", () => CreateThemedFolderAsync(viewModel, folder));
                break;
            default:
                return;
        }

        menu.Open(row);

        void AddCoverActions(string title, string query, bool hasCover, Func<string?, Task> setFile, Func<byte[], Task> setImage,
            string removeLabel)
        {
            AddAction("UiChooseCover", "IconFolderOpen", () => ChooseCoverAsync(setFile));
            AddAction("UiSearchCover", "IconSearch", () => ShowCoverSearchAsync(title, query, setImage, pasteImmediately: false));
            AddAction("UiPasteCover", "IconCopy", () => ShowCoverSearchAsync(title, query, setImage, pasteImmediately: true));
            if (hasCover)
                AddAction(removeLabel, "IconClose", () => setFile(null));
        }

        void AddAction(string label, string icon, Func<Task> action)
        {
            var item = new MenuItem { Header = UiStrings.Get(label) };
            if (this.TryFindResource(icon, out var resource) && resource is Geometry geometry)
                item.Icon = new PathIcon { Data = geometry, Width = 14, Height = 14 };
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
        var create = new Button { Content = UiStrings.Get(submitKey), IsDefault = true, Classes = { "accent" } };
        var cancel = new Button { Content = UiStrings.Get("UiCancel"), IsCancel = true };
        var dialog = new Window
        {
            Title = dialogTitle, Width = 400, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Avalonia.Thickness(20), Spacing = 10,
                Children = { new TextBlock { Text = label }, input,
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { create, cancel } } },
            },
        };
        create.Click += (_, _) => { if (!string.IsNullOrWhiteSpace(input.Text)) dialog.Close(input.Text.Trim()); };
        cancel.Click += (_, _) => dialog.Close(null);
        dialog.Opened += (_, _) => { input.Focus(); input.SelectAll(); };
        return dialog.ShowDialog<string?>(owner);
    }

    private async void OnEditRecentNotebook(object? sender, RoutedEventArgs e)
    {
        if (sender is Control opener && DataContext is MainWindowViewModel { RecentNotebook: { } entry } model)
            await ShowShelfNotebookEditorAsync(model, entry, opener);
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
            else if (!opener.Focus())
                EditRecentNotebook.Focus();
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
        var browse = new Button { Content = UiStrings.Get("UiPiperChooseModel") };
        var save = new Button { Content = UiStrings.Get("UiSave") };
        var close = new Button { Content = UiStrings.Get("UiClose") };
        var dialog = new Window
        {
            Title = UiStrings.Get("UiSpeechSettings"),
            Width = 560,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Avalonia.Thickness(20),
                Spacing = 10,
                Children =
                {
                    new TextBlock { Text = UiStrings.Get("UiPiperManualHelp"),
                        TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                    new TextBlock { Text = UiStrings.Get("UiPiperExecutable") }, executable,
                    new TextBlock { Text = UiStrings.Get("UiPiperModel") }, model, browse, status,
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { save, close } },
                },
            },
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
        if (files is [var file] && file.TryGetLocalPath() is { } path && DataContext is MainWindowViewModel viewModel)
            await viewModel.PreviewPackageAsync(path);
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
