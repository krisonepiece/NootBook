using NootBook.Application.Subtitles;

namespace NootBook.Tests.Application;

public sealed class SubtitleCleanupTests
{
    private static readonly SubtitleCleanupOptions All = new(true, true, true, true, true);

    [Theory]
    [InlineData("[Celia] You're a jerk, Thom!", "You're a jerk, Thom!")]
    [InlineData("Celia? [Sighs] Thom, speed it up! [Robot Whirring]", "Celia? Thom, speed it up!")]
    [InlineData("CELIA: Come on!", "Come on!")]
    [InlineData("- Oh, yeah.\n- Thanks.", "Oh, yeah.\nThanks.")]
    [InlineData("<i>♪ Hey there ♪</i>", "Hey there")]
    [InlineData("（笑）真是夠了", "真是夠了")]
    [InlineData("{\\an8}Top line", "Top line")]
    [InlineData("- They're coming. Two minutes left! - [Alarm Blares]", "They're coming. Two minutes left!")]
    public void CleanRemovesSelectedMarkers(string input, string expected) =>
        Assert.Equal(expected, SubtitleCleanup.Clean(input, All));

    [Fact]
    public void CleanDropsLinesThatOnlyHeldAnnotations() =>
        Assert.Equal("", SubtitleCleanup.Clean("[Alarm Blares]", All));

    [Fact]
    public void CleanKeepsUnselectedMarkers()
    {
        var options = new SubtitleCleanupOptions(Annotations: true, SpeakerPrefixes: false, MusicSymbols: false,
            DialogueDashes: false, FormattingTags: false);
        Assert.Equal("- Thom: hi ♪", SubtitleCleanup.Clean("- Thom: hi [laughs] ♪", options));
    }

    [Fact]
    public void ReplaceIsCaseInsensitiveUnlessAsked()
    {
        Assert.Equal("Hi Mom", SubtitleCleanup.Replace("Hi mom", "MOM", "Mom", matchCase: false));
        Assert.Equal("Hi mom", SubtitleCleanup.Replace("Hi mom", "MOM", "Mom", matchCase: true));
    }
}
