using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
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
        var backup = new Button { Content = UiStrings.Get("UiStudyExportBackup") };
        var restore = new Button { Content = UiStrings.Get("UiStudyRestoreBackup") };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        Avalonia.Automation.AutomationProperties.SetLiveSetting(status, Avalonia.Automation.AutomationLiveSetting.Polite);
        Content = new StackPanel { Spacing = 16, Margin = new Thickness(0, 16, 0, 12), MaxWidth = 620, Children =
        {
            new TextBlock { Text = UiStrings.Get("UiStudyBackupTitle"), FontSize = 20, FontWeight = FontWeight.SemiBold },
            new TextBlock { Text = UiStrings.Get("UiBackupScope"), TextWrapping = TextWrapping.Wrap },
            new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Children = { backup, restore } }, status,
        } };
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
                    await Task.Run(() => learning.RestoreAsync(path));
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
                status.Text = UiStrings.Get(restoring ? "UiStudyBackupRestored" : "UiStudyBackupSaved");
            }
            catch (Exception exception)
            {
                status.Text = UiStrings.Get("UiStudyFailed");
                DesktopDiagnostics.Failure(status.Text, exception);
            }
            finally { backup.IsEnabled = restore.IsEnabled = true; }
        }
    }
}
