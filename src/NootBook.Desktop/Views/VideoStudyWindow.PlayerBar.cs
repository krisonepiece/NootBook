using System.Globalization;
using System.Text;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using NootBook.Desktop.Services;
using NootBook.Infrastructure.Media;

namespace NootBook.Desktop.Views;

internal partial class VideoStudyWindow
{
    private static readonly decimal[] SpeedPresets = [0.5m, 0.6m, 0.7m, 0.8m, 0.9m, 1.0m, 1.1m, 1.25m, 1.5m, 2.0m];
    private readonly HashSet<Guid> practicedLines = [];
    private DispatcherTimer? windowToastTimer;
    private MpvAudioTrack? selectedAudioTrack;
    private string subtitleMode = "bilingual";
    private string? overlayText;
    private bool hasVideoLink;

    private MenuFlyout SpeedMenu => (MenuFlyout)SpeedButton.Flyout!;

    private MenuFlyout MoreMenu => (MenuFlyout)MoreButton.Flyout!;

    private void InitializePlayerBar()
    {
        foreach (var preset in SpeedPresets)
        {
            var item = new MenuItem
            {
                Header = preset.ToString("0.0#", CultureInfo.InvariantCulture) + "×",
                Tag = preset, ToggleType = MenuItemToggleType.Radio, GroupName = "VideoSpeed",
            };
            item.Click += OnSpeedPreset;
            SpeedMenu.Items.Add(item);
        }
        SpeedMenu.Opening += (_, _) =>
        {
            foreach (var item in SpeedMenu.Items.OfType<MenuItem>())
                item.IsChecked = item.Tag is decimal speed && speed == Speed.Value;
        };
        // An empty MenuFlyout does not open, so the items exist up front and are rebuilt on each opening.
        BuildMoreMenu();
        MoreMenu.Opening += (_, _) => BuildMoreMenu();
        RefreshSubtitleModeLabel();
    }

