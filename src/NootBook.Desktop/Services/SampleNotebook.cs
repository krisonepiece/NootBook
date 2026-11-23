using System.Globalization;
using System.Text.Json;
using NootBook.Application.Analysis;
using NootBook.Application.Common;
using NootBook.Application.Library;
using NootBook.Application.Notebooks.BuildNotebook;
using NootBook.Domain.Media;
using NootBook.Domain.Notebooks;

namespace NootBook.Desktop.Services;

/// <summary>
/// Creates the bundled Tears of Steel notebook on first launch so a new user can study right away.
/// It is created once; removing it from the shelf does not bring it back.
/// </summary>
internal static class SampleNotebook
{
    private const string Name = "tears-of-steel";
    private const string Title = "Tears of Steel";
    private static readonly string Bundle = Path.Combine(AppContext.BaseDirectory, "Samples", Name);
    private static readonly string Marker = LocalApplicationStorage.GetPath(Path.Combine("Samples", $"{Name}.created"));

    internal static async Task EnsureAsync(AppServices services, CancellationToken token = default)
    {
        if (File.Exists(Marker) || !File.Exists(Path.Combine(Bundle, $"{Name}.en.srt")))
            return;

        var directory = LocalApplicationStorage.GetPath(Path.Combine("Samples", Name));
        var video = Path.Combine(directory, $"{Name}.mp4");
        Directory.CreateDirectory(directory);
        File.Copy(Path.Combine(Bundle, $"{Name}.mp4"), video, overwrite: true);

        var request = new BuildNotebookRequest(
            new SubtitleInput(Path.Combine(Bundle, $"{Name}.en.srt"), "en"),
            new SubtitleInput(Path.Combine(Bundle, $"{Name}.zh-Hant.srt"), "zh-Hant"),
            Title, directory) { MediaKind = MediaKind.Movie };
        var notebook = await Task.Run(() => services.CreateBuildHandler().PrepareAsync(request, token), token);
        await using var cardFile = File.OpenRead(Path.Combine(Bundle, "cards.json"));
        var cards = await JsonSerializer.DeserializeAsync<SampleCard[]>(cardFile, JsonOptions, token) ?? [];
        notebook = await services.Notebooks.EditAsync(directory, notebook.Revision,
            current => current with { PinCards = CreateCards(current, cards) }, token);

        await LocalVideoLinks.RememberAsync(new(notebook.NotebookId, Guid.Empty, video, await Sha256.OfFileAsync(video, token)));
        await services.Library.UpsertAsync(LibraryEntry.For(notebook, directory, DateTimeOffset.UtcNow) with
        {
            CoverPath = NotebookCoverStorage.Import(Path.Combine(Bundle, "cover.jpg")),
        }, token);
        Directory.CreateDirectory(Path.GetDirectoryName(Marker)!);
        await File.WriteAllTextAsync(Marker, notebook.NotebookId.ToString(), token);
    }

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private static PinCard[] CreateCards(Notebook notebook, IReadOnlyList<SampleCard> cards) =>
        cards.Select((card, index) =>
        {
            var start = TimeSpan.Parse(card.Start, CultureInfo.InvariantCulture);
            var lines = notebook.Dialogues.OrderBy(line => line.Start).ToArray();
            var first = Array.FindIndex(lines, line => line.Start == start);
            var sources = lines[first..(first + card.FollowingCues + 1)];
            return new PinCard(SampleCardId(index), card.Text)
            {
                Kind = card.Kind, Level = card.Level, Meaning = card.Meaning, Usage = card.Usage, Pattern = card.Pattern,
                Example = card.Example, SourceIds = sources.Select(line => line.Id).ToArray(),
                SourceFingerprint = LearningCardSources.Fingerprint(sources),
            };
        }).ToArray();

    private static Guid SampleCardId(int index) => Guid.Parse($"7e3d5c1a-0f1b-4c2e-9a6d-{index + 1:000000000000}");

    /// <summary>A card from <c>cards.json</c>, generated once by NootBook's own AI analysis and kept as data.</summary>
    private sealed record SampleCard(string Start, string Kind, string? Level, string Text, string Meaning, string Usage,
        string? Pattern, string Example, int FollowingCues);
}
