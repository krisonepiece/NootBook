using NootBook.Application.Library;
using NootBook.Desktop.Services;

namespace NootBook.Tests.Desktop;

public sealed class CoverSearchTests
{
    [Theory]
    [InlineData("Tears of Steel S01E01", "TV", "Tears of Steel")]
    [InlineData("S01E01", "Tears of Steel", "Tears of Steel")]
    [InlineData("S01E01", null, "S01E01")]
    [InlineData("鋼鐵之淚", "TV", "鋼鐵之淚")]
    public void SuggestedTitle_UsesSeriesNameInsteadOfEpisodeCode(string title, string? category, string expected)
    {
        var entry = new LibraryEntry(Guid.NewGuid(), title, "unused", "en", "zh-Hant", DateTimeOffset.UtcNow, category);
        Assert.Equal(expected, CoverSearch.SuggestedTitle(entry));
    }

    [Fact]
    public void SearchUrl_EncodesUserTextWithoutChangingDestination()
    {
        var uri = CoverSearch.Url(" 鋼鐵之淚 & other? #test ");
        Assert.Equal("www.google.com", uri.Host);
        var query = uri.Query.Split('&').Single(part => part.StartsWith("q=", StringComparison.Ordinal));
        Assert.Equal("鋼鐵之淚 & other? #test poster", Uri.UnescapeDataString(query[2..]));
    }
}
