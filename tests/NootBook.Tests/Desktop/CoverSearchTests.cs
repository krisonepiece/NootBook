using NootBook.Application.Library;
using NootBook.Desktop.Services;

namespace NootBook.Tests.Desktop;

public sealed class CoverSearchTests
{
    [Theory]
    [InlineData("Modern Family S01E01", "TV", "Modern Family")]
    [InlineData("S01E01", "Modern Family", "Modern Family")]
    [InlineData("S01E01", null, "S01E01")]
    [InlineData("摩登家庭", "TV", "摩登家庭")]
    public void SuggestedTitle_UsesSeriesNameInsteadOfEpisodeCode(string title, string? category, string expected)
    {
        var entry = new LibraryEntry(Guid.NewGuid(), title, "unused", "en", "zh-Hant", DateTimeOffset.UtcNow, category);
        Assert.Equal(expected, CoverSearch.SuggestedTitle(entry));
    }

    [Fact]
    public void SearchUrl_EncodesUserTextWithoutChangingDestination()
    {
        var uri = CoverSearch.Url(" 摩登家庭 & other? #test ");
        Assert.Equal("www.google.com", uri.Host);
        var query = uri.Query.Split('&').Single(part => part.StartsWith("q=", StringComparison.Ordinal));
        Assert.Equal("摩登家庭 & other? #test poster", Uri.UnescapeDataString(query[2..]));
    }
}
