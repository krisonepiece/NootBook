using CommunityToolkit.Mvvm.ComponentModel;
using NootBook.Desktop.Services;
using NootBook.Domain.Media;
using NootBook.Package.Sqlite;

namespace NootBook.Desktop.ViewModels;

public partial class NotebookViewModel
{
    private NotebookStudyProgress? studyProgress;
    private long latestStudyTimestamp;

    /// <summary>The name of the notebook's associated series or course.</summary>
    public string? GroupLabel => notebook.MediaDetails?.GroupName;

    /// <summary>Material position or film year, when provided.</summary>
    public string? GroupPositionLabel => notebook.Kind switch
    {
        MediaKind.Series or MediaKind.Course when notebook.MediaDetails is { } details =>
            NotebookGroupViewModel.PositionLabel(notebook.Kind, details),
        MediaKind.Movie when notebook.MediaDetails?.ReleaseYear is { } year => $"{NotebookKindLabel.For(MediaKind.Movie)} · {year}",
        _ => null,
    };

    /// <summary>Whether the user explicitly marked this notebook as complete.</summary>
    public bool IsStudyCompleted => studyProgress?.IsCompleted == true;

    /// <summary>Localized learning status independent of playback position.</summary>
    public string LearningProgressLabel => UiStrings.Get(IsStudyCompleted ? "UiMediaCompleted"
        : studyProgress?.HasActivity == true ? "UiMediaInProgress" : "UiMediaNotStarted");

    /// <summary>Action for marking or unmarking the notebook as complete.</summary>
    public string CompletionActionLabel => UiStrings.Get(IsStudyCompleted ? "UiMediaUnmarkCompleted" : "UiMediaMarkCompleted");

    /// <summary>The next installed group member, or an action to add one.</summary>
    [ObservableProperty]
    public partial string? NextMemberLabel { get; internal set; }

    /// <summary>Resume prompt for the last known subtitle or video position.</summary>
    public string? ResumeStudyLabel
    {
        get
        {
            if (studyProgress?.DialogueId is { } id && all.FirstOrDefault(line => line.Dialogue.Id == id) is { } line)
                return string.Format(UiStrings.Get("UiMediaResumeSubtitle"), line.Number);
            return null;
        }
    }

    internal void ApplyStudyProgress(NotebookStudyProgress? progress)
    {
        studyProgress = progress;
        OnPropertyChanged(nameof(IsStudyCompleted));
        OnPropertyChanged(nameof(LearningProgressLabel));
        OnPropertyChanged(nameof(CompletionActionLabel));
        OnPropertyChanged(nameof(ResumeStudyLabel));
    }

    internal void ResumeSubtitleStudy()
    {
        if (studyProgress?.DialogueId is { } id)
            NavigateToExpressionSource(id);
    }

    private async Task RememberSubtitlePositionAsync(DialogueItemViewModel? item)
    {
        if (learning is null || item is null || SelectedTab != SubtitlesTabIndex || IsBusy ||
            studyProgress?.DialogueId == item.Dialogue.Id)
            return;
        var instant = Math.Max(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), latestStudyTimestamp + 1);
        latestStudyTimestamp = instant;
        var now = DateTimeOffset.FromUnixTimeMilliseconds(instant);
        var id = notebook.NotebookId;
        try
        {
            await Task.Run(() => learning.SaveSubtitlePositionAsync(id, item.Dialogue.Id, now));
            if (latestStudyTimestamp == instant)
                ApplyStudyProgress(new(IsStudyCompleted, item.Dialogue.Id, now, studyProgress?.VideoPositionMs));
        }
        catch (Exception exception)
        {
            DesktopDiagnostics.Failure(UiStrings.Get("UiOperationFailed"), exception);
        }
    }
}
