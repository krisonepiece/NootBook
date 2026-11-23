using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using NootBook.Desktop.Services;
using NootBook.Desktop.ViewModels;

namespace NootBook.Desktop.Views;

/// <summary>Displays the ordered notebooks in one series or course.</summary>
public partial class NotebookGroupView : UserControl
{
    /// <summary>Creates the group page.</summary>
    public NotebookGroupView()
    {
        InitializeComponent();
        Loaded += (_, _) => GroupHeading.Focus();
    }

    private async void OnOpenMember(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: NotebookGroupMember member } button &&
            TopLevel.GetTopLevel(this) is MainWindow { DataContext: MainWindowViewModel main })
        {
            button.IsEnabled = false;
            try { await main.OpenGroupMemberAsync(member.Entry); }
            finally { button.IsEnabled = true; }
        }
    }

    private async void OnResumeMember(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: NotebookGroupMember member } button &&
            TopLevel.GetTopLevel(this) is MainWindow { DataContext: MainWindowViewModel main })
        {
            button.IsEnabled = false;
            try { await main.ResumeGroupMemberAsync(member.Entry); }
            finally { button.IsEnabled = true; }
        }
    }

    private void OnMemberActions(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: NotebookGroupMember member } button &&
            TopLevel.GetTopLevel(this) is MainWindow owner)
            owner.OpenShelfActions(button, member.Entry);
    }

    private void OnGroupCoverActions(object? sender, RoutedEventArgs e)
    {
        if (sender is Control button && DataContext is NotebookGroupViewModel group && TopLevel.GetTopLevel(this) is MainWindow owner)
            owner.OpenShelfActions(button, group);
    }

    private async void OnMemberListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.Source is ListBox or ListBoxItem &&
            sender is ListBox { SelectedItem: NotebookGroupMember member } &&
            TopLevel.GetTopLevel(this) is MainWindow { DataContext: MainWindowViewModel main })
        {
            e.Handled = true;
            await main.OpenGroupMemberAsync(member.Entry);
        }
    }

    private async void OnRenameGroup(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button button || DataContext is not NotebookGroupViewModel group ||
            TopLevel.GetTopLevel(this) is not MainWindow { DataContext: MainWindowViewModel main } owner)
            return;

        button.IsEnabled = false;
        try
        {
            if (await MainWindow.AskTitleAsync(owner, group.Title, UiStrings.Get("UiMediaRenameGroup"),
                "UiMediaGroupName", "UiSaveNotebookChanges") is { } title && title != group.Title)
                await main.RenameNotebookGroupAsync(group, title);
        }
        catch (Exception exception)
        {
            main.StatusMessage = string.Format(UiStrings.Get("UiOperationFailed"), UiStrings.ErrorDetail(exception));
            DesktopDiagnostics.Failure(main.StatusMessage, exception);
        }
        finally
        {
            button.IsEnabled = true;
            button.Focus();
        }
    }

    private async void OnBatchImport(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button button || DataContext is not NotebookGroupViewModel { IsSeries: true } group ||
            TopLevel.GetTopLevel(this) is not MainWindow { DataContext: MainWindowViewModel main } owner)
            return;

        button.IsEnabled = false;
        try { await new SeriesBatchImportWindow(main, group).ShowDialog(owner); }
        finally { button.IsEnabled = true; button.Focus(); }
    }
}
