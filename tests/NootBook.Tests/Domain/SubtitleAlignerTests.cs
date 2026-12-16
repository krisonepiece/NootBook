using NootBook.Domain.Dialogues;
using NootBook.Domain.Subtitles;

namespace NootBook.Tests.Domain;

public sealed class SubtitleAlignerTests
{
    [Fact]
    public void Align_CompetingTranslations_ChoosesLargestOverlap()
    {
        var dialogues = SubtitleAligner.Align([Cue(1, 1, 4, "Good morning")], [Cue(1, 0, 2, "早安"), Cue(2, 1.5, 4.5, "早上好")]);

        Assert.Equal("早上好", dialogues[0].Translation);
    }

    [Fact]
    public void Align_OneToManyTranslation_CombinesInTimeOrder()
    {
        var result = SubtitleAligner.Align([Cue(1, 0, 2, "Hello world")], [Cue(2, 1, 2, "世界"), Cue(1, 0, 1, "你好")]);

        Assert.Equal("你好 世界", result[0].Translation);
        Assert.Equal(AlignmentStatus.Matched, result[0].AlignmentStatus);
    }

    [Fact]
    public void Align_IndivisibleSharedTranslation_IsSharedAndMissingIsUnmatched()
    {
        var result = SubtitleAligner.Align([Cue(1, 0, 1, "Hello"), Cue(2, 1, 2, "world"), Cue(3, 9, 10, "Bye")], [Cue(1, 0, 2, "你好世界")]);

        Assert.Equal(AlignmentStatus.Matched, result[0].AlignmentStatus);
        Assert.Equal(AlignmentStatus.Matched, result[1].AlignmentStatus);
        Assert.Equal("你好世界", result[0].Translation);
        Assert.Equal("你好世界", result[1].Translation);
        Assert.Equal(AlignmentStatus.Unmatched, result[2].AlignmentStatus);
        Assert.Null(result[2].Translation);
    }

    [Fact]
    public void Align_TranslationLinesSpanningTwoOriginals_AreSplitByLine()
    {
        // One Chinese cue holds the end of one sentence and the start of the next.
        var result = SubtitleAligner.Align(
            [Cue(1, 0, 3, "You have your robotics..."), Cue(2, 3, 5, "...and I just want to be awesome in space.")],
            [new SubtitleCue(1, TimeSpan.Zero, TimeSpan.FromSeconds(4), "你熱愛機械工學 而我只是想") { RawText = "你熱愛機械工學\n而我只是想" },
             Cue(2, 4, 5, "去太空中耍帥一下")]);

        Assert.Equal("你熱愛機械工學", result[0].Translation);
        Assert.Equal("而我只是想 去太空中耍帥一下", result[1].Translation);
        Assert.All(result, dialogue => Assert.Equal(AlignmentStatus.Matched, dialogue.AlignmentStatus));
        Assert.Equal([1, 2], result[1].TranslationCueSequences);
    }

    [Fact]
    public void Align_SpeakerDashes_SplitBetweenOriginals()
    {
        var result = SubtitleAligner.Align([Cue(1, 0, 2, "Look Celia."), Cue(2, 2, 4, "We have to follow our passions.")],
            [Cue(1, 0, 4, "-聽著希莉亞 -我們必須順著我們的感覺走")]);

        Assert.Equal("聽著希莉亞", result[0].Translation);
        Assert.Equal("我們必須順著我們的感覺走", result[1].Translation);
    }

    [Fact]
    public void Align_PunctuatedSegmentSpanningTwoOriginals_SplitsAtComma()
    {
        var result = SubtitleAligner.Align([Cue(1, 0, 2, "Okay, they're coming."), Cue(2, 2, 4, "Two minutes left!")],
            [Cue(1, 0, 4, "它們已經來了，還有兩分鐘")]);

        Assert.Equal("它們已經來了", result[0].Translation);
        Assert.Equal("還有兩分鐘", result[1].Translation);
    }

