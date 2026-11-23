using NootBook.Application.Media;

namespace NootBook.Tests.Application;

public sealed class SeriesBatchPairingTests
{
    [Fact]
    public void CreatesOneReviewRowPerEpisodeAndPairsOnlyMatchingTracks()
    {
        var rows = SeriesBatchPairing.Create(
            ["Show.S01E10.mkv", "Show.S01E02.1080p.mkv", "Show.S01E10.en.srt", "Show.S01E02.en.srt",
                "Show.S01E02.zh-Hant.vtt", "Show.S00E01.en.srt", "Show.S02E01.en.srt", "Show.S01E02.nfo"],
            "en", "zh-Hant");

        Assert.Equal([(0, 1), (1, 2), (1, 10), (2, 1)], rows.Select(row => (row.Season!.Value, row.Episode!.Value)));
        Assert.Equal("Show.S01E02.1080p.mkv", rows[1].Materials.Video);
        Assert.Equal("Show.S01E02.en.srt", rows[1].Materials.Original);
        Assert.Equal("Show.S01E02.zh-Hant.vtt", rows[1].Materials.Translation);
        Assert.Null(rows[2].Materials.Translation);
    }

    [Fact]
    public void LeavesSameLanguageCandidatesAndMissingNumbersForExplicitReview()
    {
        var rows = SeriesBatchPairing.Create(
            ["Show.1x02.en.srt", "Show.S01E02.en.vtt", "Show.S01E02.zh-Hant.srt", "Stand-alone.en.srt", "Stand-alone.zh-Hant.srt"],
            "en", "zh-Hant");

        Assert.Equal(2, rows.Count);
        Assert.Null(rows[0].Materials.Original);
        Assert.Equal("Show.S01E02.zh-Hant.srt", rows[0].Materials.Translation);
        Assert.Null(rows[1].Season);
        Assert.Null(rows[1].Episode);
        Assert.Equal("Stand-alone.en.srt", rows[1].Materials.Original);
        Assert.Equal("Stand-alone.zh-Hant.srt", rows[1].Materials.Translation);
    }

    [Fact]
    public void DoesNotPairTracksAcrossDifferentSeriesPrefixes()
    {
        var rows = SeriesBatchPairing.Create(["Series A.S01E02.en.srt", "Series B.S01E02.zh-Hant.srt"], "en", "zh-Hant");

        Assert.Equal(2, rows.Count);
        Assert.DoesNotContain(rows, row => row.Materials.Original is not null && row.Materials.Translation is not null);
    }
}