    private void OnSpeedPreset(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: decimal speed })
            Speed.Value = Math.Clamp(speed, Speed.Minimum, Speed.Maximum);
    }

    /// <summary>音軌, 重新連結影片 and 影片學習設定 live in the ⋯ menu (redesign.md 影片學習視窗).</summary>
    private void BuildMoreMenu()
    {
        MoreMenu.Items.Clear();
        var enabled = !IsRecordingLine && !videoActionInProgress;
        if (player is { AudioTracks.Count: > 1 } current && PlaybackControls.IsEnabled)
        {
            var tracks = MenuItems.Create(this, UiStrings.Get("UiVideoAudioTrack"), selectedAudioTrack?.ToString(), "IconHeadphones");
            foreach (var track in current.AudioTracks)
            {
                var item = new MenuItem
                {
                    Header = track.ToString(), ToggleType = MenuItemToggleType.Radio, GroupName = "VideoAudioTrack",
                    IsChecked = track.Id == selectedAudioTrack?.Id,
                };
                item.Click += async (_, _) =>
                {
                    selectedAudioTrack = track;
                    await RunCommandAsync("set_property", "aid", track.Id);
                };
                tracks.Items.Add(item);
            }
            MoreMenu.Items.Add(tracks);
        }

        var relink = MenuItems.Create(this, UiStrings.Get(hasVideoLink ? "UiVideoRelink" : "UiVideoChoose"),
            hasVideoLink ? UiStrings.Get("UiVideoRelinkHint") : null, hasVideoLink ? "IconVideoRelink" : "IconFolderOpen");
        relink.IsEnabled = enabled;
        relink.Click += OnOpenVideo;
        MoreMenu.Items.Add(relink);

        var settings = MenuItems.Create(this, UiStrings.Get("UiOpenVideoStudySettings"), null, "IconSettings");
        settings.IsEnabled = enabled && MpvRuntimeInstaller.IsSupported;
        settings.Click += OnOpenVideoSettings;
        MoreMenu.Items.Add(settings);
    }

    private void OnSubtitleModeChanged(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string mode })
            return;
        subtitleMode = mode;
        // 隱藏 keeps both texts in the list but blurs every line except the current one.
        ShowTranslation = mode != "original";
        Transcript.Classes.Set("hiddenSubtitles", mode == "hidden");
        RefreshSubtitleModeLabel();
        overlayText = null;
        if (player is { } current && currentTime is { } seconds)
            _ = UpdateSubtitleOverlayAsync(current, seconds, lifetime.Token);
    }

    private void RefreshSubtitleModeLabel()
    {
        ModeOriginal.IsChecked = subtitleMode == "original";
        ModeBilingual.IsChecked = subtitleMode == "bilingual";
        ModeHidden.IsChecked = subtitleMode == "hidden";
        var mode = UiStrings.Get(subtitleMode switch
        {
            "original" => "UiVideoOriginalOnly",
            "hidden" => "UiVideoHideSubtitles",
            _ => "UiVideoBilingual",
        });
        var label = $"{UiStrings.Get("UiVideoSubtitleMode")}: {mode}";
        ToolTip.SetTip(SubtitleModeButton, label);
        AutomationProperties.SetName(SubtitleModeButton, label);
    }

    /// <summary>
    /// mpv draws into its own native window, which Avalonia content cannot cover, so the on-video subtitle is an mpv
    /// OSD overlay (ASS text) that follows the subtitle mode.
    /// </summary>
    private async Task UpdateSubtitleOverlayAsync(MpvVideoPlayer current, double seconds, CancellationToken token)
    {
        var position = TimeSpan.FromSeconds(seconds);
        var line = Array.FindLast(timeline, item => item.Dialogue.Start <= position && position < item.Dialogue.End);
        // OSD units are the video surface's device pixels, so the text keeps the design size (16–24px, 2% of the window).
        var scale = RenderScaling;
        var height = Math.Max(1, (int)Math.Round(Surface.Bounds.Height * scale));
        var size = Math.Clamp(Bounds.Width * 0.02, 16, 24) * scale;
        var translationSize = Math.Clamp(Bounds.Width * 0.015, 13, 18) * scale;
        var text = line is null || subtitleMode == "hidden" ? "" : OverlayAss(line, subtitleMode == "bilingual", size, translationSize);
        var key = $"{height}|{text}";
        if (key == overlayText)
            return;
        overlayText = key;
        try
        {
            await current.CommandAsync(token, "osd-overlay", 1, text.Length == 0 ? "none" : "ass-events", text, 0, height);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The overlay is a convenience; if the player rejects it, playback and the subtitle list still work.
            DesktopDiagnostics.Failure("Video subtitle overlay failed.", exception);
        }
    }

    private static string OverlayAss(VideoDialogue line, bool bilingual, double size, double translationSize)
    {
        var original = size.ToString("0", CultureInfo.InvariantCulture);
        var translation = translationSize.ToString("0", CultureInfo.InvariantCulture);
        var outline = Math.Max(1.5, size / 12).ToString("0.#", CultureInfo.InvariantCulture);
        var text = new StringBuilder(@"{\an2\fs").Append(original).Append(@"\b1\bord").Append(outline)
            .Append(@"\shad0\3c&H101010&\1c&HFFFFFF&}");
        text.Append(EscapeAss(line.Original));
        if (bilingual && !string.IsNullOrWhiteSpace(line.Translation))
            text.Append(@"\N{\fs").Append(translation).Append(@"\b0\1c&HE6E6E6&}").Append(EscapeAss(line.Translation));
        return text.ToString();
    }

    // A backslash followed by a word joiner is shown literally; braces would otherwise start override tags.
    private static string EscapeAss(string text) => text.Trim()
        .Replace(@"\", "\\⁠").Replace("{", @"\{").Replace("}", @"\}")
        .Replace("\r\n", @"\N").Replace("\n", @"\N");

    /// <summary>「已練 3 / 30 句」 in the window header: lines replayed, looped, shadowed or recorded.</summary>
    private void UpdatePracticedProgress()
    {
        if (timeline.Length == 0)
        {
            PracticedProgress.IsVisible = false;
            return;
        }
        var practiced = timeline.Count(line => practicedLines.Contains(line.Dialogue.Id) ||
            File.Exists(recording.GetPath(notebookId, line.Dialogue.Id)));
        PracticedText.Text = string.Format(UiStrings.Get("UiVideoPracticedLines"), practiced, timeline.Length);
        PracticedBar.Value = (double)practiced / timeline.Length;
        PracticedProgress.IsVisible = true;
    }

    private void MarkPracticed(VideoDialogue line)
    {
        if (practicedLines.Add(line.Dialogue.Id))
            UpdatePracticedProgress();
    }

    /// <summary>A short notification over the subtitle pane; the main window's toasts sit behind this modal window.</summary>
    private void ShowWindowToast(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || closing)
            return;
        WindowToastText.Text = text;
        WindowToast.Classes.Add("shown");
        if (windowToastTimer is null)
        {
            windowToastTimer = new DispatcherTimer();
            windowToastTimer.Tick += (_, _) =>
            {
                windowToastTimer.Stop();
                WindowToast.Classes.Remove("shown");
            };
        }
        windowToastTimer.Stop();
        windowToastTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(text.Length * 60, 4000, 10000));
        windowToastTimer.Start();
    }

    /// <summary>Icon-only tool buttons carry their changing label as tooltip and accessible name; on = accent-soft.</summary>
    private static void SetToolLabel(Button button, string label, bool active = false, string? tip = null)
    {
        AutomationProperties.SetName(button, label);
        ToolTip.SetTip(button, tip ?? label);
        button.Classes.Set("pressed", active);
    }
}
