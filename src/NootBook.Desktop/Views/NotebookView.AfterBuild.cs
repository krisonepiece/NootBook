using Avalonia.Threading;
using NootBook.Desktop.ViewModels;

namespace NootBook.Desktop.Views;

public partial class NotebookView
{
    private NotebookViewModel? afterBuildOwner;

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        // Leaving the notebook page keeps subtitle edits.
        if (DataContext is NotebookViewModel notebook)
            _ = notebook.FlushEditsAsync();
    }

    private void BindAfterBuild()
    {
        if (afterBuildOwner is not null)
            afterBuildOwner.AfterBuildRequested -= OnAfterBuildRequested;
        afterBuildOwner = DataContext as NotebookViewModel;
        if (afterBuildOwner is null)
            return;
        afterBuildOwner.AfterBuildRequested += OnAfterBuildRequested;
        // The request may arrive before this page exists; pick it up once the view is attached.
        if (afterBuildOwner.PendingAfterBuild is { Any: true })
            Dispatcher.UIThread.Post(() => OnAfterBuildRequested(afterBuildOwner, EventArgs.Empty), DispatcherPriority.Background);
    }

    private async void OnSubtitleCleanup(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => await ShowBatchEditAsync(cleanup: true);

    private async void OnSubtitleReplace(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => await ShowBatchEditAsync(cleanup: false);

    private async Task ShowBatchEditAsync(bool cleanup)
    {
        if (DataContext is NotebookViewModel { IsBusy: false } notebook && Avalonia.Controls.TopLevel.GetTopLevel(this) is Avalonia.Controls.Window owner)
            await SubtitleBatchEditDialog.ShowAsync(owner, notebook, cleanup);
    }

    /// <summary>Runs the AI follow-ups chosen while creating the notebook: translation first, then card suggestions.</summary>
    private async void OnAfterBuildRequested(object? sender, EventArgs e)
    {
        if (sender is not NotebookViewModel notebook || !ReferenceEquals(DataContext, notebook) || !IsLoaded ||
            notebook.PendingAfterBuild is not { Any: true } pending)
            return;
        notebook.PendingAfterBuild = null;
        if (pending.Translate)
        {
            notebook.SelectedTab = NotebookViewModel.SubtitlesTabIndex;
            await OpenTranslationRepairAsync(useSelection: false);
        }
        if (pending.Suggest && ReferenceEquals(DataContext, notebook) && notebook.RebuildCommand.CanExecute(null))
            await notebook.RebuildCommand.ExecuteAsync(null);
    }
}
