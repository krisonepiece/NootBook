using Avalonia.Controls;
using Avalonia.Platform.Storage;
using NootBook.Desktop.Services;
using NootBook.Desktop.ViewModels;
using NootBook.Package.Sqlite;

namespace NootBook.Desktop.Views;

/// <summary>Personal learning backup actions in settings, outside the daily practice flow.</summary>
public sealed class LearningBackupView : UserControl
{
    /// <summary>Creates the localized backup controls.</summary>
    public LearningBackupView()
    {
        // Rows on the settings page; the section heading and scope text come from SettingsView. Results show as toasts.
        var backup = ActionButton("IconExport", "UiStudyExportBackup");
        var restore = ActionButton("IconImport", "UiStudyRestoreBackup");
        Content = new StackPanel { Children = { Row("UiStudyExportBackup", null, backup), Row("UiStudyRestoreBackup", "UiStudyRestoreBackupHelp", restore) } };
        backup.Click += async (_, _) => await RunAsync(false);
        restore.Click += async (_, _) => await RunAsync(true);

        async Task RunAsync(bool restoring)
        {
            if (DataContext is not SettingsViewModel { Learning: { } learning } || TopLevel.GetTopLevel(this) is not Window owner) return;
            backup.IsEnabled = restore.IsEnabled = false;
            try
            {
                if (restoring)
                {
                    var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                    { Title = UiStrings.Get("UiStudyRestoreBackup"), FileTypeFilter = [StudyLibraryView.BackupFile] });
                    if (files is not [var file] || file.TryGetLocalPath() is not { } path || !await StudyLibraryView.ConfirmRestoreAsync(owner)) return;
                    var aside = await Task.Run(() => learning.RestoreAsync(path));
                    // The shelf cannot load while the learning database is damaged, so read it again now.
                    if (owner.DataContext is MainWindowViewModel shell)
                        await shell.LoadAsync();
                    if (aside is not null)
                    {
                        ToastService.Show(string.Format(UiStrings.Get("UiStudyBackupRestoredCorrupt"), Path.GetFileName(aside)));
                        return;
                    }
                }
                else
                {
                    var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                    {
                        Title = UiStrings.Get("UiStudyExportBackup"), SuggestedFileName = "NootBook" + SqliteLearningStore.BackupExtension,
                        DefaultExtension = SqliteLearningStore.BackupExtension[1..], FileTypeChoices = [StudyLibraryView.BackupFile],
                    });
                    if (file?.TryGetLocalPath() is not { } path) return;
                    await Task.Run(() => learning.BackupAsync(path));
                }
                ToastService.Show(UiStrings.Get(restoring ? "UiStudyBackupRestored" : "UiStudyBackupSaved"));
            }
            catch (Exception exception)
            {
                ToastService.Show(UiStrings.Get("UiStudyFailed"));
                DesktopDiagnostics.Failure(UiStrings.Get("UiStudyFailed"), exception);
            }
            finally { backup.IsEnabled = restore.IsEnabled = true; }
        }
    }

    private static SettingRow Row(string titleKey, string? descriptionKey, Button action)
    {
        var row = new SettingRow { Action = action };
        row.Bind(SettingRow.TitleProperty, row.GetResourceObservable(titleKey));
        if (descriptionKey is not null)
            row.Bind(SettingRow.DescriptionProperty, row.GetResourceObservable(descriptionKey));
        return row;
    }

    private static Button ActionButton(string iconKey, string labelKey)
    {
        var label = new TextBlock();
        label.Bind(TextBlock.TextProperty, label.GetResourceObservable(labelKey));
        var icon = new PathIcon { Width = 16, Height = 16 };
        icon.Bind(PathIcon.DataProperty, icon.GetResourceObservable(iconKey));
        return new Button
        {
            Classes = { "small" },
            Content = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 6, Children = { icon, label } },
        };
    }
}
