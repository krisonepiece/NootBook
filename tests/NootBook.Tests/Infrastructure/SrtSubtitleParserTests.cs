using NootBook.Infrastructure.Subtitles;

namespace NootBook.Tests.Infrastructure;

public sealed class SrtSubtitleParserTests
{
    [Fact]
    public void Parse_WebVtt_KeepsCueTimingAndSkipsMetadata()
    {
        var cues = new SrtSubtitleParser().Parse("""
            WEBVTT - bilingual sample

            NOTE this is not a subtitle
            ignore this line

            STYLE
            ::cue { color: white }

            first
            00:01.250 --> 00:03.500 align:start
            <v Speaker>Hello <i>there</i>
            &amp; welcome.

            25:00:04.000 --> 25:00:05.000
            Next.
            """);

        Assert.Equal(2, cues.Count);
        Assert.Equal("Hello there & welcome.", cues[0].Text);
        Assert.Equal(TimeSpan.FromMilliseconds(1250), cues[0].Start);
        Assert.Equal(TimeSpan.FromMilliseconds(3500), cues[0].End);
        Assert.Equal(TimeSpan.FromHours(25) + TimeSpan.FromSeconds(4), cues[1].Start);
    }

    [Fact]
    public void Parse_MultilineCue_JoinsLines()
    {
        var cues = new SrtSubtitleParser().Parse("1\n00:00:01,000 --> 00:00:03,500\nHello\nworld!\n\n2\n00:00:04,000 --> 00:00:05,000\nBye.");

        Assert.Equal(2, cues.Count);
        Assert.Equal("Hello world!", cues[0].Text);
        Assert.Equal(TimeSpan.FromSeconds(3.5), cues[0].End);
    }

    [Fact]
    public void Parse_BomCrlfTagsAndWideHours_NormalizesTextAndKeepsRaw()
    {
        var result = new SrtSubtitleParser().Parse(
            "\uFEFF9\r\n25:00:01,000-->25:00:02,000\r\n<i>Hello</i>\r\n[SPEAKER] world &amp; friends\r\n\r\n42\r\n25:00:03.000 --> 25:00:04.000\r\nBye");

        Assert.Equal(9, result[0].Sequence);
        Assert.Equal("Hello [SPEAKER] world & friends", result[0].Text);
        Assert.Contains("<i>", result[0].RawText);
        Assert.Equal(TimeSpan.FromHours(25) + TimeSpan.FromSeconds(1), result[0].Start);
    }

    [Theory]
    [InlineData("00:00:0,500 --> 00:00:2,00", 500, 2000)]
    [InlineData("0:0:1,5 --> 0:0:2,05", 1500, 2050)]
    [InlineData("00:00:01.05 --> 00:00:02.5", 1050, 2500)]
    public void Parse_VariableWidthTimestamp_PreservesFractionalSeconds(string timestamp, int startMs, int endMs)
    {
        var cue = Assert.Single(new SrtSubtitleParser().Parse($"1\n{timestamp}\nHello"));

        Assert.Equal(TimeSpan.FromMilliseconds(startMs), cue.Start);
        Assert.Equal(TimeSpan.FromMilliseconds(endMs), cue.End);
    }

    [Theory]
    [InlineData("00:60:00,000 --> 01:01:00,000")]
    [InlineData("00:00:60,000 --> 00:01:01,000")]
    [InlineData("00:00:02,000 --> 00:00:01,000")]
    [InlineData("-1:00:00,000 --> 00:00:01,000")]
    [InlineData("00:00:01,0000 --> 00:00:02,000")]
    [InlineData("00:00:01,000 --> 00:00:02,0000")]
    [InlineData("00:00:01, --> 00:00:02,000")]
    public void Parse_InvalidTimestamp_ThrowsFormatException(string timestamp) =>
        Assert.Throws<FormatException>(() => new SrtSubtitleParser().Parse($"1\n{timestamp}\nHello"));
}
