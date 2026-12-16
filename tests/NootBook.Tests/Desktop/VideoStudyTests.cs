using NootBook.Desktop.Services;
using NootBook.Desktop.Views;

namespace NootBook.Tests.Desktop;

public sealed class VideoStudyTests
{
    [Fact]
    public async Task LocalVideoLinks_ReplacesOneSourceAndKeepsTheMostRecentlyOpenedLinkFirst()
    {
        var path = Path.Combine(Path.GetTempPath(), $"nootbook-video-{Guid.NewGuid():N}.json");
        try
        {
            var book = Guid.NewGuid();
            var first = new LocalVideoLink(book, Guid.Empty, "first.mp4", "first-fingerprint");
            var second = new LocalVideoLink(book, Guid.NewGuid(), "second.mp4", "second-fingerprint");
            var anotherBook = first with { NotebookId = Guid.NewGuid() };
            var moved = first with { Path = "moved.mp4" };

            Assert.Null(LocalVideoLinks.Find(book, settingsPath: path));
            await LocalVideoLinks.RememberAsync(first, path);
            await LocalVideoLinks.RememberAsync(second, path);
            await LocalVideoLinks.RememberAsync(anotherBook, path);
            Assert.Equal(second, LocalVideoLinks.Find(book, settingsPath: path));

            await LocalVideoLinks.RememberAsync(moved, path);
            Assert.Equal(moved, LocalVideoLinks.Find(book, settingsPath: path));
            Assert.Equal(second, LocalVideoLinks.Find(book, second.SourceId, path));
            Assert.Equal(anotherBook, LocalVideoLinks.Find(anotherBook.NotebookId, settingsPath: path));
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("Let's go back", null, "GO BACK", true)]
    [InlineData("Let's go back", "我們回去吧", "回去", true)]
    [InlineData(null, "請再說一次。", "再說", true)]
    [InlineData(null, null, "missing", false)]
    [InlineData("Good morning", "早安", "goodbye", false)]
    [InlineData("Good morning", "早安", "", false)]
    public void SearchHit_MatchesOriginalOrTranslationIgnoringCase(string? original, string? translation, string query, bool expected)
    {
        Assert.Equal(expected, VideoStudyWindow.IsSearchHit(original, translation, query));
    }

    [Theory]
    [InlineData(26_000, "00:26")]
    [InlineData(754_000, "12:34")]
    [InlineData(3_723_000, "1:02:03")]
    public void Timestamp_UsesMinutesAndSecondsUnderAnHour(long milliseconds, string expected)
    {
        Assert.Equal(expected, VideoDialogue.FormatTimestamp(TimeSpan.FromMilliseconds(milliseconds)));
    }
}
