using NootBook.Application.Media;

namespace NootBook.Tests.Application;

public sealed class MaterialPairingTests
{
    [Fact]
    public void Create_PairsTheMatchingEpisodeAndItsLanguageSuffixes()
    {
        var result = MaterialPairing.Create(
            ["episode.mkv", "episode.en.srt", "episode.zh-TW.vtt", "other.en.srt", "notes.txt"], "en", "zh-Hant");

        Assert.Equal("episode.mkv", result.Video);
        Assert.Equal("episode.en.srt", result.Original);
        Assert.Equal("episode.zh-TW.vtt", result.Translation);
        Assert.Equal("notes.txt", Assert.Single(result.Unsupported));
    }

    [Fact]
    public void Create_LeavesMultipleCompatibleTracksForExplicitSelection()
    {
        var result = MaterialPairing.Create(
            ["film.mp4", "film.en.srt", "film.en.vtt", "film.zh-Hant.srt"], "en", "zh-Hant");

        Assert.Null(result.Original);
        Assert.Equal(new[] { "film.en.srt", "film.en.vtt" }, result.Originals);
        Assert.Equal("film.zh-Hant.srt", result.Translation);
    }

    [Fact]
    public void Create_DoesNotSilentlyAttachSubtitlesWithADifferentFilename()
    {
        var result = MaterialPairing.Create(["movie.mkv", "other.en.vtt"], "en", "zh-Hant");

        Assert.Null(result.Original);
        Assert.Equal("other.en.vtt", Assert.Single(result.Originals));
    }
}
