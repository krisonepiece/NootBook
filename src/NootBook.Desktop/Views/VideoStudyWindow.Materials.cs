using NootBook.Application.Media;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using NootBook.Application.Common;
using NootBook.Desktop.Services;

namespace NootBook.Desktop.Views;

internal partial class VideoStudyWindow
{
    private bool pickingSubtitleLoop;
    private VideoDialogue? firstLoopCue;
    private VideoDialogue? lastLoopCue;
    private HashSet<Guid> loopCueIds = [];
    private string? pendingBuildRelink;

    private void UpdateRelinkLabel(bool hasBuildPath = false)
    {
        if (Sources.SelectedItem is not VideoSource source)
            return;
        var hasLink = openVideo is not null || LocalVideoLinks.Find(notebookId, source.Id) is not null ||
            !string.IsNullOrEmpty(source.Media?.Sha256) || hasBuildPath;
        hasVideoLink = hasLink;
        ChooseVideo.Content = UiStrings.Get(hasLink ? "UiVideoRelink" : "UiVideoChoose");
        UpdateChooseVideoButton();
    }

    /// <summary>Without a playing video, the header offers choosing (or relinking) it; otherwise it lives in ⋯.</summary>
    private void UpdateChooseVideoButton() =>
        ChooseVideo.IsVisible = player is null && !OpenVideoSettings.IsVisible && Sources.SelectedItem is VideoSource;

