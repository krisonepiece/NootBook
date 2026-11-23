using System.IO.Compression;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using NootBook.Application.Common;
using NootBook.Domain.Dialogues;
using NootBook.Domain.Media;
using NootBook.Domain.Notebooks;
using NootBook.Domain.Subtitles;
using NootBook.Package.Manifests;
using NootBook.Package.Readers;
using NootBook.Package.Sqlite;
using NootBook.Package.Writers;

namespace NootBook.Tests.Package;

public sealed class PinPackReaderTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "nootbook-import-" + Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExportAndImport_PreservesCardSpecificAudioOnlyWhenRequested(bool includeAudio)
    {
        Directory.CreateDirectory(Path.Combine(root, "audio"));
        var clip = Path.Combine(root, "audio", "custom.wav");
        await File.WriteAllBytesAsync(clip, [1, 2, 3]);
        var hash = await Sha256.OfFileAsync(clip);
        var line = new Dialogue(Guid.NewGuid(), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(3), "Hello", null);
        var card = new PinCard(Guid.NewGuid(), "Hello")
        {
            SourceIds = [line.Id], Audio = new("audio/custom.wav", hash, 1900, 3100, 1200),
        };
        var notebook = new Notebook(Guid.NewGuid(), "Card audio", "en", "zh-Hant", [line], DateTimeOffset.UtcNow)
        {
            PinCards = [card],
        };
        var package = Path.Combine(root, "card.pinpack");
        await new PinPackWriter().WriteAsync(notebook, package, root, new PinPackExportOptions(IncludeAudio: includeAudio));
        using var imported = await new PinPackReader().OpenAsync(package, Path.Combine(root, "library"));
        Assert.Null(Assert.Single(imported.Notebook.Dialogues).Audio);
        var restored = Assert.Single(imported.Notebook.PinCards);
        if (includeAudio)
        {
            var audio = Assert.IsType<AudioClip>(restored.Audio);
            Assert.Equal(1900, audio.StartMs);
            Assert.Equal(3100, audio.EndMs);
            Assert.Equal(hash, audio.Sha256);
            Assert.Equal("with-audio", imported.Manifest.ExportMode);
        }
        else
        {
            Assert.Null(restored.Audio);
            Assert.Equal("text-only", imported.Manifest.ExportMode);
        }
    }

    [Fact]
    public async Task ExportAndImport_ShipsTheCoverButNotLocalVideoOrSubtitleFiles()
    {
        Directory.CreateDirectory(root);
        var cover = Path.Combine(root, "poster.jpeg");
        await File.WriteAllBytesAsync(cover, [0xFF, 0xD8, 0xFF, 0xD9]);
        var line = new Dialogue(Guid.NewGuid(), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), "Hello", "你好");
        var notebook = new Notebook(Guid.NewGuid(), "Pilot", "en", "zh-Hant", [line], DateTimeOffset.UtcNow)
        {
            Media = new MediaItem(Guid.NewGuid(), "Pilot", MediaKind.Series, 1_320_000, new string('a', 64)),
            ImportedTranslationCues = [new SubtitleCue(1, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), "你好")],
            ImportedTranslationFileName = "pilot.zh-Hant.srt",
        };
        var package = Path.Combine(root, "pilot.pinpack");
        await new PinPackWriter().WriteAsync(notebook, package, root, new PinPackExportOptions(IncludeAudio: false) { CoverPath = cover });

        using var imported = await new PinPackReader().OpenAsync(package, Path.Combine(root, "library"));
        Assert.Equal("cover.jpg", imported.Manifest.Cover);
        Assert.Equal(1_320_000, imported.Notebook.Media!.DurationMs);
        Assert.Empty(imported.Notebook.Media.Sha256);
        Assert.Null(imported.Notebook.ImportedTranslationFileName);
        Assert.Single(imported.Notebook.ImportedTranslationCues);
        var directory = imported.Commit();
        Assert.Equal([0xFF, 0xD8, 0xFF, 0xD9], await File.ReadAllBytesAsync(imported.CoverPath(directory)!));
    }

    [Fact]
    public async Task ExportAndImport_CardOnlyNotebook_PreservesCardIdentity()
    {
        Directory.CreateDirectory(root);
        var pack = Path.Combine(root, "cards.pinpack");
        var card = new PinCard(Guid.NewGuid(), "went")
        {
            Kind = "word", DictionaryForm = "go", Example = "I went home.",
            Vocabulary = new("verb", "go, went, gone", "go home", null, null, "simple past"),
        };
        var notebook = new Notebook(Guid.NewGuid(), "Manual", "en", "zh-Hant", [], DateTimeOffset.UtcNow) { PinCards = [card] };
        await new PinPackWriter().WriteAsync(notebook, pack);
        var library = Path.Combine(root, "library");
        var renamed = Path.ChangeExtension(pack, ".zip");
        File.Copy(pack, renamed);
        await Assert.ThrowsAsync<InvalidDataException>(() => new PinPackReader().OpenAsync(renamed, library));
        Assert.False(Directory.Exists(library));

        using var staged = await new PinPackReader().OpenAsync(pack, library);

        Assert.Equal("nootbook.package", staged.Manifest.Format);
        Assert.Empty(staged.Notebook.Dialogues);
        var imported = Assert.Single(staged.Notebook.PinCards);
        Assert.Equal(card.Id, imported.Id);
        Assert.Equal(card.Example, imported.Example);
        Assert.Equal(card.Vocabulary, imported.Vocabulary);
    }

    [Fact]
    public async Task ExportSelectedCards_IncludesTheirSourcesAndUsesAnIndependentNotebookIdentity()
    {
        var chosenLine = new Dialogue(Guid.NewGuid(), TimeSpan.Zero, TimeSpan.FromSeconds(1), "Walk home", "走路回家");
        var excludedLine = new Dialogue(Guid.NewGuid(), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), "Go away", "走開");
        var linked = new PinCard(Guid.NewGuid(), "Walk home") { SourceIds = [chosenLine.Id] };
        var manual = new PinCard(Guid.NewGuid(), "on purpose");
        var excluded = new PinCard(Guid.NewGuid(), "walk") { SourceIds = [chosenLine.Id] };
        var notebook = new Notebook(Guid.NewGuid(), "Example", "en", "zh-Hant", [chosenLine, excludedLine], DateTimeOffset.UtcNow)
        {
            PinCards = [linked, manual, excluded],
        };
        var path = Path.Combine(root, "selection.pinpack");
        await new PinPackWriter().WriteAsync(notebook, path, null,
            new PinPackExportOptions(CardIds: [linked.Id, manual.Id]));

        using var imported = await new PinPackReader().OpenAsync(path, Path.Combine(root, "library"));
        Assert.NotEqual(notebook.NotebookId, imported.Notebook.NotebookId);
        Assert.Equal(chosenLine.Id, Assert.Single(imported.Notebook.Dialogues).Id);
        Assert.Equal(new[] { linked.Id, manual.Id }, imported.Notebook.PinCards.Select(card => card.Id));
        Assert.Equal(chosenLine.Id, Assert.Single(imported.Notebook.PinCards[0].SourceIds));
    }

    [Fact]
    public async Task MergeNotes_RejectsStalePreviewAndPreservesFavorites()
    {
        var learning = new SqliteLearningStore(Path.Combine(root, "learning.db"));
        var notebook = Guid.NewGuid();
        var card = Guid.NewGuid();
        await learning.SaveAsync(notebook, card, new(true, "Original"));
        var preview = await learning.LoadAsync(notebook);
        await learning.MergeNotesAsync(notebook, new Dictionary<Guid, string> { [card] = "Shared" }, preview);
        await Assert.ThrowsAsync<IOException>(() =>
            learning.MergeNotesAsync(notebook, new Dictionary<Guid, string> { [card] = "Stale" }, preview));

        Assert.Equal(new LearningNote(true, "Shared"), (await learning.LoadAsync(notebook))[card]);
    }

    [Fact]
    public async Task ExportAndImport_TextSelection_PreservesStableIdsAndSeparateLearningState()
    {
        Directory.CreateDirectory(root);
        var pack = Path.Combine(root, "sample.pinpack");
        var first = new Dialogue(Guid.NewGuid(), TimeSpan.Zero, TimeSpan.FromSeconds(1), "Hello", "你好")
        {
            SourceCueSequences = [1],
            TranslationCueSequences = [10],
        };
        var second = new Dialogue(Guid.NewGuid(), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), "Goodbye", "再見");
        var notebook = new Notebook(Guid.NewGuid(), "Example", "en", "zh-Hant", [first, second], DateTimeOffset.UtcNow)
        {
            Kind = MediaKind.Series,
            MediaDetails = new NotebookMediaDetails(Guid.NewGuid(), "Sea Breeze Radio", 2, 3),
            OriginalSubtitleFileName = "replacement.en.srt",
            ReplacementOriginalCues = [new SubtitleCue(1, first.Start, first.End, first.OriginalText), new SubtitleCue(2, second.Start, second.End, second.OriginalText)],
            ImportedTranslationCues = [new SubtitleCue(10, first.Start, first.End, "你好"), new SubtitleCue(20, second.Start, second.End, "再見")],
            ImportedTranslationFileName = "translation.srt",
            FinalExplanations = new Dictionary<Guid, string> { [first.Id] = "Approved", [second.Id] = "Excluded" },
        };
        var learning = new SqliteLearningStore(Path.Combine(root, "learning.db"));
        await learning.SaveAsync(notebook.NotebookId, first.Id, new(true, "private note"));
        await learning.SaveVideoPositionAsync(notebook.NotebookId, Guid.Empty, "video-fingerprint", 1234);
        await new PinPackWriter().WriteAsync(notebook, pack, null, new PinPackExportOptions(false, [first.Id]));
        var library = Path.Combine(root, "library");

        using var staged = await new PinPackReader().OpenAsync(pack, library);
        Assert.Equal("text-only", staged.Manifest.ExportMode);
        var path = staged.Commit();
        var restored = Assert.IsType<Notebook>(await new SqliteNotebookRepository().LoadAsync(path));
        Assert.Equal(notebook.NotebookId, restored.NotebookId);
        Assert.Equal(MediaKind.Series, restored.Kind);
        Assert.Equal(notebook.MediaDetails, restored.MediaDetails);
        Assert.Equal(1, Assert.Single(restored.ReplacementOriginalCues).Sequence);
        Assert.Null(restored.OriginalSubtitleFileName);
        Assert.Equal(first.Id, Assert.Single(restored.Dialogues).Id);
        Assert.Equal(10, Assert.Single(restored.ImportedTranslationCues).Sequence);
        Assert.Null(restored.ImportedTranslationFileName);
        Assert.Equal("Approved", Assert.Single(restored.FinalExplanations).Value);
        Assert.Single(Directory.EnumerateFiles(path));
        Assert.Equal(new LearningNote(true, "private note"), (await learning.LoadAsync(restored.NotebookId))[first.Id]);
        Assert.Equal(1234, await learning.LoadVideoPositionAsync(restored.NotebookId, Guid.Empty, "video-fingerprint"));
        Assert.Null(await learning.LoadVideoPositionAsync(restored.NotebookId, Guid.Empty, "another-video"));
        Assert.Null(await learning.LoadVideoPositionAsync(restored.NotebookId, first.Id, "video-fingerprint"));
    }

    [Theory]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    public async Task OpenAsync_PreviousPackage_RetainsKindAndMigratesOnImport(int version)
    {
        Directory.CreateDirectory(root);
        var database = Path.Combine(root, "notebook.db");
        var packagePath = Path.Combine(root, "legacy.pinpack");
        var original = new Notebook(Guid.NewGuid(), "Film", "en", "zh-Hant", [], DateTimeOffset.UnixEpoch)
        {
            Media = new MediaItem(Guid.NewGuid(), "Film", MediaKind.Movie, 1000, "fixture-hash"),
        };
        await NotebookDatabase.CreateAsync(database, original, CancellationToken.None);
        await using (var connection = new SqliteConnection($"Data Source={database};Pooling=False"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "ALTER TABLE notebook DROP COLUMN original_subtitle_cues;" +
                "ALTER TABLE notebook DROP COLUMN original_subtitle_filename;" +
                (version < 10 ? "ALTER TABLE notebook DROP COLUMN media_details;" : "") +
                (version == 8 ? """
                    ALTER TABLE notebook DROP COLUMN kind;
                    ALTER TABLE notebook DROP COLUMN imported_translation_cues;
                    ALTER TABLE notebook DROP COLUMN imported_translation_filename;
                    """ : "") +
                $"PRAGMA user_version = {version};";
            await command.ExecuteNonQueryAsync();
        }
        var manifest = new PinPackManifest(version, original.NotebookId, original.Title, original.CreatedAt)
        {
            Files = [new("notebook.db", new FileInfo(database).Length, await Sha256.OfFileAsync(database))],
        };
        using (var archive = ZipFile.Open(packagePath, ZipArchiveMode.Create))
        {
            await archive.CreateEntryFromFileAsync(database, "notebook.db");
            await using var stream = archive.CreateEntry("manifest.json").Open();
            await JsonSerializer.SerializeAsync(stream, manifest, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        }

        using var staged = await new PinPackReader().OpenAsync(packagePath, Path.Combine(root, "library"));
        Assert.Equal(version, staged.Manifest.SchemaVersion);
        Assert.Equal(MediaKind.Movie, staged.Notebook.Kind);
        Assert.Null(staged.Notebook.MediaDetails);
        Assert.Empty(staged.Notebook.ReplacementOriginalCues);
        Assert.Empty(staged.Notebook.ImportedTranslationCues);
        Assert.Equal(MediaKind.Movie, (await new SqliteNotebookRepository().LoadAsync(staged.Commit()))?.Kind);
    }

    [Theory]
    [InlineData("../escape.wav")]
    [InlineData("audio/../escape.wav")]
    [InlineData("audio/../aaaa.wav")]
    [InlineData("audio/nested/aaaa.wav")]
    [InlineData("learning.db")]
    public async Task OpenAsync_RejectsUnexpectedPathsAndCleansStaging(string entry)
    {
        Directory.CreateDirectory(root);
        var pack = Path.Combine(root, "unsafe.pinpack");
        using (var zip = ZipFile.Open(pack, ZipArchiveMode.Create))
            zip.CreateEntry(entry);
        var library = Path.Combine(root, "library");

        await Assert.ThrowsAsync<InvalidDataException>(() => new PinPackReader().OpenAsync(pack, library));

        Assert.Empty(Directory.EnumerateFileSystemEntries(library));
    }

    [Theory]
    [InlineData("missing-db")]
    [InlineData("changed-db")]
    [InlineData("unknown-version")]
    [InlineData("mismatched-schema")]
    [InlineData("wrong-format")]
    [InlineData("nonstable-status")]
    [InlineData("duplicate")]
    public async Task OpenAsync_RejectsInvalidPackageAndCleansStaging(string problem)
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "invalid.pinpack");
        var notebook = new Notebook(Guid.NewGuid(), "Example", "en", "zh-Hant", [], DateTimeOffset.UnixEpoch);
        await new PinPackWriter().WriteAsync(notebook, path);
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            if (problem is "unknown-version" or "mismatched-schema" or "wrong-format" or "nonstable-status")
            {
                var manifest = zip.GetEntry("manifest.json")!;
                System.Text.Json.Nodes.JsonNode document;
                using (var stream = manifest.Open())
                    document = System.Text.Json.Nodes.JsonNode.Parse(stream)!;
                switch (problem)
                {
                    case "mismatched-schema":
                        document["schemaVersion"] = NotebookDatabase.SchemaVersion - 1;
                        break;
                    case "wrong-format":
                        document["format"] = "different.package";
                        break;
                    case "nonstable-status":
                        document["status"] = "preview";
                        break;
                    default:
                        document["formatVersion"] = 999;
                        break;
                }
                manifest.Delete();
                using var output = zip.CreateEntry("manifest.json").Open();
                await System.Text.Json.JsonSerializer.SerializeAsync(output, document);
            }
            else if (problem == "duplicate")
                zip.CreateEntry("notebook.db");
            else if (problem == "missing-db")
                zip.GetEntry("notebook.db")!.Delete();
            else
            {
                using var db = zip.GetEntry("notebook.db")!.Open();
                db.WriteByte(0);
            }
        }

        var library = Path.Combine(root, "library");
        await Assert.ThrowsAsync<InvalidDataException>(() => new PinPackReader().OpenAsync(path, library));
        Assert.Empty(Directory.EnumerateFileSystemEntries(library));
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
            Directory.Delete(root, recursive: true);
    }
}
