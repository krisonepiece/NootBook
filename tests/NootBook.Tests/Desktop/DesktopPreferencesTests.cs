using NootBook.Desktop.Services;

namespace NootBook.Tests.Desktop;

public sealed class DesktopPreferencesTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "nootbook-preferences-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task UpdateAsync_KeepsLegacyAndOtherTabValues()
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "desktop-settings.json");
        await File.WriteAllTextAsync(path, """{"language":"en","theme":"dark","accent":"#123456"}""");
        var defaults = DesktopPreferences.Load(path);
        Assert.Equal(1, defaults.VideoSpeed);
        Assert.Equal(16, defaults.SubtitleSize);
        Assert.Equal(0, defaults.SentencePlayCount);
        Assert.Equal(0, defaults.FollowPauseSeconds);
        Assert.Equal(1, defaults.SpeechSpeed);
        Assert.Equal(100, defaults.AudioPaddingMs);
        Assert.Equal(5, defaults.AlignmentWindowSeconds);
        Assert.True(defaults.CheckUpdatesOnStartup);

        await Task.WhenAll(
            DesktopPreferences.UpdateAsync(saved => saved with { VideoSpeed = 1.25, SubtitleSize = 24, SentencePlayCount = 3,
                FollowPauseSeconds = 2 }, path),
            DesktopPreferences.UpdateAsync(saved => saved with { SpeechSpeed = 0.8, CheckUpdatesOnStartup = false }, path),
            DesktopPreferences.UpdateAsync(saved => saved with { AudioPaddingMs = 300, AlignmentWindowSeconds = 8 }, path));
        var updated = DesktopPreferences.Load(path);
        Assert.Equal(defaults with { VideoSpeed = 1.25, SubtitleSize = 24, SentencePlayCount = 3, FollowPauseSeconds = 2,
            SpeechSpeed = 0.8, AudioPaddingMs = 300, AlignmentWindowSeconds = 8, CheckUpdatesOnStartup = false }, updated);
    }


    public void Dispose()
    {
        if (Directory.Exists(root))
            Directory.Delete(root, recursive: true);
    }
}
