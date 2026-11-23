using Avalonia.Controls;
using Avalonia.Interactivity;
using NootBook.Desktop.ViewModels;

namespace NootBook.Desktop.Views;

public partial class NotebookView
{
    private void OnOpenNotebookGroup(object? sender, RoutedEventArgs e)
    {
        if (DataContext is NotebookViewModel notebook &&
            TopLevel.GetTopLevel(this) is MainWindow { DataContext: MainWindowViewModel main })
            main.OpenNotebookGroup(notebook);
    }

    private async void OnToggleNotebookCompleted(object? sender, RoutedEventArgs e) =>
        await RunLearningActionAsync(sender as Button, static (main, notebook) => main.ToggleNotebookCompletedAsync(notebook));

    private async void OnOpenNextGroupMember(object? sender, RoutedEventArgs e) =>
        await RunLearningActionAsync(sender as Button, static (main, notebook) => main.OpenNextGroupMemberAsync(notebook));

    private async void OnResumeNotebookStudy(object? sender, RoutedEventArgs e) =>
        await RunLearningActionAsync(sender as Button, static (main, notebook) => main.ResumeNotebookStudyAsync(notebook));

    private async Task RunLearningActionAsync(Button? button, Func<MainWindowViewModel, NotebookViewModel, Task> action)
    {
        if (button is null || DataContext is not NotebookViewModel notebook ||
            TopLevel.GetTopLevel(this) is not MainWindow { DataContext: MainWindowViewModel main })
            return;

        button.SetCurrentValue(IsEnabledProperty, false);
        try { await action(main, notebook); }
        finally { button.SetCurrentValue(IsEnabledProperty, !notebook.IsBusy); }
    }
}
