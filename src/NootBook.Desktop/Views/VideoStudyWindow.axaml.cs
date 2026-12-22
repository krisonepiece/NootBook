using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform;
using NootBook.Application.Common;
using NootBook.Desktop.Services;
using NootBook.Desktop.ViewModels;
using NootBook.Domain.Dialogues;
using NootBook.Domain.Media;
using NootBook.Domain.Notebooks;
using NootBook.Infrastructure.Media;
using NootBook.Package.Sqlite;

namespace NootBook.Desktop.Views;

internal partial class VideoStudyWindow : Window
{
    private readonly DesktopPreferences preferences;
    private readonly CancellationTokenSource lifetime = new();
    private readonly SemaphoreSlim playbackActions = new(1);
    private readonly Guid notebookId;
    private readonly SqliteLearningStore? learning;
    private readonly MpvRuntimeInstaller runtime;
    private readonly NotebookViewModel? editor;
    private readonly bool chooseVideoOnOpen;
    private string? pendingVideo;
    private string? pendingFingerprint;
    private MpvVideoPlayer? player;
    private (Guid SourceId, string Sha256, string Path)? openVideo;
    private double? currentTime;
    private double? rangeStart;
    private double? rangeEnd;
    private bool finiteLineLoop;
    private bool shadowing;
    private (double End, bool AutoResume)? followRange;
    private bool followPaused;
    private bool buttonPaused = true;
    private CancellationTokenSource? followResume;
    private Task positionSave = Task.CompletedTask;
    private Task videoLinkSave = Task.CompletedTask;
    private VideoDialogue[] timeline = [];
    private bool followingPlayback;
    private bool updatingSeekBar;
    private int seekBarVersion;
    private int? pendingSeek;
    private int positionVersion;
    private int positionChangesPending;
    private bool videoActionInProgress;
    private bool closing;
    private bool closeAfterSave;

    public static readonly StyledProperty<bool> ShowTranslationProperty =
        AvaloniaProperty.Register<VideoStudyWindow, bool>(nameof(ShowTranslation), true);

    public bool ShowTranslation
    {
        get => GetValue(ShowTranslationProperty);
        set => SetValue(ShowTranslationProperty, value);
    }

