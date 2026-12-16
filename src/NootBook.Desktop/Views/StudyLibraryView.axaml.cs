using Avalonia.Controls;
using Avalonia.Interactivity;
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

    private void OnBackToList(object? sender, RoutedEventArgs e)
    {
        if (sender is Control control)
            ListDetailPanel.ShowList(control);
    }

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

    // Restoring replaces the current learning records, so the safe choice (cancel) has focus.
    internal static Task<bool> ConfirmRestoreAsync(Window owner) => DialogShell.ConfirmAsync(owner,
        UiStrings.Get("UiStudyRestoreBackup"), UiStrings.Get("UiStudyConfirmRestore"), UiStrings.Get("UiStudyRestoreBackup"),
        focusCancel: true);
}
