using NootBook.Application.Library;
using NootBook.Domain.Dialogues;
using NootBook.Domain.Media;
using NootBook.Domain.Notebooks;

namespace NootBook.Tests.Application;

public sealed class LibraryEntryTests
{
    [Fact]
    public void For_UsesMediaDurationAndFallsBackToTheLastSubtitleLine()
    {
        var lines = new[]
        {
            new Dialogue(Guid.NewGuid(), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3), "Hi", null),
            new Dialogue(Guid.NewGuid(), TimeSpan.FromSeconds(80), TimeSpan.FromSeconds(119.5), "Bye", null),
        };
        var notebook = new Notebook(Guid.NewGuid(), "Clip", "en", "zh-Hant", lines, DateTimeOffset.UtcNow) { Kind = MediaKind.Movie };

        Assert.Equal(119_500, LibraryEntry.For(notebook, "C:/clip", DateTimeOffset.UtcNow).DurationMs);
        var withMedia = notebook with { Media = new MediaItem(Guid.NewGuid(), "Clip", MediaKind.Movie, 120_000, new string('a', 64)) };
        Assert.Equal(120_000, LibraryEntry.For(withMedia, "C:/clip", DateTimeOffset.UtcNow).DurationMs);
        Assert.Null(LibraryEntry.For(notebook with { Dialogues = [] }, "C:/clip", DateTimeOffset.UtcNow).DurationMs);
    }
}
