using Avalonia.Controls;
using Avalonia.Interactivity;
using NootBook.Desktop.ViewModels;

namespace NootBook.Desktop.Views;

/// <summary>Focused practice form with a stable progress header and action footer.</summary>
public partial class PracticeView : UserControl
{
    /// <summary>Creates the practice surface using native Fluent controls.</summary>
    public PracticeView() => InitializeComponent();

    private async void OnReturnToVideo(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not StudyLibraryViewModel study || sender is not Button button ||
            button.Tag is not StudyResult { HasVideoSource: true } result ||
            TopLevel.GetTopLevel(this) is not MainWindow { DataContext: MainWindowViewModel shell } owner)
            return;
        button.IsEnabled = false;
        try
        {
            if (study.Session is not null)
                await study.SavePracticeDraftCommand.ExecuteAsync(null);
            await shell.OpenPracticeVideoAsync(result.Entry, (editor, source, dialogue) =>
                VideoStudyWindow.ShowForNotebookAsync(owner, editor, source, dialogue));
        }
        finally { button.IsEnabled = true; }
    }

    private async void OnPlayOriginal(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not StudyLibraryViewModel study || sender is not Button { Tag: StudyResult card } ||
            TopLevel.GetTopLevel(this) is not Window owner)
            return;
        // Cards without a saved clip are cut from the linked video, which needs FFmpeg the first time.
        if (StudyLibraryViewModel.NeedsMediaCut(card) && !await MediaRuntimeView.EnsureAudioExtractionAsync(owner))
            return;
        await study.PlayPracticeCommand.ExecuteAsync(null);
    }

    private async void OnResponseLostFocus(object? sender, RoutedEventArgs e)
    {
        if (DataContext is StudyLibraryViewModel { Session: not null, IsBusy: false } model)
            await model.SavePracticeDraftCommand.ExecuteAsync(null);
    }
}
