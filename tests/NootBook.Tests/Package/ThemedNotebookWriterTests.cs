using NootBook.Application.Analysis;
using NootBook.Application.Common;
using NootBook.Domain.Dialogues;
using NootBook.Domain.Media;
using NootBook.Domain.Notebooks;
using NootBook.Domain.Subtitles;
using NootBook.Package.Readers;
using NootBook.Package.Sqlite;
using NootBook.Package.Writers;

namespace NootBook.Tests.Package;

public sealed class ThemedNotebookWriterTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nootbook-themed-");

    [Fact]
    public async Task CollectionAndEpisodeExport_RemapIdentityAndKeepSelectedSourceAndAudio()
    {
        var first = await CreateEpisodeAsync("Episode 1");
        var second = await CreateEpisodeAsync("Episode 2");
        var target = Path.Combine(root.FullName, "theme");
        await new ThemedNotebookWriter().WriteAsync("Theme", [first, second], target);
        var result = Assert.IsType<Notebook>(await new SqliteNotebookRepository().LoadAsync(target));
        Assert.Equal(MediaKind.Mixed, result.Kind);
        Assert.Equal(2, result.Sources.Count);
        Assert.Equal(2, result.PinCards.Count);
        var source = result.Sources[1];
        Assert.Equal(second.Notebook.NotebookId, source.NotebookId);
        Assert.Equal(second.Notebook.Media, source.Media);
        Assert.Equal(second.Notebook.ReplacementOriginalCues, source.ReplacementOriginalCues);
        Assert.Equal(second.Notebook.ImportedTranslationCues, source.ImportedTranslationCues);
        var original = Assert.Single(second.Notebook.Dialogues);
        var link = Assert.Single(source.DialogueOrigins);
        Assert.Equal(original.Id, Assert.Single(link.Value));
        var copied = Assert.Single(result.Dialogues, item => item.Id == link.Key);
        Assert.NotEqual(original.Id, copied.Id);
        Assert.Equal(original.Audio!.Sha256, await Sha256.OfFileAsync(Path.Combine(target, copied.Audio!.Path)));
        Assert.NotEqual(second.Notebook.PinCards[0].Id, result.PinCards[1].Id);
        Assert.Equal(LearningCardSources.Fingerprint([copied]), result.PinCards[1].SourceFingerprint);

        var path = Path.Combine(root.FullName, "episode.pinpack");
        await new PinPackWriter().WriteAsync(result, path, target, new PinPackExportOptions(SourceId: source.Id));
        using var imported = await new PinPackReader().OpenAsync(path, Path.Combine(root.FullName, "isolated"));
        Assert.Equal("with-audio", imported.Manifest.ExportMode);
        Assert.Equal(source.Id, imported.Notebook.NotebookId);
        Assert.Equal(copied.Id, Assert.Single(imported.Notebook.Dialogues).Id);
        Assert.Equal(result.PinCards[1].Id, Assert.Single(imported.Notebook.PinCards).Id);
        var importedSource = Assert.Single(imported.Notebook.Sources);
        Assert.Equal(original.Id, Assert.Single(importedSource.DialogueOrigins[link.Key]));
        Assert.Equal($"Original {second.Notebook.Title}", Assert.Single(importedSource.ReplacementOriginalCues).Text);
        Assert.Equal($"Translation {second.Notebook.Title}", Assert.Single(importedSource.ImportedTranslationCues).Text);
        Assert.Empty(imported.Notebook.ReplacementOriginalCues);
        Assert.Empty(imported.Notebook.ImportedTranslationCues);
    }

    [Fact]
    public async Task ExportSource_WithOnlyManualCards_PreservesCardsWithoutSubtitles()
    {
        var card = new PinCard(Guid.NewGuid(), "Vocabulary") { Kind = "word" };
        var source = new Notebook(Guid.NewGuid(), "Manual", "en", "zh-Hant", [], DateTimeOffset.UnixEpoch)
        {
            Kind = MediaKind.Course,
            MediaDetails = new NotebookMediaDetails(Guid.NewGuid(), "Everyday Phrases", 2, 4, "Greetings"),
            PinCards = [card],
        };
        var target = Path.Combine(root.FullName, "manual-theme");
        await new ThemedNotebookWriter().WriteAsync("Theme", [new(source, root.FullName)], target);
        var result = Assert.IsType<Notebook>(await new SqliteNotebookRepository().LoadAsync(target));
        var path = Path.Combine(root.FullName, "manual.pinpack");
        await new PinPackWriter().WriteAsync(result, path, target, new PinPackExportOptions(SourceId: Assert.Single(result.Sources).Id));
        using var imported = await new PinPackReader().OpenAsync(path, Path.Combine(root.FullName, "isolated"));
        Assert.Equal(MediaKind.Course, imported.Notebook.Kind);
        Assert.Equal(source.MediaDetails, imported.Notebook.MediaDetails);
        Assert.Empty(imported.Notebook.Dialogues);
        var copied = Assert.Single(imported.Notebook.PinCards);
        Assert.NotEqual(card.Id, copied.Id);
        Assert.Equal(card.Text, copied.Text);
    }

    private async Task<NotebookSelection> CreateEpisodeAsync(string title)
    {
        var directory = Directory.CreateDirectory(Path.Combine(root.FullName, title)).FullName;
        var audio = Path.Combine(directory, "clip.wav");
        await File.WriteAllBytesAsync(audio, [1, 2, 3]);
        var hash = await Sha256.OfFileAsync(audio);
        var dialogue = new Dialogue(Guid.NewGuid(), TimeSpan.Zero, TimeSpan.FromSeconds(1), title, null)
        {
            Audio = new("clip.wav", hash, 0, 1000, 1000),
            SourceCueSequences = [1],
            TranslationCueSequences = [1],
        };
        var card = new PinCard(Guid.NewGuid(), title)
        {
            SourceIds = [dialogue.Id], SourceFingerprint = LearningCardSources.Fingerprint([dialogue]),
        };
        var notebook = new Notebook(Guid.NewGuid(), title, "en", "zh-Hant", [dialogue], DateTimeOffset.UnixEpoch)
        {
            Media = new(Guid.NewGuid(), title, MediaKind.Series, 1000, hash), PinCards = [card],
            ReplacementOriginalCues = [new SubtitleCue(1, dialogue.Start, dialogue.End, $"Original {title}")],
            ImportedTranslationCues = [new SubtitleCue(1, dialogue.Start, dialogue.End, $"Translation {title}")],
        };
        return new(notebook, directory);
    }

    public void Dispose() => root.Delete(recursive: true);
}
