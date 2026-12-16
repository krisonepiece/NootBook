using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using NootBook.Desktop.Services;

namespace NootBook.Desktop.Views;

internal partial class VideoStudyWindow
{
    private bool videoMuted;
    private bool videoAudioUpdatePending;
    private double lastAudibleVolume = 100;

    private (double Volume, bool Muted) VideoAudio => (VideoVolume.Value, videoMuted);

    private async void OnVideoMute(object? sender, RoutedEventArgs e)
    {
        if (VideoVolume.Value == 0)
        {
            VideoVolume.Value = lastAudibleVolume;
            return;
        }

        videoMuted = !videoMuted;
        RefreshVideoVolumeControl();
        await UpdateVideoAudioAsync();
    }

    private async void OnVideoVolumeChanged(object? sender, RoutedEventArgs e)
    {
        if (VideoVolume is null || VideoMute is null || VideoVolumeIcon is null || VideoMuteIcon is null || VideoVolumeButton is null)
            return;

        if (VideoVolume.Value > 0)
            lastAudibleVolume = VideoVolume.Value;
        videoMuted = false;
        RefreshVideoVolumeControl();
        await UpdateVideoAudioAsync();
    }

    private void RefreshVideoVolumeControl()
    {
        var silent = videoMuted || VideoVolume.Value == 0;
        var label = UiStrings.Get(silent ? "UiVideoUnmute" : "UiVideoMute");
        var icon = (Geometry?)this.FindResource(silent ? "IconVideoSpeakerMuted" : "IconVideoSpeaker");
        VideoVolumeIcon.Data = VideoMuteIcon.Data = icon;
        AutomationProperties.SetName(VideoMute, label);
        ToolTip.SetTip(VideoMute, label);
        var volume = $"{UiStrings.Get("UiVideoVolume")} {VideoVolume.Value:0}" + (silent ? $" · {UiStrings.Get("UiVideoMuted")}" : "");
        ToolTip.SetTip(VideoVolumeButton, volume);
        AutomationProperties.SetName(VideoVolumeButton, volume);
    }

    private async Task UpdateVideoAudioAsync()
    {
        if (videoAudioUpdatePending)
            return;

        videoAudioUpdatePending = true;
        try
        {
            // Keep at most one pending update while the slider is being dragged.
            while (player is { } active && PlaybackControls.IsEnabled)
            {
                var audio = VideoAudio;
                await RunPlaybackActionAsync((current, token) => ApplyVideoAudioAsync(current, audio, token));
                if (ReferenceEquals(player, active) && audio == VideoAudio)
                    break;
            }
        }
        finally
        {
            videoAudioUpdatePending = false;
        }
    }

    private static async Task ApplyVideoAudioAsync(MpvVideoPlayer player, (double Volume, bool Muted) audio,
        CancellationToken token)
    {
        await player.CommandAsync(token, "set_property", "volume", audio.Volume);
        await player.CommandAsync(token, "set_property", "mute", audio.Muted);
    }
}