    private async Task ChooseVideoAsync(CancellationToken token)
    {
        if (Sources.SelectedItem is not VideoSource source)
            return;
        var link = LocalVideoLinks.Find(notebookId, source.Id);
        var buildPath = source.Id == Guid.Empty && editor is { HasBuildSource: true } ? await editor.FindBuildVideoAsync(token) : null;
        var oldPath = openVideo?.Path ?? link?.Path ?? (buildPath is not null && MaterialPairing.IsVideo(buildPath) ? buildPath : null);
        var expected = string.IsNullOrEmpty(source.Media?.Sha256) ? openVideo?.Sha256 ?? link?.Sha256 : source.Media.Sha256;
        if (oldPath is not null && string.IsNullOrEmpty(expected) && File.Exists(oldPath))
            expected = await Task.Run(() => Sha256.OfFileAsync(oldPath, token), token);
        var hasOriginal = oldPath is not null || !string.IsNullOrEmpty(expected);

        while (!token.IsCancellationRequested)
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = UiStrings.Get(hasOriginal ? "UiVideoRelink" : "UiVideoChoose"),
                FileTypeFilter = [new(UiStrings.Get("UiVideoFiles")) { Patterns = MaterialPairing.VideoPatterns }],
            });
            if (token.IsCancellationRequested || files is not [var file] || file.TryGetLocalPath() is not { } candidate)
                return;
            if (hasOriginal)
            {
                var priorStatus = Status.Text;
                Status.Text = UiStrings.Get("UiVideoChecking");
                var fingerprint = await Task.Run(() => Sha256.OfFileAsync(candidate, token), token);
                Status.Text = priorStatus;
                var same = !string.IsNullOrEmpty(expected) && string.Equals(fingerprint, expected, StringComparison.OrdinalIgnoreCase);
                var accept = await ConfirmRelinkAsync(oldPath ?? source.Media?.Title ?? source.Title, candidate, same,
                    string.IsNullOrEmpty(expected));
                if (accept != true)
                {
                    if (accept is null)
                        return;
                    continue;
                }
                // The learner's own copy may differ from the one the notebook was made with; they chose it knowingly.
                pendingFingerprint = fingerprint;
                if (buildPath is not null && string.Equals(buildPath, oldPath, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(buildPath, candidate, StringComparison.OrdinalIgnoreCase))
                    pendingBuildRelink = buildPath;
            }
            await OpenVideoAsync(candidate, token);
            return;
        }
    }

    private Task<bool?> ConfirmRelinkAsync(string original, string candidate, bool same, bool unverifiable)
    {
        var confirm = DialogShell.Primary(UiStrings.Get(same || unverifiable ? "UiVideoRelink" : "UiVideoRelinkUseAnyway"));
        var chooseAgain = DialogShell.Secondary(UiStrings.Get("UiVideoRelinkChooseAgain"));
        chooseAgain.IsVisible = !same && !unverifiable;
        var cancel = DialogShell.Cancel();
        var content = new StackPanel { Spacing = 4 };
        foreach (var (label, path) in new[] { ("UiVideoRelinkOriginal", original), ("UiVideoRelinkCandidate", candidate) })
        {
            content.Children.Add(new TextBlock { Text = UiStrings.Get(label), Classes = { "fieldLabel" } });
            content.Children.Add(new SelectableTextBlock { Text = path, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        }
        content.Children.Add(new TextBlock
        {
            Text = UiStrings.Get(same ? "UiVideoRelinkMatch" : unverifiable ? "UiVideoRelinkUnverified" : "UiVideoRelinkMismatch"),
            TextWrapping = TextWrapping.Wrap,
        });
        var dialog = DialogShell.Create(UiStrings.Get("UiVideoRelink"), content, [cancel, chooseAgain, confirm]);
        cancel.Click += (_, _) => dialog.Close();
        confirm.Click += (_, _) => dialog.Close(true);
        chooseAgain.Click += (_, _) => dialog.Close(false);
        dialog.Opened += (_, _) => (same || unverifiable ? confirm : chooseAgain).Focus();
        return dialog.ShowDialog<bool?>(this);
    }

    private async void OnSubtitleLoop(object? sender, RoutedEventArgs e)
    {
        if (pickingSubtitleLoop || lastLoopCue is not null)
        {
            await RunPlaybackActionAsync(ClearRangeAsync);
            return;
        }
        if (player is null || IsRecordingLine)
            return;
        StopComparison();
        await RunPlaybackActionAsync(async (current, token) =>
        {
            await ClearRangeAsync(current, token);
            await current.CommandAsync(token, "set_property", "pause", true);
            pickingSubtitleLoop = true;
            UpdateSubtitleLoopActions();
        });
        Transcript.Focus();
    }

    private async void OnChooseLoopCue(object? sender, RoutedEventArgs e) => await ChooseLoopCueAsync();

    private async void OnTranscriptLoopKeyDown(object? sender, KeyEventArgs e)
    {
        if (!pickingSubtitleLoop || e.KeyModifiers != KeyModifiers.None || e.Key is not (Key.Enter or Key.Escape))
            return;
        e.Handled = true;
        if (e.Key == Key.Escape)
            await RunPlaybackActionAsync(ClearRangeAsync);
        else
            await ChooseLoopCueAsync();
    }

    private async Task ChooseLoopCueAsync()
    {
        if (!pickingSubtitleLoop || Transcript.SelectedItem is not VideoDialogue selected || IsRecordingLine)
            return;
        if (firstLoopCue is null)
        {
            firstLoopCue = selected;
            RefreshTranscript();
            UpdateSubtitleLoopActions();
            Transcript.Focus();
            return;
        }
        var firstId = firstLoopCue.Dialogue.Id;
        var first = Array.FindIndex(timeline, line => line.Dialogue.Id == firstId);
        var last = Array.FindIndex(timeline, line => line.Dialogue.Id == selected.Dialogue.Id);
        if (first < 0 || last <= first)
        {
            SetRangeStatus(UiStrings.Get("UiVideoLoopChooseLater"));
            return;
        }
        await RunPlaybackActionAsync(async (current, token) =>
        {
            if (!pickingSubtitleLoop || firstLoopCue?.Dialogue.Id != firstId)
                return;
            var start = timeline[first].Dialogue.Start.TotalSeconds;
            var end = timeline[first..(last + 1)].Max(line => line.Dialogue.End.TotalSeconds);
            if (current.Duration > 0)
                end = Math.Min(end, current.Duration);
            if (end <= start || current.Duration > 0 && selected.Dialogue.Start.TotalSeconds >= current.Duration)
            {
                SetRangeStatus(UiStrings.Get("UiVideoOutsideDuration"));
                return;
            }
            await current.SetLoopAsync(start, end, token);
            await current.SeekAsync(start, token);
            rangeStart = start;
            rangeEnd = end;
            finiteLineLoop = false;
            pickingSubtitleLoop = false;
            lastLoopCue = selected;
            loopCueIds = timeline[first..(last + 1)].Select(line => line.Dialogue.Id).ToHashSet();
            foreach (var line in timeline[first..(last + 1)])
                practicedLines.Add(line.Dialogue.Id);
            UpdatePracticedProgress();
            RefreshTranscript();
            SelectLine(firstId);
            UpdateSubtitleLoopActions();
            UpdateRangeUi("UiVideoLooping", start, end);
            await current.CommandAsync(token, "set_property", "pause", false);
        }, changesPosition: true);
        if (!closing && lastLoopCue is not null)
            SubtitleLoop.Focus();
    }

    private void ResetSubtitleLoop()
    {
        if (!pickingSubtitleLoop && lastLoopCue is null)
            return;
        pickingSubtitleLoop = false;
        firstLoopCue = lastLoopCue = null;
        loopCueIds.Clear();
        if (!closing)
            RefreshTranscript();
        UpdateSubtitleLoopActions();
    }

    private void UpdateSubtitleLoopActions()
    {
        SubtitleLoop.IsEnabled = player is not null && !IsRecordingLine && !videoActionInProgress && timeline.Length > 1;
        SetToolLabel(SubtitleLoop, UiStrings.Get(pickingSubtitleLoop ? "UiVideoCancelLoopPick" : lastLoopCue is not null ? "UiVideoExitLoop" : "UiVideoMultiLoop"),
            pickingSubtitleLoop || lastLoopCue is not null);
        // The banner above the list explains each step while picking, then shows the looping range.
        LoopBanner.IsVisible = pickingSubtitleLoop || lastLoopCue is not null;
        ChooseLoopCue.IsVisible = pickingSubtitleLoop;
        ChooseLoopCue.IsEnabled = Transcript.SelectedItem is VideoDialogue && !IsRecordingLine;
        if (pickingSubtitleLoop)
        {
            ChooseLoopCue.Content = UiStrings.Get(firstLoopCue is null ? "UiVideoSetFirstCue" : "UiVideoSetLastCue");
            LoopBannerText.Text = UiStrings.Get(firstLoopCue is null ? "UiVideoPickFirstCue" : "UiVideoPickLastCue");
        }
        else if (lastLoopCue is not null && rangeStart is { } start && rangeEnd is { } end)
            LoopBannerText.Text = string.Format(UiStrings.Get("UiVideoLooping"),
                VideoDialogue.FormatTimestamp(TimeSpan.FromSeconds(start)), VideoDialogue.FormatTimestamp(TimeSpan.FromSeconds(end)));
    }

    private string? LoopCueLabel(VideoDialogue line)
    {
        var id = line.Dialogue.Id;
        return firstLoopCue?.Dialogue.Id == id ? UiStrings.Get("UiVideoLoopFirst") :
            lastLoopCue?.Dialogue.Id == id ? UiStrings.Get("UiVideoLoopLast") : null;
    }

    private void OnLoopTrackSizeChanged(object? sender, SizeChangedEventArgs e) => UpdateLoopTrack();

    private void UpdateLoopTrack()
    {
        var duration = player?.Duration ?? 0;
        LoopTrack.IsVisible = rangeStart.HasValue && rangeEnd.HasValue && double.IsFinite(duration) && duration > 0;
        if (LoopTrack.IsVisible && rangeStart is { } start && rangeEnd is { } end)
        {
            var width = LoopTrack.Bounds.Width;
            Canvas.SetLeft(LoopTrackRange, Math.Clamp(start / duration, 0, 1) * width);
            LoopTrackRange.Width = Math.Clamp((end - start) / duration, 0, 1) * width;
        }
    }
}
