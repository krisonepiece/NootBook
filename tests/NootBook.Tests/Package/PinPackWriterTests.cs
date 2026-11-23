using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using NootBook.Domain.Dialogues;
using NootBook.Domain.Notebooks;
using NootBook.Package.Readers;
using NootBook.Package.Sqlite;
using NootBook.Package.Writers;
using Microsoft.Data.Sqlite;

namespace NootBook.Tests.Package;

public sealed class PinPackWriterTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "nootbook-package-" + Guid.NewGuid().ToString("N"));

    public PinPackWriterTests() => Directory.CreateDirectory(root);

    [Fact]
    public async Task WriteAsync_WithAudio_EmbedsClipsWithRelativePathsAndExcludesPrivateFiles()
    {
        var id = Guid.NewGuid();
        byte[] audioBytes = [1, 2, 3];
        Directory.CreateDirectory(Path.Combine(root, "audio"));
        await File.WriteAllBytesAsync(Path.Combine(root, "audio", "clip.opus"), audioBytes);
        await File.WriteAllTextAsync(Path.Combine(root, "job-state.json"), "private job data");
        await File.WriteAllTextAsync(Path.Combine(root, "learning.db"), "private learning data");
        var hash = Convert.ToHexString(SHA256.HashData(audioBytes)).ToLowerInvariant();
        var dialogue = new Dialogue(id, TimeSpan.Zero, TimeSpan.FromSeconds(1), "Hello", "你好").WithAudio(new AudioClip("audio/clip.opus", hash, 0, 1000, 1000));
        var package = Path.Combine(root, "result.pinpack");

        await new PinPackWriter().WriteAsync(NotebookOf(dialogue), package, root);

        using var archive = await ZipFile.OpenReadAsync(package);
        Assert.Equal(3, archive.Entries.Count);
        Assert.NotNull(archive.GetEntry($"audio/{id:N}.opus"));
        using var manifest = JsonDocument.Parse(await new StreamReader(await archive.GetEntry("manifest.json")!.OpenAsync()).ReadToEndAsync());
        Assert.Equal("with-audio", manifest.RootElement.GetProperty("exportMode").GetString());
        var db = Path.Combine(root, "extracted.db");
        await archive.GetEntry("notebook.db")!.ExtractToFileAsync(db);
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = db, Pooling = false }.ToString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT path FROM audio_clips";
        Assert.Equal($"audio/{id:N}.opus", await command.ExecuteScalarAsync());

        using var staged = await new PinPackReader().OpenAsync(package, Path.Combine(root, "imported"));
        var imported = staged.Commit();
        var restored = Assert.Single(staged.Notebook.Dialogues);
        Assert.Equal(id, restored.Id);
        Assert.Equal(hash, restored.Audio!.Sha256);
        Assert.Equal(audioBytes, await File.ReadAllBytesAsync(Path.Combine(imported, restored.Audio.Path)));
    }

    [Fact]
    public async Task WriteAsync_MissingAudio_PreservesExistingPackage()
    {
        var target = Path.Combine(root, "existing.pinpack");
        await File.WriteAllTextAsync(target, "previous valid output");
        var dialogue = new Dialogue(Guid.NewGuid(), TimeSpan.Zero, TimeSpan.FromSeconds(1), "Hello", null)
            .WithAudio(new AudioClip("audio/missing.opus", "00", 0, 1000, 1000));

        await Assert.ThrowsAsync<FileNotFoundException>(() => new PinPackWriter().WriteAsync(NotebookOf(dialogue), target, root));

        Assert.Equal("previous valid output", await File.ReadAllTextAsync(target));
    }

    [Theory]
    [InlineData("../outside.opus")]
    [InlineData("C:/private/clip.opus")]
    public async Task WriteAsync_AudioOutsideNotebookDirectory_ThrowsInvalidData(string path)
    {
        var dialogue = new Dialogue(Guid.NewGuid(), TimeSpan.Zero, TimeSpan.FromSeconds(1), "Hello", null)
            .WithAudio(new AudioClip(path, "00", 0, 1000, 1000));

        await Assert.ThrowsAsync<InvalidDataException>(() => new PinPackWriter().WriteAsync(NotebookOf(dialogue), Path.Combine(root, "out.pinpack"), root));
    }

    [Fact]
    public async Task WriteAsync_TextOnly_WritesMatchingManifestAndDatabaseSchema()
    {
        var path = Path.Combine(root, "text.pinpack");

        var notebook = NotebookOf(new Dialogue(Guid.NewGuid(), TimeSpan.Zero, TimeSpan.FromSeconds(1), "Hello", "你好"));
        notebook = notebook.SaveExpression(null, notebook.Dialogues[0].Id, "Hello", "hello", "問候")
            .DismissExpression(new(notebook.Dialogues[0].Id, "ignored draft"));
        await new PinPackWriter().WriteAsync(notebook, path);

        using var archive = await ZipFile.OpenReadAsync(path);
        Assert.NotNull(archive.GetEntry("notebook.db"));
        var manifest = await new StreamReader(await archive.GetEntry("manifest.json")!.OpenAsync()).ReadToEndAsync();
        Assert.Contains($"\"schemaVersion\": {NotebookDatabase.SchemaVersion}", manifest);
        Assert.Contains("\"exportMode\": \"text-only\"", manifest);
        var db = Path.Combine(root, "text.db");
        await archive.GetEntry("notebook.db")!.ExtractToFileAsync(db);
        var packaged = await NotebookDatabase.ReadAsync(db, CancellationToken.None);
        Assert.Equal(notebook.Expressions, packaged.Expressions);
        Assert.Equal(notebook.DismissedExpressions, packaged.DismissedExpressions);
        await using var connection = new SqliteConnection($"Data Source={db};Pooling=False");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        using var document = JsonDocument.Parse(manifest);
        Assert.Equal(document.RootElement.GetProperty("schemaVersion").GetInt64(), await command.ExecuteScalarAsync());
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, true);
        }
    }

    private static Notebook NotebookOf(Dialogue dialogue) => new(Guid.NewGuid(), "Demo", "en", "zh-Hant", [dialogue], DateTimeOffset.UtcNow);
}
