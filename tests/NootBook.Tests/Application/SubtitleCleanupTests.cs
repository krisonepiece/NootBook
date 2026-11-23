using NootBook.Application.Subtitles;

namespace NootBook.Tests.Application;

public sealed class SubtitleCleanupTests
{
    private static readonly SubtitleCleanupOptions All = new(true, true, true, true, true);

    [Theory]
    [InlineData("[Claire] Kids, breakfast!", "Kids, breakfast!")]
    [InlineData("Kids? [Sighs] Phil, would you get them? [Video Game Sounds]", "Kids? Phil, would you get them?")]
    [InlineData("CLAIRE: Come on!", "Come on!")]
    [InlineData("- Oh, yeah.\n- Thanks.", "Oh, yeah.\nThanks.")]
    [InlineData("<i>♪ Hey there ♪</i>", "Hey there")]
    [InlineData("（笑）真是夠了", "真是夠了")]
    [InlineData("{\\an8}Top line", "Top line")]
    [InlineData("- He tripped him. Where's the penalty? - [Whistle Blows]", "He tripped him. Where's the penalty?")]
    public void CleanRemovesSelectedMarkers(string input, string expected) =>
        Assert.Equal(expected, SubtitleCleanup.Clean(input, All));

    [Fact]
    public void CleanDropsLinesThatOnlyHeldAnnotations() =>
        Assert.Equal("", SubtitleCleanup.Clean("[Whistle Blows]", All));

    [Fact]
    public void CleanKeepsUnselectedMarkers()
    {
        var options = new SubtitleCleanupOptions(Annotations: true, SpeakerPrefixes: false, MusicSymbols: false,
            DialogueDashes: false, FormattingTags: false);
        Assert.Equal("- Phil: hi ♪", SubtitleCleanup.Clean("- Phil: hi [laughs] ♪", options));
    }

    [Fact]
    public void ReplaceIsCaseInsensitiveUnlessAsked()
    {
        Assert.Equal("Hi Mom", SubtitleCleanup.Replace("Hi mom", "MOM", "Mom", matchCase: false));
        Assert.Equal("Hi mom", SubtitleCleanup.Replace("Hi mom", "MOM", "Mom", matchCase: true));
    }
}