    internal VideoStudyWindow(Notebook notebook, SqliteLearningStore? learning, MpvRuntimeInstaller? runtime = null,
        DesktopPreferences? preferences = null, NotebookViewModel? editor = null,
        Guid? sourceId = null, Guid? dialogueId = null, bool chooseVideo = false)
    {
        notebookId = notebook.NotebookId;
        this.editor = editor;
        chooseVideoOnOpen = chooseVideo;
        this.learning = learning;
        this.runtime = runtime ?? MpvVideoPlayer.Runtime;
        this.preferences = preferences ?? DesktopPreferences.Load();
        requestedDialogue = dialogueId;
        InitializeComponent();
        PropertyChanged += OnStudyWindowPropertyChanged;
        AddHandler(PointerPressedEvent, OnStudyPointerPressed, RoutingStrategies.Tunnel);
        Transcript.AddHandler(ScrollViewer.ScrollChangedEvent, OnSubtitleViewportScrolled);
        Transcript.ContainerPrepared += OnTranscriptContainerPrepared;
        Transcript.ContainerClearing += OnTranscriptContainerClearing;
        MarkDifficult.IsVisible = learning is not null;
        Speed.Value = (decimal)this.preferences.VideoSpeed;
        RefreshVideoVolumeControl();
        Sources.ItemsSource = notebook.Sources.Count == 0
            ? [new VideoSource(Guid.Empty, notebook.Title, notebook.Media, notebook.Dialogues)]
            : notebook.Sources.Select(source => new VideoSource(source.Id, source.Title, source.Media,
                notebook.Dialogues.Where(dialogue => source.DialogueOrigins.ContainsKey(dialogue.Id)).ToArray())).ToArray();
        var sources = (VideoSource[])Sources.ItemsSource!;
        Sources.IsVisible = sources.Length > 1;
        var requestedSource = sources.FirstOrDefault(source => source.Id == sourceId &&
            (dialogueId is null || source.Dialogues.Any(dialogue => dialogue.Id == dialogueId)))
            ?? (dialogueId is { } id ? sources.FirstOrDefault(source => source.Dialogues.Any(dialogue => dialogue.Id == id)) : null);
        var recent = sourceId is null && dialogueId is null ? LocalVideoLinks.Find(notebookId) : null;
        var rememberedSource = sources.FirstOrDefault(source => source.Id == recent?.SourceId);
        unavailableSource = requestedSource is null && (sourceId is not null || dialogueId is not null);
        Sources.SelectedItem = requestedSource ?? rememberedSource ?? sources[0];
        ToolTip.SetTip(PreviousLine, ShortcutLabel("UiVideoPreviousLine", "←"));
        ToolTip.SetTip(NextLine, ShortcutLabel("UiVideoNextLine", "→"));
        ToolTip.SetTip(PlayPauseButton, ShortcutLabel("UiVideoPlay", UiStrings.Get("UiKeySpace")));
        ToolTip.SetTip(PlayOriginal, ShortcutLabel("UiPlayOriginal", "R"));
        ToolTip.SetTip(LoopLine, ShortcutLabel("UiVideoLoopLine", "L"));
        ToolTip.SetTip(FollowLine, ShortcutLabel("UiVideoFollowLine", "F"));
        ToolTip.SetTip(OpenSearch, ShortcutLabel("UiVideoSearch", "Ctrl+F"));
        Avalonia.Automation.AutomationProperties.SetName(OpenSearch, UiStrings.Get("UiVideoSearch"));
        ToolTip.SetTip(ShortcutHelp, ShortcutLabel("UiVideoShortcuts", "?"));
        Avalonia.Automation.AutomationProperties.SetName(ShortcutHelp, UiStrings.Get("UiVideoShortcuts"));
        InitializePlayerBar();
        ApplySubtitleFontSizes();
        Opened += OnStudyOpened;
        OpenVideoSettings.IsVisible = MpvRuntimeInstaller.IsSupported && FindMpv() is null;
    }

    /// <summary>List font sizes follow the subtitle size preference; the current line is one step larger (design §2.3).</summary>
    private void ApplySubtitleFontSizes()
    {
        double size = preferences.SubtitleSize;
        Resources["VideoSubtitleFontSize"] = size;
        Resources["VideoCurrentSubtitleFontSize"] = size + 1;
        Resources["VideoTranslationFontSize"] = Math.Max(12, size - 2);
    }

