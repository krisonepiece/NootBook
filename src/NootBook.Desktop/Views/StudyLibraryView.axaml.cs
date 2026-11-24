using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using NootBook.Desktop.Services;
using NootBook.Desktop.ViewModels;
using NootBook.Package.Sqlite;

namespace NootBook.Desktop.Views;

/// <summary>Personal pins, practice, and daily review view.</summary>
public partial class StudyLibraryView : UserControl
{
    internal static readonly FilePickerFileType BackupFile = new("NootBook") { Patterns = ["*" + SqliteLearningStore.BackupExtension] };

    /// <summary>Creates the study view.</summary>
    public StudyLibraryView() => InitializeComponent();

    private async void OnPlayPinned(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not StudyLibraryViewModel study || sender is not Button { Tag: StudyResult card } ||
            TopLevel.GetTopLevel(this) is not Window owner)
            return;
        if (StudyLibraryViewModel.NeedsMediaCut(card) && !await MediaRuntimeView.EnsureAudioExtractionAsync(owner))
            return;
        await study.PlayPinnedCommand.ExecuteAsync(null);
    }

    private async void OnBackup(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not StudyLibraryViewModel study || TopLevel.GetTopLevel(this) is not Window owner)
            return;
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = UiStrings.Get("UiStudyExportBackup"), SuggestedFileName = "NootBook" + SqliteLearningStore.BackupExtension,
            DefaultExtension = SqliteLearningStore.BackupExtension[1..], FileTypeChoices = [BackupFile],
        });
        if (file?.TryGetLocalPath() is { } path)
            await study.BackupAsync(path);
    }

    private async void OnRestore(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not StudyLibraryViewModel study || TopLevel.GetTopLevel(this) is not Window owner)
            return;
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = UiStrings.Get("UiStudyRestoreBackup"), FileTypeFilter = [BackupFile],
        });
        if (files is [var file] && file.TryGetLocalPath() is { } path && await ConfirmRestoreAsync(owner))
            await study.RestoreAsync(path);
    }

    internal static Task<bool> ConfirmRestoreAsync(Window owner)
    {
        var restore = new Button { Content = UiStrings.Get("UiStudyRestoreBackup") };
        var cancel = new Button { Content = UiStrings.Get("UiCancel"), IsCancel = true };
        var dialog = new Window { Width = 420, SizeToContent = SizeToContent.Height,
            Title = UiStrings.Get("UiStudyRestoreBackup"), WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel { Margin = new Thickness(18), Spacing = 12, Children =
            {
                new TextBlock { Text = UiStrings.Get("UiStudyConfirmRestore"), TextWrapping = TextWrapping.Wrap },
                new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = { cancel, restore } },
            } },
        };
        restore.Click += (_, _) => dialog.Close(true);
        cancel.Click += (_, _) => dialog.Close(false);
        dialog.Opened += (_, _) => cancel.Focus();
        return dialog.ShowDialog<bool>(owner);
    }
}
