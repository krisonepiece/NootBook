using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NootBook.Desktop.Services;

namespace NootBook.Desktop.ViewModels;

/// <summary>Shell chrome: toasts that replace the status bar, and the review due badge in the sidebar.</summary>
public partial class MainWindowViewModel
{
    private int dueVersion;

    /// <summary>Toast currently shown at the bottom of the window; null when none.</summary>
    [ObservableProperty]
    public partial ToastMessage? Toast { get; private set; }

    /// <summary>Shows a toast that closes by itself; with <paramref name="action"/> it also offers a button such as 復原.</summary>
    public void ShowToast(string? text, string? actionLabel = null, Func<Task>? action = null)
    {
        if (!string.IsNullOrWhiteSpace(text))
            ShowToast(new ToastMessage(text, actionLabel, action));
    }

    internal void ShowToast(ToastMessage toast)
    {
        Toast = toast;
        _ = DismissLaterAsync(toast);
    }

    /// <summary>Shows a toast with 復原 that runs <paramref name="undo"/>.</summary>
    public void ShowUndoToast(string text, Func<Task> undo) => ShowToast(text, UiStrings.Get("UiUndo"), undo);

    private async Task DismissLaterAsync(ToastMessage toast)
    {
        await Task.Delay(toast.Duration);
        if (ReferenceEquals(Toast, toast))
            Toast = null;
    }

    [RelayCommand]
    private void DismissToast() => Toast = null;

    [RelayCommand]
    private Task RunToastActionAsync()
    {
        if (Toast is not { Action: { } action })
            return Task.CompletedTask;
        Toast = null;
        return RunSafeAsync(action);
    }

    /// <summary>Message of the visible notebook or study page; other pages report through <see cref="StatusMessage"/>.</summary>
    private string? PageMessage => CurrentPage switch
    {
        NotebookViewModel notebook => notebook.Message,
        StudyLibraryViewModel study => study.Status,
        _ => null,
    };

    /// <summary>Scheduled-review cards due today across the library, shown as a badge next to 複習.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReviewDue), nameof(ReviewDueLabel), nameof(ReviewDueDescription))]
    public partial int ReviewDueCount { get; private set; }

    /// <summary>Whether the due badge is shown.</summary>
    public bool HasReviewDue => ReviewDueCount > 0;

    /// <summary>Badge text.</summary>
    public string ReviewDueLabel => ReviewDueCount > 99 ? "99+" : ReviewDueCount.ToString(CultureInfo.CurrentCulture);

    /// <summary>Accessible description of the badge.</summary>
    public string ReviewDueDescription => string.Format(CultureInfo.CurrentCulture, UiStrings.Get("UiReviewDueCount"), ReviewDueCount);

    /// <summary>Counts due review cards with the same rules as the review page.</summary>
    internal async Task RefreshReviewDueAsync()
    {
        var version = ++dueVersion;
        try
        {
            var probe = new StudyLibraryViewModel(services, _ => Task.CompletedTask) { Page = StudyPage.Review };
            await probe.LoadAsync();
            if (version == dueVersion && CurrentPage is not StudyLibraryViewModel { IsReview: true })
                ReviewDueCount = probe.RemainingDueCount;
        }
        catch (Exception exception)
        {
            DesktopDiagnostics.Failure("Could not count due review cards.", exception);
        }
    }
}
