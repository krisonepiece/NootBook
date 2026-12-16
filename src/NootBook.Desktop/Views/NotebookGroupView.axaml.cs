using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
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

    private MainWindow? Owner => TopLevel.GetTopLevel(this) as MainWindow;

    private async void OnOpenMember(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: NotebookGroupMember member } button &&
            Owner is { DataContext: MainWindowViewModel main })
        {
            button.IsEnabled = false;
            try { await main.OpenGroupMemberAsync(member.Entry); }
            finally { button.IsEnabled = true; }
        }
    }

    private async void OnOpenNext(object? sender, RoutedEventArgs e)
    {
        if (sender is Button button && DataContext is NotebookGroupViewModel { NextMember: { } member } &&
            Owner is { DataContext: MainWindowViewModel main })
        {
            button.IsEnabled = false;
            try { await main.OpenGroupMemberAsync(member.Entry); }
            finally { button.IsEnabled = true; }
        }
    }

    private void OnMemberActions(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: NotebookGroupMember member } button && Owner is { } owner)
            owner.OpenShelfActions(button, member.Entry);
    }

    private void OnMemberContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Control { DataContext: NotebookGroupMember member } row || Owner is not { } owner)
            return;
        e.Handled = true;
        owner.OpenShelfActions(row, member.Entry);
    }

    private void OnGroupActions(object? sender, RoutedEventArgs e)
    {
        if (sender is Control button && DataContext is NotebookGroupViewModel group && Owner is { } owner)
            owner.OpenShelfActions(button, group, onGroupPage: true);
    }

    private async void OnBatchImport(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button button || DataContext is not NotebookGroupViewModel { IsSeries: true } group ||
            Owner is not { DataContext: MainWindowViewModel main } owner)
            return;

        button.IsEnabled = false;
        try { await owner.ShowSeriesBatchImportAsync(main, group); }
        finally { button.IsEnabled = true; button.Focus(); }
    }
}