    [Fact]
    public void Align_WrappedEnglishTranslation_IsNotSplitMidSentence()
    {
        var result = SubtitleAligner.Align([Cue(1, 0, 2, "Hola"), Cue(2, 2, 4, "Adiós")],
            [new SubtitleCue(1, TimeSpan.Zero, TimeSpan.FromSeconds(2), "Hello my very good friend") { RawText = "Hello my\nvery good friend" },
             Cue(2, 2, 4, "Bye")]);

        Assert.Equal("Hello my very good friend", result[0].Translation);
    }

    [Theory]
    [InlineData(800)]
    [InlineData(-1500)]
    public void Align_ResidualTrackOffset_IsDetectedAndCorrected(int shiftMs)
    {
        var random = new Random(7);
        var original = new List<SubtitleCue>();
        var shifted = new List<SubtitleCue>();
        var cursor = 5000;
        for (var i = 1; i <= 80; i++)
        {
            var duration = random.Next(900, 3000);
            original.Add(CueMs(i, cursor, cursor + duration, $"Line {i}"));
            shifted.Add(CueMs(i, cursor + shiftMs, cursor + duration + shiftMs, $"第 {i} 句"));
            cursor += duration + random.Next(50, 400);
        }

        Assert.InRange(SubtitleAligner.EstimateOffsetMs(original, shifted), -shiftMs - 40, -shiftMs + 40);
        var result = SubtitleAligner.Align(original, shifted);
        Assert.True(result.Count(d => d.AlignmentStatus == AlignmentStatus.Matched &&
            d.TranslationCueSequences.SequenceEqual(d.SourceCueSequences)) >= 76);
    }

    [Fact]
    public void EstimateOffset_AlignedTracks_ReturnsZero()
    {
        var original = Enumerable.Range(0, 30).Select(i => CueMs(i + 1, i * 3000, i * 3000 + 2000, $"L{i}")).ToArray();

        Assert.Equal(0, SubtitleAligner.EstimateOffsetMs(original, original));
    }

    [Fact]
    public void Align_WrongVersionSubtitles_AreNotMarkedMatched()
    {
        var result = SubtitleAligner.Align([Cue(1, 0, 1, "Hello")], [Cue(1, 10, 11, "你好")]);

        Assert.Equal(AlignmentStatus.Unmatched, result[0].AlignmentStatus);
    }

    // V0 acceptance: on a ground-truth fixture with a normal track offset, at least 95% of links are correct.
    [Fact]
    public void Align_OffsetFixtureAfterCorrection_LinksAtLeast95PercentCorrectly()
    {
        const int Count = 200;
        const int TranslationDelayMs = 2500;
        var random = new Random(42);
        var original = new List<SubtitleCue>();
        var translations = new List<SubtitleCue>();
        var cursor = 1000;
        for (var i = 1; i <= Count; i++)
        {
            var duration = random.Next(800, 3500);
            original.Add(CueMs(i, cursor, cursor + duration, $"Line {i}"));
            translations.Add(CueMs(
                i, cursor + TranslationDelayMs + random.Next(-120, 121), cursor + duration + TranslationDelayMs + random.Next(-120, 121), $"第 {i} 句"));
            cursor += duration + random.Next(150, 1200);
        }

        var result = SubtitleAligner.Align(original, translations.Select(c => c.Shift(-TranslationDelayMs)).ToArray());

        var correct = result.Count(d => d.AlignmentStatus == AlignmentStatus.Matched && d.TranslationCueSequences.SequenceEqual(d.SourceCueSequences));
        Assert.True(correct >= Count * 0.95, $"{correct}/{Count} correct links.");
    }

    private static SubtitleCue Cue(int sequence, double start, double end, string text) =>
        new(sequence, TimeSpan.FromSeconds(start), TimeSpan.FromSeconds(end), text);

    private static SubtitleCue CueMs(int sequence, int startMs, int endMs, string text) =>
        new(sequence, TimeSpan.FromMilliseconds(startMs), TimeSpan.FromMilliseconds(endMs), text);
}
