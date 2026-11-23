using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using NootBook.Desktop.Services;
using NootBook.Infrastructure.Media;

namespace NootBook.Desktop.Views;

internal partial class VideoStudyWindow
{
    private readonly LocalShadowRecording recording = new();
    private readonly FfplayAudioPlayer recordingPlayer = new();
    private DispatcherTimer? recordingTimer;
    private bool startingRecording;
    private long recordedAt;
    private CancellationTokenSource? comparison;
    private TaskCompletionSource<bool>? originalFinished;

    private bool IsRecordingLine => startingRecording || recording.IsRecording;

    private void UpdateLineActions()
    {
        var line = Transcript.SelectedItem as VideoDialogue;
        var hasLine = line is not null && !videoActionInProgress;
        var hasRecording = line is not null && File.Exists(recording.GetPath(notebookId, line.Dialogue.Id));
        LineActions.IsEnabled = hasLine;
        RecordButton.IsEnabled = hasLine && !startingRecording;
        PlayOriginal.IsEnabled = FollowLine.IsEnabled = LoopLine.IsEnabled = hasLine && player is not null && !IsRecordingLine;
        ExplainLine.IsVisible = ShowsSelectionPanel && ShowOriginal;
        ExplainLine.IsEnabled = hasLine && !IsRecordingLine && explanationOperation is null;
        CompareRecording.IsEnabled = hasLine && player is not null && hasRecording && !IsRecordingLine;
        SetToolLabel(CompareRecording, UiStrings.Get(comparison is null ? "UiVideoCompare" : "UiVideoStopCompare"), comparison is not null);
        PlayRecording.IsVisible = DeleteRecording.IsVisible = hasRecording;
        PlayRecording.IsEnabled = DeleteRecording.IsEnabled = hasLine && !IsRecordingLine;
        UpdateRecordButton(hasRecording);
        UpdateDifficultAction();
        UpdateCardActions();
        UpdateSubtitleLoopActions();
    }

    private void UpdateRecordButton(bool hasRecording)
    {
        var active = recording.IsRecording;
        var label = UiStrings.Get(active ? "UiRecordingStop" : hasRecording ? "UiVideoRecordAgain" : "UiRecordingStart");
        RecordIcon.Data = (Geometry?)this.FindResource(active ? "IconStop" : "IconMicrophone");
        RecordButton.Classes.Set("accent", active);
        AutomationProperties.SetName(RecordButton, label);
        var details = UiStrings.Get(active ? "UiRecordingActive" : "UiRecordingPrivacy");
        ToolTip.SetTip(RecordButton, label + " (Ctrl+M)\n" + details);
        RecordTime.IsVisible = active;
    }

    private void RefreshRecordingControls()
    {
        PlaybackDetails.IsEnabled = Transcript.IsEnabled = SubtitleSearch.IsEnabled = ReturnToPlayback.IsEnabled = !IsRecordingLine;
        Sources.IsEnabled = OpenVideo.IsEnabled = OpenVideoSettings.IsEnabled =
            !IsRecordingLine && !videoActionInProgress;
        UpdateLineActions();
    }

    private async void OnRecord(object? sender, RoutedEventArgs e) => await ToggleRecordingAsync();

    private async Task ToggleRecordingAsync()
    {
        if (closing || videoActionInProgress || startingRecording || Transcript.SelectedItem is not VideoDialogue line) return;
        string? error = null;
        try
        {
            StopComparison();
            RecordingError.IsVisible = MicrophoneSettings.IsVisible = false;
            if (recording.IsRecording)
            {
                recordingTimer?.Stop();
                recording.Stop();
            }
            else
            {
                startingRecording = true;
                RefreshRecordingControls();
                pendingSeek = null;
                await PauseForRecordingAsync();
                if (closing || !ReferenceEquals(line, Transcript.SelectedItem)) return;
                recording.Start(notebookId, line.Dialogue.Id);
                RecordTime.Text = "00:00";
                recordedAt = System.Diagnostics.Stopwatch.GetTimestamp();
                recordingTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
                recordingTimer.Tick += async (_, _) =>
                {
                    var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(recordedAt);
                    RecordTime.Text = elapsed.ToString(@"mm\:ss");
                    if (elapsed >= TimeSpan.FromMinutes(1) && recording.IsRecording)
                    {
                        recordingTimer.Stop();
                        await ToggleRecordingAsync();
                    }
                };
                recordingTimer.Start();
            }
        }
        catch (Exception exception)
        {
            recording.Cancel();
            error = GetRecordingError(exception);
        }
        finally
        {
            startingRecording = false;
            if (!closing)
            {
                RefreshRecordingControls();
                if (error is not null)
                {
                    RecordingError.Text = error;
                    RecordingError.IsVisible = MicrophoneSettings.IsVisible = true;
                }
            }
        }
    }

