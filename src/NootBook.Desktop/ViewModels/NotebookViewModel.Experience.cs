namespace NootBook.Desktop.ViewModels;

public partial class NotebookViewModel
{
    /// <summary>The AI suggestions tab appears once there is something to review.</summary>
    public bool ShowOrganizerSuggestions => HasAiSuggestions;

    private NotebookAfterBuild? pendingAfterBuild;

    /// <summary>AI follow-ups chosen while creating this notebook, waiting for the page to run them.</summary>
    internal NotebookAfterBuild? PendingAfterBuild
    {
        get => pendingAfterBuild;
        set
        {
            pendingAfterBuild = value;
            if (value is { Any: true })
                AfterBuildRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Raised when <see cref="PendingAfterBuild"/> receives work.</summary>
    internal event EventHandler? AfterBuildRequested;
}
