using Avalonia.Controls;
using Avalonia.Interactivity;
using NootBook.Desktop.Services;
using NootBook.Desktop.ViewModels;

namespace NootBook.Desktop.Views;

public partial class NotebookView
{
    private async void OnEditNotebook(object? sender, RoutedEventArgs e) => await ShowNotebookEditorAsync(sender as Control, false);

    private async void OnManageNotebookSubtitles(object? sender, RoutedEventArgs e) => await ShowNotebookEditorAsync(sender as Control, true);

    private async Task ShowNotebookEditorAsync(Control? opener, bool materials)
    {
        if (DataContext is not NotebookViewModel { IsBusy: false } notebook ||
            TopLevel.GetTopLevel(this) is not MainWindow { DataContext: MainWindowViewModel main } owner)
            return;
        try
        {
            notebook.StopAudioPlayback();
            var editor = new NotebookEditorWindow(notebook, main, materials, SupportsVideoStudy,
                notebook.CanAddSubtitleSource, notebook.HasDialogues, notebook.CanImportTranslationFile &&
                notebook.Snapshot.Sources.Count <= 1 && notebook.Analysis is not null);
            var action = await editor.ShowDialog<NotebookEditorAction>(owner);
            if (!ReferenceEquals(DataContext, notebook))
                return;
            switch (action)
            {
                case NotebookEditorAction.Original:
                    notebook.AddSubtitleSource?.Invoke();
                    break;
                case NotebookEditorAction.Video:
                    await VideoStudyWindow.ShowForNotebookAsync(owner, notebook, editor.SelectedSourceId, chooseVideo: true);
                    break;
                case NotebookEditorAction.ManualTranslation:
                    ShowPendingTranslations(notebook, editor.SelectedSourceId);
                    break;
                case NotebookEditorAction.AiTranslation:
                    ShowPendingTranslations(notebook, editor.SelectedSourceId);
                    await OpenTranslationRepairAsync();
                    DialogueList.Focus();
                    break;
                default:
                    opener?.Focus();
                    break;
            }
        }
        catch (Exception exception)
        {
            notebook.Message = string.Format(UiStrings.Get("UiOperationFailed"), UiStrings.ErrorDetail(exception));
            DesktopDiagnostics.Failure(notebook.Message, exception);
        }
    }

    private void ShowPendingTranslations(NotebookViewModel notebook, Guid? sourceId)
    {
        notebook.SelectedTab = NotebookViewModel.SubtitlesTabIndex;
        notebook.OnlyNeedsReview = false;
        notebook.OnlyFavorites = false;
        var source = notebook.Snapshot.Sources.FirstOrDefault(item => item.Id == sourceId);
        notebook.Selected = notebook.VisibleDialogues.FirstOrDefault(item =>
            (source is null || source.DialogueOrigins.ContainsKey(item.Dialogue.Id)) && string.IsNullOrWhiteSpace(item.Dialogue.Translation));
        DialogueList.Focus();
    }
}
