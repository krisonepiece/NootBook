using System.Security.Cryptography;
using NootBook.Desktop.Services;
using NootBook.Desktop.Views;
using NootBook.Infrastructure.Media;
using NootBook.Tests.Fakes;

namespace NootBook.Tests.Desktop;

public sealed class VoiceInstallTests : IAsyncDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nootbook-voices-");
    private readonly LoopbackDownloadServer server = new();

    [Fact]
    public async Task InstallsAVerifiedVoice()
    {
        var model = await PiperVoiceCatalog.InstallAsync(Voice("ok"), null, CancellationToken.None, root.FullName);

        Assert.True(LocalSpeechSettings.HasModelFiles(model));
        Assert.Equal(["en_US-test-low"], Entries());
    }

    [Theory]
    [InlineData("stall", typeof(TimeoutException))]
    [InlineData("drop", typeof(HttpRequestException))]
    [InlineData("wrong", typeof(InvalidDataException))]
    public async Task FailedDownloadReportsTheCauseAndLeavesNothing(string fault, Type expected)
    {
        var install = PiperVoiceCatalog.InstallAsync(Voice(fault), null, CancellationToken.None, root.FullName,
            // Only the stall may run into the limit; on a busy machine a short one would hide the other causes.
            fault == "stall" ? TimeSpan.FromMilliseconds(300) : null);

        await Assert.ThrowsAsync(expected, () => install.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Empty(Entries());
    }

    [Fact]
    public async Task CancelledDownloadLeavesNothingAndCanBeRetried()
    {
        var voice = Voice("stall-once");
        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PiperVoiceCatalog.InstallAsync(voice,
            new InlineProgress<double>(percent => { if (percent > 0) cancel.Cancel(); }), cancel.Token, root.FullName));
        Assert.Empty(Entries());

        Assert.True(LocalSpeechSettings.HasModelFiles(
            await PiperVoiceCatalog.InstallAsync(voice, null, CancellationToken.None, root.FullName)));
    }

    [Fact]
    public void DownloadFailuresAreExplainedInTheInterfaceLanguage()
    {
        Assert.Equal(UiStrings.Get("UiInstallReasonStalled"), UiStrings.DownloadFailureReason(new TimeoutException()));
        Assert.Equal(UiStrings.Get("UiInstallReasonStalled"),
            UiStrings.DownloadFailureReason(new TaskCanceledException("timed out", new TimeoutException())));
        Assert.Equal(UiStrings.Get("UiInstallReasonNetwork"), UiStrings.DownloadFailureReason(new HttpRequestException()));
        Assert.Equal(UiStrings.Get("UiInstallReasonVerification"), UiStrings.DownloadFailureReason(new InvalidDataException()));
        Assert.Equal(UiStrings.Get("UiInstallReasonFileAccess"), UiStrings.DownloadFailureReason(new IOException()));
        Assert.Contains("details", UiStrings.DownloadFailureReason(new InvalidOperationException("details")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task MissingVoiceIsExplainedInTheInterfaceLanguage()
    {
        var missing = Path.Combine(root.FullName, "missing.onnx");

        Assert.Equal("UiSpeechVoiceMissing",
            Assert.Throws<UiException>(() => LocalSpeechSettings.CreateEngine(new(null, null))).Key);
        Assert.Equal("UiSpeechModelFilesMissing",
            Assert.Throws<UiException>(() => LocalSpeechSettings.CreateEngine(new(null, missing))).Key);
        Assert.Equal("UiSpeechModelFilesMissing", (await Assert.ThrowsAsync<UiException>(() =>
            new LocalSpeechSettings().SelectVoiceAsync("en-US", missing, CancellationToken.None))).Key);
    }

    [Fact]
    public void SubtitleFailuresAreExplainedInTheInterfaceLanguage()
    {
        Assert.Equal(UiStrings.Get("UiInstallReasonNetwork"), LocalSubtitleDialog.FailureReason(new HttpRequestException(), downloading: true));
        Assert.Equal(UiStrings.Get("UiInstallReasonVerification"), LocalSubtitleDialog.FailureReason(new InvalidDataException(), downloading: true));
        Assert.Equal(UiStrings.Get("UiSubtitleNoSpeech"), LocalSubtitleDialog.FailureReason(new InvalidDataException(), downloading: false));
        Assert.Equal(UiStrings.Get("UiSubtitleUnsupported"),
            LocalSubtitleDialog.FailureReason(new PlatformNotSupportedException(), downloading: true));
        Assert.Equal(UiStrings.Get("UiSubtitleNeedsVisualCpp"), LocalSubtitleDialog.FailureReason(
            new LocalSubtitleTranscriber.MissingVisualCppException(new IOException()), downloading: true));
        Assert.Equal("ffmpeg exited 1", LocalSubtitleDialog.FailureReason(new InvalidOperationException("ffmpeg exited 1"), downloading: false));
    }

    // An absolute address replaces the catalog's base address.
    private PiperVoice Voice(string fault)
    {
        var hash = Convert.ToHexString(MD5.HashData(server.Body));
        return new("en_US-test-low", "en-US", "English", server.Url(fault), server.Url("ok"),
            server.Body.Length, server.Body.Length, hash, hash);
    }

    private string[] Entries() => root.EnumerateFileSystemInfos().Select(entry => entry.Name).ToArray();

    public async ValueTask DisposeAsync()
    {
        await server.DisposeAsync();
        root.Delete(recursive: true);
    }
}
