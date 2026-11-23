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
    [InlineData("Let's go back", "GO BACK", "Let's ［go back］")]
    [InlineData("請再說一次。", "再說", "請［再說］一次。")]
    [InlineData("123456789012345678901234567890 Part 123456789012345678901234567890", "part",
        "…89012345678901234567890 ［Part］ 12345678901234567890123…")]
    [InlineData(null, "missing", null)]
    [InlineData("Good morning", "goodbye", null)]
    [InlineData("Good morning", "", null)]
    public void SearchPreview_PreservesOriginalTextAndMarksOnlyTheMatchingSlice(string? text, string query, string? expected)
    {
        Assert.Equal(expected, VideoStudyWindow.MatchPreview(text, query));
    }
}
