using System.Diagnostics;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using NootBook.Desktop.Services;
using NootBook.Package.Sqlite;

namespace NootBook.Desktop.Views;

internal partial class VideoStudyWindow
{
    private const int PracticeGoal = 100;
    private static readonly TimeSpan PracticeCheckpointInterval = TimeSpan.FromSeconds(10);
    private readonly Stopwatch practiceClock = Stopwatch.StartNew();
    private VideoPracticeTracker? practice;
    private Task practiceWrite = Task.CompletedTask;
    private TimeSpan nextPracticeCheckpoint;
    private long savedPracticeRevision;
    private long practiceDurationMs;
    private int? completedPracticeCount;
    private string? practiceFeedback;
    private bool practiceLoadFailed;
    private bool completingPractice;
    private bool restartingPractice;

    private async Task LoadVideoPracticeAsync(MpvVideoPlayer current, string sha256, CancellationToken token)
    {
        if (learning is null)
            return;

        practiceLoadFailed = false;
        practiceFeedback = UiStrings.Get("UiVideoPracticeLoading");
        RefreshPracticePanel();
        try
        {
            await practiceWrite;
            var state = await Task.Run(() => learning.LoadVideoPracticeAsync(sha256, token), token);
            if (!ReferenceEquals(player, current))
                return;
            completedPracticeCount = state.CompletedCount;
            practiceDurationMs = double.IsFinite(current.Duration) && current.Duration > 0
                ? (long)Math.Round(current.Duration * 1000)
                : 0;
            if (practiceDurationMs > 0 && (state.Progress is not null || state.CompletedCount == 0))
                StartPracticeRound(state.Progress);
            practiceFeedback = null;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception exception)
        {
            var message = UiStrings.Get("UiVideoPracticeLoadFailed");
            DesktopDiagnostics.Failure(message, exception);
            if (!ReferenceEquals(player, current))
                return;
            practiceLoadFailed = true;
            practiceFeedback = message;
        }
        if (ReferenceEquals(player, current))
            RefreshPracticePanel();
    }

    private void StartPracticeRound(VideoPracticeProgress? saved = null)
    {
        practice = new(practiceDurationMs, saved ?? new(Guid.NewGuid(), []));
        savedPracticeRevision = 0;
        nextPracticeCheckpoint = practiceClock.Elapsed + PracticeCheckpointInterval;
    }

    private void FollowPractice(double? seconds, bool paused)
    {
        if (practice is not { } round)
            return;
        if (paused || completingPractice || followRange is not null || IsRecordingLine || seconds is not { } position ||
            (rangeEnd is { } end && (!finiteLineLoop || position <= end)))
        {
            round.BreakContinuity();
            return;
        }

        var elapsed = practiceClock.Elapsed;
        var previousPercent = round.Percent;
        round.Observe(position, elapsed, (double?)Speed.Value ?? preferences.VideoSpeed);
        if (round.Percent != previousPercent)
            RefreshPracticePanel();
        if (elapsed >= nextPracticeCheckpoint && practiceWrite.IsCompleted && round.Revision != savedPracticeRevision)
            CheckpointPractice();
    }

    private void CheckpointPractice()
    {
        if (learning is null || openVideo is not { } video || practice is not { } round ||
            round.Revision == savedPracticeRevision)
            return;
        nextPracticeCheckpoint = practiceClock.Elapsed + PracticeCheckpointInterval;
        practiceWrite = SavePracticeCheckpointAsync(learning, practiceWrite, video.Sha256, round, round.Revision, round.Snapshot());
    }

    private async Task SavePracticeCheckpointAsync(SqliteLearningStore store, Task previous, string sha256,
        VideoPracticeTracker round, long revision, VideoPracticeProgress snapshot)
    {
        try
        {
            await previous;
            await Task.Run(() => store.SaveVideoPracticeAsync(sha256, snapshot));
            if (!ReferenceEquals(practice, round))
                return;
            savedPracticeRevision = revision;
            if (practiceFeedback == UiStrings.Get("UiVideoPracticeCheckpointFailed"))
            {
                practiceFeedback = null;
                RefreshPracticePanel();
            }
        }
        catch (Exception exception)
        {
            var message = UiStrings.Get("UiVideoPracticeCheckpointFailed");
            DesktopDiagnostics.Failure(message, exception);
            if (ReferenceEquals(practice, round) && !completingPractice)
            {
                practiceFeedback = message;
                RefreshPracticePanel();
            }
        }
    }

    private void StopPractice()
    {
        CheckpointPractice();
        practice = null;
        completedPracticeCount = null;
        practiceDurationMs = 0;
        practiceFeedback = null;
        practiceLoadFailed = completingPractice = restartingPractice = false;
        RefreshPracticePanel();
    }

