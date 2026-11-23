using NootBook.Infrastructure.Media;

namespace NootBook.Tests.Infrastructure;

public sealed class LocalSubtitleTranscriberTests
{
    [Theory]
    [InlineData(null, "auto")]
    [InlineData("und", "auto")]
    [InlineData("yue-Hant-HK", "auto")]
    [InlineData("zh-Hant-TW", "zh")]
    [InlineData("pt-BR", "pt")]
    [InlineData("haw-US", "haw")]
    [InlineData("jv", "jw")]
    public void ResolvesNotebookLanguageForTheInstalledModel(string? language, string expected) =>
        Assert.Equal(expected, LocalSubtitleTranscriber.ResolveLanguage(language));

    [Theory]
    [InlineData("")]
    [InlineData(" \r\n ")]
    [InlineData("\uFEFF\r\n")]
    [InlineData("1\n00:00:00,000 --> 00:00:05,000\n[BLANK_AUDIO]\n")]
    public void RejectsEmptyTranscription(string output) =>
        Assert.Throws<InvalidDataException>(() => LocalSubtitleTranscriber.ParseOutput(output));

    [Fact]
    public void ReadsGeneratedTimestampAndText()
    {
        var cue = Assert.Single(LocalSubtitleTranscriber.ParseOutput(
            "1\n00:00:00,000 --> 00:00:01,520\n[BLANK_AUDIO]\n\n2\n00:00:01,520 --> 00:00:03,760\nこんにちは\n"));
        Assert.Equal(TimeSpan.FromMilliseconds(1520), cue.Start);
        Assert.Equal(TimeSpan.FromMilliseconds(3760), cue.End);
        Assert.Equal("こんにちは", cue.Text);
    }

    [Fact]
    public async Task CancelledInstallDoesNotCreateCache()
    {
        var root = Path.Combine(Path.GetTempPath(), "NootBook.Tests." + Guid.NewGuid().ToString("N"));
        var transcriber = new LocalSubtitleTranscriber(root);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => transcriber.EnsureModelAsync(null, cancelled.Token));
        Assert.False(Directory.Exists(root));
    }
}