    private void OnPlaybackColumnSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        var minimumVideoHeight = Math.Clamp(e.NewSize.Height - 212, 72, 120);
        var column = (Grid)sender!;
        PlaybackDetails.MaxHeight = Math.Max(0, e.NewSize.Height - column.RowSpacing - minimumVideoHeight);
    }

    private void OnSourceChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (Sources.SelectedItem is not VideoSource source)
            return;
        pendingVideo = null;
        pendingFingerprint = null;
        pendingBuildRelink = null;
        StopComparison();
        StopPlayer();
        timeline = source.Dialogues.OrderBy(dialogue => dialogue.Start).Select(dialogue => new VideoDialogue(dialogue)).ToArray();
        UpdateRelinkLabel();
        ClearSubtitleSelection();
        RefreshTranscript();
        Status.Text = source.Media?.Sha256 is { Length: > 0 } ? null : UiStrings.Get("UiVideoUnverified");
        UpdateSubtitleImportActions();
        if (IsVisible && !openingInitialSource)
        {
            requestedDialogue = null;
            _ = OpenLinkedSourceAsync();
        }
    }

    private async void OnOpenVideo(object? sender, RoutedEventArgs e) => await RunVideoActionAsync(async token =>
    {
        await ChooseVideoAsync(token);
    });

    private async void OnOpenVideoSettings(object? sender, RoutedEventArgs e)
    {
        await RunVideoActionAsync(InstallVideoToolsAsync);
        // Both ways in were disabled while the dialog was open, which dropped the focus to the window.
        if (!closing && FocusManager?.GetFocusedElement() is null or TopLevel && !OpenVideoSettings.Focus())
            MoreButton.Focus();
    }

    private async Task InstallVideoToolsAsync(CancellationToken token)
    {
        await MediaRuntimeView.ShowVideoSettingsAsync(this, runtime);
        token.ThrowIfCancellationRequested();
        if (FindMpv() is null)
            return;
        OpenVideoSettings.IsVisible = false;
        Status.Text = null;
        ShowWindowToast(UiStrings.Get("UiVideoMpvInstalled"));
        if (pendingVideo is { } path)
            await OpenVideoAsync(path, token);
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;

    private string? FindMpv() => MpvVideoPlayer.FindExecutable(runtime.FindExecutable());

    private async Task RunVideoActionAsync(Func<CancellationToken, Task> action)
    {
        if (closing || videoActionInProgress)
            return;
        videoActionInProgress = true;
        RefreshRecordingControls();
        UpdateSubtitleImportActions();
        var token = lifetime.Token;
        try
        {
            await action(token);
        }
        catch (Exception ex) when (!token.IsCancellationRequested)
        {
            ShowError(ex);
        }
        catch (Exception) when (token.IsCancellationRequested)
        {
            // Closing the dialog cancels file selection and playback startup.
        }
        finally
        {
            videoActionInProgress = false;
            if (!closing)
            {
                RefreshRecordingControls();
                UpdateSubtitleImportActions();
            }
        }
    }

    private async Task OpenVideoAsync(string path, CancellationToken token)
    {
        if (Sources.SelectedItem is not VideoSource source || Surface.Handle == 0)
            return;
        if (FindMpv() is not { } executable)
        {
            ShowMissingMpv(path);
            return;
        }
        pendingVideo = null;
        OpenVideoSettings.IsVisible = false;

        MpvVideoPlayer? opened = null;
        try
        {
            // A chosen file, then this computer's linked copy, then the notebook's original video identify the expected file.
            var linked = LocalVideoLinks.Find(notebookId, source.Id);
            var expected = pendingFingerprint ??
                (linked is not null && (requestedDialogue is not null || string.Equals(linked.Path, path, StringComparison.OrdinalIgnoreCase))
                    ? linked.Sha256 : NullIfEmpty(source.Media?.Sha256));
            Status.Text = UiStrings.Get("UiVideoChecking");
            var actual = await Task.Run(() => Sha256.OfFileAsync(path, token), token);
            if (!string.IsNullOrEmpty(expected) && !string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
            {
                Status.Text = UiStrings.Get("UiVideoMismatch");
                return;
            }

            StopPlayer();
            Status.Text = UiStrings.Get("UiVideoOpening");
            opened = await MpvVideoPlayer.OpenAsync(executable, path, Surface.Handle, token);
            await positionSave;
            var target = timeline.FirstOrDefault(line => line.Dialogue.Id == requestedDialogue);
            var saved = target?.Dialogue.Range.StartMs ?? await LoadPositionAsync(source.Id, actual, token);
            await opened.CommandAsync(token, "set_property", "speed", (double?)Speed.Value ?? preferences.VideoSpeed);
            await ApplyVideoAudioAsync(opened, VideoAudio, token);
            var start = saved.GetValueOrDefault() / 1000d;
            var outsideVideo = target is not null && opened.Duration > 0 && start >= opened.Duration;
            if (start > 0 && (opened.Duration <= 0 || start < opened.Duration - (target is null ? 0.5 : 0)))
                await opened.SeekAsync(start, token);
            else
                start = 0;
            token.ThrowIfCancellationRequested();
            selectedAudioTrack = opened.AudioTracks.FirstOrDefault(track => track.Selected);
            SeekBar.IsVisible = double.IsFinite(opened.Duration) && opened.Duration > 0;
            SeekBar.Maximum = SeekBar.IsVisible ? opened.Duration : 1;
            openVideo = (source.Id, actual, path);
            UpdateRelinkLabel();
            player = opened;
            opened = null;
            var active = player;
            await LoadVideoPracticeAsync(active, actual, token);
            if (!ReferenceEquals(player, active))
                return;
            PlaybackControls.IsEnabled = true;
            currentTime = start;
            ShowPosition(TimeSpan.FromSeconds(start), active.Duration);
            if (target is not null)
                SelectLine(target.Dialogue.Id);
            requestedDialogue = null;
            pendingFingerprint = null;
            UpdateLineActions();
            UpdatePracticedProgress();
            Title = $"{UiStrings.Get("UiVideoStudy")} — {Path.GetFileName(path)}";
            Status.Text = outsideVideo ? UiStrings.Get("UiVideoOutsideDuration") :
                !string.IsNullOrEmpty(expected) ? null : UiStrings.Get("UiVideoUnverified");
            _ = FollowPlaybackAsync(active, token);
            videoLinkSave = RememberVideoAsync(new(notebookId, source.Id, path, actual));
            await videoLinkSave;
        }
        catch (FileNotFoundException ex) when (ex.InnerException is System.ComponentModel.Win32Exception)
        {
            ShowMissingMpv(path);
        }
        finally
        {
            opened?.Dispose();
        }
    }

    private void ShowMissingMpv(string path)
    {
        pendingVideo = path;
        OpenVideoSettings.IsVisible = MpvRuntimeInstaller.IsSupported;
        Status.Text = UiStrings.Get(OpenVideoSettings.IsVisible ? "UiVideoMissingMpv" : "UiVideoMpvManualSetup");
    }

    private async Task RememberVideoAsync(LocalVideoLink link)
    {
        var original = pendingBuildRelink;
        pendingBuildRelink = null;
        try
        {
            await LocalVideoLinks.RememberAsync(link);
            if (original is not null && editor is not null)
                await editor.RelinkBuildVideoAsync(original, link.Path);
        }
        catch (Exception exception)
        {
            DesktopDiagnostics.Failure(UiStrings.Get("UiVideoResumeFailed"), exception);
            if (!closing)
                ShowWindowToast(UiStrings.Get("UiVideoResumeFailed"));
        }
    }

    private async Task FollowPlaybackAsync(MpvVideoPlayer current, CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(60));
        try
        {
            while (ReferenceEquals(player, current) && await timer.WaitForNextTickAsync(token))
            {
                if (positionChangesPending > 0 || pendingSeek is not null)
                {
                    practice?.BreakContinuity();
                    continue;
                }
                var sampledVersion = positionVersion;
                var seconds = await current.PositionAsync(token);
                var paused = await current.IsPausedAsync(token);
                if (!ReferenceEquals(player, current))
                    return;
                // A seek can start and finish while these IPC replies are in flight.
                if (sampledVersion != positionVersion || positionChangesPending > 0 || pendingSeek is not null)
                {
                    practice?.BreakContinuity();
                    continue;
                }

                RefreshPlaybackButton(paused);
                FollowPractice(seconds, paused);
                if (seconds is not { } played || !double.IsFinite(played) || played < 0)
                    continue;
                currentTime = played;
                ShowPosition(TimeSpan.FromSeconds(played), current.Duration);
                await UpdateSubtitleOverlayAsync(current, played, token);
                if (followRange is { } range && played >= range.End)
                {
                    await RunPlaybackActionAsync(async (activePlayer, actionToken) =>
                    {
                        if (sampledVersion != positionVersion || pendingSeek is not null || followRange != range)
                            return;
                        followRange = null;
                        await activePlayer.CommandAsync(actionToken, "set_property", "pause", true);
                        followPaused = true;
                        originalFinished?.TrySetResult(true);
                        if (!range.AutoResume || IsRecordingLine)
                            SetRangeStatus(UiStrings.Get("UiVideoFollowReady"));
                        else
                            _ = ResumeAfterFollowPauseAsync(activePlayer, actionToken);
                    });
                    continue;
                }

                if (followPaused || IsRecordingLine || pickingSubtitleLoop || CardQuote is not null ||
                    FocusManager?.GetFocusedElement() is SubtitleTextBlock { IsSelectingWithPointer: true })
                    continue;
                var position = TimeSpan.FromSeconds(played);
                var active = Array.FindLast(timeline, line => line.Dialogue.Start <= position && position < line.Dialogue.End);
                if (active is null || (Transcript.SelectedItem as VideoDialogue)?.Dialogue.Id == active.Dialogue.Id)
                    continue;

                // While searching, the highlight follows playback but the list stays where the learner scrolled.
                SelectLine(active.Dialogue.Id, scroll: !SearchOpen);
            }
        }
        catch (Exception ex)
        {
            if (ReferenceEquals(player, current) && !token.IsCancellationRequested)
            {
                StopPlayer();
                ShowError(ex);
            }
        }
    }

    private async void OnDialogueSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.Source, Transcript))
            return;
        ClearSubtitleSelection();
        if (!followingPlayback)
            StopComparison();
        UpdateLineActions();
        PlaceLineTools();
        if (!followingPlayback && Transcript.SelectedItem is VideoDialogue line)
        {
            if (pickingSubtitleLoop)
                return;
            if (player is not null)
                await JumpAsync(line);
            else
                requestedDialogue = line.Dialogue.Id;
        }
    }

    private async void OnPlayPause(object? sender, RoutedEventArgs e) => await TogglePauseAsync();

    private async void OnPreviousLine(object? sender, RoutedEventArgs e) => await MoveLineAsync(forward: false);

    private async void OnNextLine(object? sender, RoutedEventArgs e) => await MoveLineAsync(forward: true);

    private Task MoveLineAsync(bool forward)
    {
        var selectedId = (Transcript.SelectedItem as VideoDialogue)?.Dialogue.Id;
        var index = Array.FindIndex(timeline, item => item.Dialogue.Id == selectedId);
        var reference = currentTime ?? 0;
        var line = index >= 0 ? timeline.ElementAtOrDefault(index + (forward ? 1 : -1))
            : forward ? Array.Find(timeline, item => item.Dialogue.Start.TotalSeconds >= reference)
            : Array.FindLast(timeline, item => item.Dialogue.Start.TotalSeconds < reference);
        if (line is null)
            return Task.CompletedTask;
        SelectLine(line.Dialogue.Id);
        return JumpAsync(line);
    }

    private void RefreshPlaybackButton(bool paused)
    {
        if (buttonPaused == paused)
            return;
        buttonPaused = paused;
        var label = UiStrings.Get(paused ? "UiVideoPlay" : "UiVideoPause");
        PlayPauseIcon.Data = (Avalonia.Media.Geometry?)this.FindResource(paused ? "IconPlay" : "IconPause");
        Avalonia.Automation.AutomationProperties.SetName(PlayPauseButton, label);
        ToolTip.SetTip(PlayPauseButton, $"{label} ({UiStrings.Get("UiKeySpace")})");
    }

    private Task TogglePauseAsync() => RunPlaybackActionAsync(async (current, token) =>
    {
        if (comparison is not null)
            followRange = null;
        StopComparison();
        if (followPaused)
        {
            CancelFollowResume();
            UpdateRangeUi();
        }
        await current.CommandAsync(token, "cycle", "pause");
        RefreshPlaybackButton(await current.IsPausedAsync(token));
    }, changesPosition: true);

    private async Task ResumeAfterFollowPauseAsync(MpvVideoPlayer current, CancellationToken token)
    {
        using var pending = CancellationTokenSource.CreateLinkedTokenSource(token);
        followResume = pending;
        var seconds = preferences.FollowPauseSeconds;
        SetRangeStatus(string.Format(UiStrings.Get(seconds == 1 ? "UiFollowResumingOneSecond" : "UiFollowResumingSeconds"), seconds));
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(seconds), pending.Token);
            await RunPlaybackActionAsync(async (active, actionToken) =>
            {
                if (!ReferenceEquals(active, current) || !ReferenceEquals(followResume, pending))
                    return;
                followResume = null;
                await active.CommandAsync(actionToken, "set_property", "pause", false);
                followPaused = false;
                UpdateRangeUi();
            });
        }
        catch (OperationCanceledException) when (pending.IsCancellationRequested) { }
        finally
        {
            if (ReferenceEquals(followResume, pending))
                followResume = null;
        }
    }

    private void CancelFollowResume()
    {
        var pending = followResume;
        followResume = null;
        followPaused = false;
        pending?.Cancel();
    }

    private void ShowPosition(TimeSpan position, double duration)
    {
        ShowPlaybackTime(position, duration);
        updatingSeekBar = true;
        SeekBar.Value = position.TotalSeconds;
        updatingSeekBar = false;
    }

    private void ShowPlaybackTime(TimeSpan position, double duration)
    {
        var elapsed = VideoDialogue.FormatTimestamp(position);
        PlaybackPosition.Text = double.IsFinite(duration) && duration > 0
            ? $"{elapsed} / {VideoDialogue.FormatTimestamp(TimeSpan.FromSeconds(duration))}"
            : elapsed;
    }

    private async void OnSeekBarChanged(object? sender, RoutedEventArgs e)
    {
        if (player is not { } current || updatingSeekBar)
            return;

        var version = ++seekBarVersion;
        pendingSeek = version;
        var seconds = SeekBar.Value;
        ShowPlaybackTime(TimeSpan.FromSeconds(seconds), current.Duration);
        await Task.Delay(120);
        if (pendingSeek != version)
            return;
        await SeekAsync(seconds);
        if (pendingSeek == version)
            pendingSeek = null;
    }

    private async void OnSpeedChanged(object? sender, NumericUpDownValueChangedEventArgs e)
    {
        if (e.NewValue is { } speed)
            await RunCommandAsync("set_property", "speed", (double)speed);
        else
            ((NumericUpDown)sender!).Value = e.OldValue ?? (decimal)preferences.VideoSpeed;
    }

    private async void OnLoopLine(object? sender, RoutedEventArgs e) => await ToggleLineLoopAsync();

    private async void OnFollowLine(object? sender, RoutedEventArgs e) => await ToggleFollowLineAsync();

    private bool IsLoopingLine => rangeStart.HasValue && lastLoopCue is null && !pickingSubtitleLoop;

    private bool IsFollowingLine => shadowing && (followRange is not null || followPaused);

    /// <summary>循環 (L) and 跟讀 (F) are toggles: a second press clears the range and keeps playing.</summary>
    private async Task ToggleLineLoopAsync()
    {
        StopComparison();
        if (IsLoopingLine)
            await RunPlaybackActionAsync(ClearRangeAsync, changesPosition: true);
        else
            await PlayLineAsync(loop: true);
    }

    private async Task ToggleFollowLineAsync()
    {
        StopComparison();
        if (IsFollowingLine)
            await RunPlaybackActionAsync(ClearRangeAsync, changesPosition: true);
        else
            await PlayLineAsync(loop: false);
    }

    private void RefreshLineToolStates()
    {
        SetToolLabel(LoopLine, UiStrings.Get("UiVideoLoopLine"), IsLoopingLine, ShortcutLabel("UiVideoLoopLine", "L"));
        SetToolLabel(FollowLine, UiStrings.Get("UiVideoFollowLine"), IsFollowingLine, ShortcutLabel("UiVideoFollowLine", "F"));
    }

    private Task PlayLineAsync(bool loop, bool autoResume = true) => RunPlaybackActionAsync(async (current, token) =>
    {
        if (Transcript.SelectedItem is not VideoDialogue line)
            return;
        var start = line.Dialogue.Start.TotalSeconds;
        var end = current.Duration > 0 ? Math.Min(current.Duration, line.Dialogue.End.TotalSeconds) : line.Dialogue.End.TotalSeconds;
        if (end <= start)
        {
            UpdateRangeUi("UiVideoOutsideDuration");
            originalFinished?.TrySetResult(false);
            return;
        }

        ResetSubtitleLoop();
        await current.CommandAsync(token, "set_property", "pause", true);
        CancelFollowResume();
        await current.SetLoopAsync(loop ? start : null, loop ? end : null, token, loop ? preferences.SentencePlayCount : 0);
        await current.SeekAsync(start, token);
        rangeStart = loop ? start : null;
        rangeEnd = loop ? end : null;
        finiteLineLoop = loop && preferences.SentencePlayCount > 0;
        followRange = loop ? null : (end, autoResume && preferences.FollowPauseSeconds > 0);
        shadowing = !loop && autoResume;
        UpdateRangeUi(loop ? "UiVideoLooping" : "UiVideoFollowing", start, end);
        MarkPracticed(line);
        await current.CommandAsync(token, "set_property", "pause", false);
    }, changesPosition: true);

    private async void OnClearRange(object? sender, RoutedEventArgs e)
    {
        StopComparison();
        await RunPlaybackActionAsync(ClearRangeAsync, changesPosition: true);
    }

    private async Task ClearRangeAsync(MpvVideoPlayer current, CancellationToken token)
    {
        ResetSubtitleLoop();
        CancelFollowResume();
        if (rangeStart.HasValue)
            await current.SetLoopAsync(null, null, token);
        rangeStart = rangeEnd = null;
        finiteLineLoop = false;
        followRange = null;
        shadowing = false;
        UpdateRangeUi();
    }

    private void UpdateRangeUi(string? label = null, params double[] times)
    {
        UpdateLoopTrack();
        SetRangeStatus(label is null ? null : string.Format(UiStrings.Get(label),
            times.Select(seconds => (object)VideoDialogue.FormatTimestamp(TimeSpan.FromSeconds(seconds))).ToArray()));
    }

    private void SetRangeStatus(string? message)
    {
        ClearRange.IsEnabled = ClearRange.IsVisible = rangeStart.HasValue;
        // Multi-line loops explain themselves in the banner above the subtitles.
        RangeStatus.Text = pickingSubtitleLoop || lastLoopCue is not null ? null : message;
        RefreshLineToolStates();
    }

    private Task JumpAsync(VideoDialogue line) => SeekAsync(line.Dialogue.Start.TotalSeconds);

    private Task SeekAsync(double seconds) => RunPlaybackActionAsync(async (current, token) =>
    {
        StopComparison();
        if (current.Duration > 0 && seconds > current.Duration)
        {
            UpdateRangeUi("UiVideoOutsideDuration");
            return;
        }

        var interruptedLoop = rangeEnd.HasValue;
        if (interruptedLoop || !rangeStart.HasValue)
            await ClearRangeAsync(current, token);
        await current.SeekAsync(seconds, token, interruptedLoop);
    }, changesPosition: true);

    private Task RunCommandAsync(params object[] args) =>
        RunPlaybackActionAsync((current, token) => current.CommandAsync(token, args), changesPosition: true);

    private async Task RunPlaybackActionAsync(Func<MpvVideoPlayer, CancellationToken, Task> action, bool changesPosition = false)
    {
        if (player is not { } current)
            return;
        var token = lifetime.Token;
        if (changesPosition)
        {
            practice?.BreakContinuity();
            positionVersion++;
            positionChangesPending++;
        }
        await playbackActions.WaitAsync();
        try
        {
            if (ReferenceEquals(player, current))
                await action(current, token);
        }
        catch (Exception ex)
        {
            if (ReferenceEquals(player, current))
            {
                StopPlayer();
                ShowError(ex);
            }
        }
        finally
        {
            playbackActions.Release();
            if (changesPosition)
                positionChangesPending--;
        }
    }

    private void StopPlayer()
    {
        CancelFollowResume();
        StopComparison();
        var current = player;
        player = null;
        StopPractice();
        current?.Dispose();
        if (openVideo is { } video && currentTime is { } seconds)
            positionSave = SavePositionAsync(positionSave, video.SourceId, video.Sha256, (long)Math.Round(seconds * 1000));
        openVideo = null;
        currentTime = rangeStart = rangeEnd = null;
        finiteLineLoop = false;
        followRange = null;
        ResetSubtitleLoop();
        pendingSeek = null;
        PlaybackControls.IsEnabled = false;
        RefreshPlaybackButton(paused: true);
        selectedAudioTrack = null;
        overlayText = null;
        PlaybackPosition.Text = null;
        Transcript.SelectedItem = null;
        UpdateLineActions();
        UpdateRangeUi();
        UpdateSubtitleImportActions();
        UpdatePracticedProgress();
    }

    private async Task<long?> LoadPositionAsync(Guid source, string sha256, CancellationToken token)
    {
        if (learning is null)
            return null;
        try
        {
            return await Task.Run(() => learning.LoadVideoPositionAsync(notebookId, source, sha256, token), token);
        }
        catch (Exception ex) when (!token.IsCancellationRequested)
        {
            DesktopDiagnostics.Failure(UiStrings.Get("UiVideoResumeFailed"), ex);
            return null;
        }
    }

    private async Task SavePositionAsync(Task previous, Guid source, string sha256, long positionMs)
    {
        if (learning is null)
            return;
        try
        {
            await previous;
            await Task.Run(() => learning.SaveVideoPositionAsync(notebookId, source, sha256, positionMs));
        }
        catch (Exception ex)
        {
            DesktopDiagnostics.Failure(UiStrings.Get("UiVideoResumeFailed"), ex);
        }
    }

    private void ShowError(Exception exception)
    {
        Status.Text = exception is OperationCanceledException ? UiStrings.Get("UiVideoTimeout")
            : $"{UiStrings.Get("UiVideoFailed")} {UiStrings.ErrorDetail(exception)}";
        DesktopDiagnostics.Failure(Status.Text, exception);
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || closeAfterSave)
            return;
        if (closing)
        {
            e.Cancel = true;
            return;
        }
        closing = true;
        ClearSubtitleSelection();
        CancelRecording();
        lifetime.Cancel();
        StopPlayer();
        if (!positionSave.IsCompleted || !videoLinkSave.IsCompleted || !practiceWrite.IsCompleted)
        {
            e.Cancel = true;
            _ = CloseAfterSaveAsync();
        }
    }

    private async Task CloseAfterSaveAsync()
    {
        await Task.WhenAll(positionSave, videoLinkSave, practiceWrite);
        closeAfterSave = true;
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        recording.Dispose();
        recordingPlayer.Dispose();
        lifetime.Dispose();
        base.OnClosed(e);
    }

    private sealed record VideoSource(Guid Id, string Title, MediaItem? Media, IReadOnlyList<Dialogue> Dialogues)
    {
        public override string ToString() => Title;
    }
}