    private void RefreshPracticePanel()
    {
        PracticePanel.IsVisible = player is not null && learning is not null;
        if (!PracticePanel.IsVisible)
            return;

        var ready = practice is { CanComplete: true };
        var canReplay = completedPracticeCount is not null && practiceDurationMs > 0 && practice is null;
        var count = completedPracticeCount is { } completed
            ? string.Format(UiStrings.Get("UiVideoPracticeCount"), completed, PracticeGoal) : null;
        var progress = practice is { } round
            ? string.Format(UiStrings.Get("UiVideoPracticeProgress"), round.Percent) : null;
        var status = practiceFeedback ?? (practiceDurationMs == 0 ? UiStrings.Get("UiVideoPracticeUnavailable") : null);
        PracticeCount.Text = count;
        PracticeCount.IsVisible = PracticeCountBar.IsVisible = count is not null;
        PracticeCountBar.Value = Math.Clamp((completedPracticeCount ?? 0) / (double)PracticeGoal, 0, 1);
        PracticeProgressBar.Value = practice?.Percent ?? 0;
        PracticeProgress.Text = progress;
        PracticeProgress.IsVisible = progress is not null;
        if (PracticeStatus.Text != status)
            PracticeStatus.Text = status;
        PracticeStatus.IsVisible = status is not null;
        PracticeBadgeText.Text = completedPracticeCount is { } done
            ? $"{done}/{PracticeGoal}"
            : practiceLoadFailed ? "!" : "…";
        ToolTip.SetTip(PracticePanel, string.Join("\n", new[] { count, progress, status }.Where(text => text is not null)));
        PracticePanel.Classes.Set("accent", ready);

        PracticeAction.IsVisible = ready || canReplay || practiceLoadFailed;
        PracticeAction.IsEnabled = !completingPractice && !restartingPractice;
        PracticeAction.Classes.Set("accent", ready);
        if (PracticeAction.IsVisible)
        {
            var label = UiStrings.Get(ready ? "UiVideoPracticeComplete" :
                practiceLoadFailed ? "UiVideoPracticeRetry" : "UiVideoPracticeReplay");
            PracticeActionLabel.Text = label;
            AutomationProperties.SetName(PracticeAction, label);
        }
    }

    private async void OnPracticeAction(object? sender, RoutedEventArgs e)
    {
        if (player is not { } current || openVideo is not { } video || learning is not { } store ||
            completingPractice || restartingPractice)
            return;
        if (practiceLoadFailed)
        {
            await LoadVideoPracticeAsync(current, video.Sha256, lifetime.Token);
            return;
        }
        if (practice is { CanComplete: true } round)
        {
            completingPractice = true;
            round.BreakContinuity();
            practiceFeedback = null;
            RefreshPracticePanel();
            practiceWrite = CompletePracticeAsync(store, practiceWrite, video.Sha256, round, practiceDurationMs);
            await practiceWrite;
            return;
        }
        if (practice is not null || completedPracticeCount is null || practiceDurationMs <= 0)
            return;

        pendingSeek = null;
        restartingPractice = true;
        RefreshPracticePanel();
        await RunPlaybackActionAsync(async (active, token) =>
        {
            StopComparison();
            await ClearRangeAsync(active, token);
            await active.SeekAsync(0, token);
            if (!ReferenceEquals(player, current))
                return;
            currentTime = 0;
            ShowPosition(TimeSpan.Zero, active.Duration);
            StartPracticeRound();
            savedPracticeRevision = -1;
            CheckpointPractice();
            practiceFeedback = null;
            await active.CommandAsync(token, "set_property", "pause", false);
        }, changesPosition: true);
        if (ReferenceEquals(player, current))
        {
            restartingPractice = false;
            RefreshPracticePanel();
        }
    }

    private async Task CompletePracticeAsync(SqliteLearningStore store, Task previous, string sha256,
        VideoPracticeTracker round, long durationMs)
    {
        var snapshot = round.Snapshot();
        int? completed = null;
        try
        {
            await previous;
            completed = await Task.Run(() => store.CompleteVideoPracticeAsync(sha256, snapshot, durationMs));
        }
        catch (Exception exception)
        {
            DesktopDiagnostics.Failure(UiStrings.Get("UiVideoPracticeSaveFailed"), exception);
        }

        if (!ReferenceEquals(practice, round))
            return;
        completingPractice = false;
        if (completed is { } count)
        {
            practice = null;
            completedPracticeCount = count;
            practiceFeedback = null;
        }
        else
            practiceFeedback = UiStrings.Get("UiVideoPracticeSaveFailed");
        RefreshPracticePanel();
    }
}
