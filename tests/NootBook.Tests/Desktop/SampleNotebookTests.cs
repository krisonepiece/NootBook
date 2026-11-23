using System.Globalization;
using System.Text.Json;
using NootBook.Infrastructure.Subtitles;

namespace NootBook.Tests.Desktop;

public sealed class SampleNotebookTests
{
    private static readonly string Bundle = Path.Combine(AppContext.BaseDirectory, "Samples", "tears-of-steel");

    [Fact]
    public void Bundle_ContainsEverySampleFile()
    {
        foreach (var file in new[] { "tears-of-steel.mp4", "tears-of-steel.en.srt", "tears-of-steel.zh-Hant.srt", "cards.json", "cover.jpg", "ATTRIBUTION.md" })
            Assert.True(File.Exists(Path.Combine(Bundle, file)), file);
    }

    [Fact]
    public void Cards_PointAtExistingLinesAndContainTheirText()
    {
        var cues = new SrtSubtitleParser().Parse(File.ReadAllText(Path.Combine(Bundle, "tears-of-steel.en.srt")));
        using var cards = JsonDocument.Parse(File.ReadAllText(Path.Combine(Bundle, "cards.json")));

        Assert.NotEmpty(cards.RootElement.EnumerateArray());
        foreach (var card in cards.RootElement.EnumerateArray())
        {
            var start = TimeSpan.Parse(card.GetProperty("start").GetString()!, CultureInfo.InvariantCulture);
            var cue = Assert.Single(cues, cue => cue.Start == start);
            var following = card.TryGetProperty("followingCues", out var count) ? count.GetInt32() : 0;
            var quoted = string.Join(" ", cues.SkipWhile(item => item != cue).Take(following + 1).Select(item => item.Text.ReplaceLineEndings(" ")));
            Assert.Contains(card.GetProperty("text").GetString()!.TrimEnd('.'), quoted, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(card.GetProperty("kind").GetString(), new[] { "word", "phrase", "sentence" });
        }
    }
}