    private Task PauseForRecordingAsync() => RunPlaybackActionAsync(async (current, token) =>
    {
        await ClearRangeAsync(current, token);
        await current.CommandAsync(token, "set_property", "pause", true);
        RefreshPlaybackButton(true);
    });

    private async void OnPlayOriginal(object? sender, RoutedEventArgs e) => await ReplayOriginalAsync();

    private Task ReplayOriginalAsync()
    {
        StopComparison();
        return PlayLineAsync(loop: false, autoResume: false);
    }

    private async void OnCompareRecording(object? sender, RoutedEventArgs e)
    {
        if (comparison is not null)
        {
            StopComparison();
            await PauseForRecordingAsync();
            return;
        }
        if (player is null || Transcript.SelectedItem is not VideoDialogue line || IsRecordingLine)
            return;

        StopComparison();
        var path = recording.GetPath(notebookId, line.Dialogue.Id);
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var finished = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        comparison = operation;
        originalFinished = finished;
        UpdateLineActions();
        try
        {
            await PlayLineAsync(loop: false, autoResume: false);
            var speed = Math.Max(0.5, (double?)Speed.Value ?? 1);
            var timeout = (line.Dialogue.End - line.Dialogue.Start) / speed + TimeSpan.FromSeconds(3);
            if (!await finished.Task.WaitAsync(timeout, operation.Token))
                return;
            await Task.Delay(350, operation.Token);
            recordingPlayer.Play(path);
            // The recorder writes mono, 16-bit PCM at 16 kHz.
            var duration = TimeSpan.FromSeconds(new FileInfo(path).Length / 32000d);
            await Task.Delay(duration, operation.Token);
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested) { }
        catch (Exception exception) { if (!closing) Status.Text = GetRecordingError(exception); }
        finally
        {
            if (ReferenceEquals(comparison, operation))
                StopComparison();
        }
    }

    private void StopComparison()
    {
        var operation = comparison;
        comparison = null;
        originalFinished = null;
        operation?.Cancel();
        recordingPlayer.Stop();
        if (operation is not null && !closing)
            UpdateLineActions();
    }

    private async void OnPlayRecording(object? sender, RoutedEventArgs e)
    {
        if (Transcript.SelectedItem is not VideoDialogue line || IsRecordingLine) return;
        try
        {
            StopComparison();
            await PauseForRecordingAsync();
            if (!closing && !IsRecordingLine && ReferenceEquals(line, Transcript.SelectedItem))
                recordingPlayer.Play(recording.GetPath(notebookId, line.Dialogue.Id));
        }
        catch (Exception exception) { Status.Text = GetRecordingError(exception); }
    }

    private async void OnDeleteRecording(object? sender, RoutedEventArgs e)
    {
        if (Transcript.SelectedItem is not VideoDialogue line || IsRecordingLine) return;
        var path = recording.GetPath(notebookId, line.Dialogue.Id);
        var remove = new Button { Content = UiStrings.Get("UiRecordingDelete") };
        var cancel = new Button { Content = UiStrings.Get("UiCancel"), IsCancel = true };
        var dialog = new Window
        {
            Title = UiStrings.Get("UiRecordingDelete"), Width = 440, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel { Margin = new Thickness(20), Spacing = 12, Children =
            {
                new TextBlock { Text = UiStrings.Get("UiRecordingConfirmDelete"), TextWrapping = TextWrapping.Wrap },
                new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Children = { cancel, remove } },
            } },
        };
        cancel.Click += (_, _) => dialog.Close(false);
        remove.Click += (_, _) => dialog.Close(true);
        dialog.Opened += (_, _) => cancel.Focus();
        if (await dialog.ShowDialog<bool>(this))
        {
            try { StopComparison(); File.Delete(path); UpdateLineActions(); }
            catch (Exception exception) { Status.Text = GetRecordingError(exception); }
        }
    }

    private static string GetRecordingError(Exception exception) =>
        UiStrings.Get("UiRecordingFailed") + "\n" + UiStrings.ErrorDetail(exception);

    private void OnMicrophoneSettings(object? sender, RoutedEventArgs e)
    {
        if (OperatingSystem.IsWindows())
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:privacy-microphone") { UseShellExecute = true });
    }

    private void CancelRecording()
    {
        recordingTimer?.Stop();
        recording.Cancel();
        StopComparison();
    }
}