/// <summary>A subtitle row; the flags drive the three list markings (design §2.3).</summary>
internal sealed record VideoDialogue(Dialogue Dialogue, string? LoopMarker = null, bool InLoop = false, bool IsLoopEdge = false,
    string? Query = null, bool IsHit = false)
{
    public bool HasLoopMarker => LoopMarker is not null;
    public string Timestamp => FormatTimestamp(Dialogue.Start);
    public string Original => Dialogue.OriginalText;
    public string? Translation => Dialogue.Translation;

    // List items use this as their accessible name.
    public override string ToString() => Translation is null ? $"{Timestamp} {Original}" : $"{Timestamp} {Original} {Translation}";

    /// <summary>mm:ss, or h:mm:ss past the first hour (design §3).</summary>
    internal static string FormatTimestamp(TimeSpan position) => position.TotalHours >= 1
        ? $"{(int)position.TotalHours}:{position.Minutes:00}:{position.Seconds:00}"
        : $"{position.Minutes:00}:{position.Seconds:00}";
}

internal sealed class VideoSurface : NativeControlHost
{
    internal nint Handle { get; private set; }

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        var control = base.CreateNativeControlCore(parent);
        Handle = control.Handle;
        return control;
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        Handle = 0;
        base.DestroyNativeControlCore(control);
    }
}
