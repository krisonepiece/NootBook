using NootBook.Domain.Dialogues;
using NootBook.Domain.Media;
using NootBook.Domain.Notebooks;
using NootBook.Domain.Subtitles;
using NootBook.Package.Sqlite;
using Microsoft.Data.Sqlite;

namespace NootBook.Tests.Package;

public sealed class SqliteNotebookRepositoryTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "nootbook-repo-" + Guid.NewGuid().ToString("N"));

    public SqliteNotebookRepositoryTests() => Directory.CreateDirectory(root);

    [Fact]
    public async Task SaveAsync_ThenLoadAsync_RoundTripsContentAndOrder()
    {
        var repository = new SqliteNotebookRepository();
        var notebook = Sample();

        await repository.SaveAsync(root, notebook);
        var loaded = (await repository.LoadAsync(root))!;

        Assert.Equal(notebook.NotebookId, loaded.NotebookId);
        Assert.Equal("ja", loaded.SourceLanguage);
        Assert.Equal(notebook.Media, loaded.Media);
        Assert.Equal(notebook.Dialogues.Select(d => d.Id), loaded.Dialogues.Select(d => d.Id));
        Assert.Equal(notebook.Dialogues[0].Audio, loaded.Dialogues[0].Audio);
        Assert.Equal(["fixture"], loaded.Dialogues[0].Analysis!.Expressions);
        Assert.Equal(AlignmentStatus.NeedsReview, loaded.Dialogues[1].AlignmentStatus);
    }

    [Fact]
    public async Task EditMetadataAndTranslation_RoundTripsWithoutMediaAndKeepsDialogueIdentity()
    {
        var repository = new SqliteNotebookRepository();
        var notebook = Sample() with { Media = null };
        await repository.SaveAsync(root, notebook);
        var cue = new SubtitleCue(73, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(4), "再見");
        var details = new NotebookMediaDetails(Guid.NewGuid(), " Sea Breeze Radio ", 2, 10);
        await repository.EditAsync(root, notebook.Revision,
            current => current.UpdateMetadata(" Renamed ", "JA", "ZH-hant", MediaKind.Series, details) with
            {
                ImportedTranslationCues = [cue],
                ImportedTranslationFileName = "subtitles.zh-Hant.srt",
            });

        var loaded = Assert.IsType<Notebook>(await repository.LoadAsync(root));
        Assert.Equal(notebook.NotebookId, loaded.NotebookId);
        Assert.Equal("Renamed", loaded.Title);
        Assert.Equal("ja", loaded.SourceLanguage);
        Assert.Equal("zh-Hant", loaded.TargetLanguage);
        Assert.Equal(MediaKind.Series, loaded.Kind);
        Assert.Equal(details with { GroupName = "Sea Breeze Radio" }, loaded.MediaDetails);
        Assert.Equal(cue, Assert.Single(loaded.ImportedTranslationCues));
        Assert.Equal("subtitles.zh-Hant.srt", loaded.ImportedTranslationFileName);
        Assert.Equal(notebook.Dialogues.Select(line => line.Id), loaded.Dialogues.Select(line => line.Id));
        Assert.Null(loaded.Media);
    }

    [Fact]
    public async Task UpdateDialogueAsync_EditedTiming_PersistsEditAndRemovesStaleAudio()
    {
        var repository = new SqliteNotebookRepository();
        var notebook = Sample();
        await repository.SaveAsync(root, notebook);
        var first = notebook.Dialogues[0];

        await repository.UpdateDialogueAsync(root, first.Edit(first.Start, first.End + TimeSpan.FromSeconds(1), first.OriginalText, "修正"));

        var loaded = (await repository.LoadAsync(root))!;
        Assert.Equal(first.Id, loaded.Dialogues[0].Id);
        Assert.Equal("修正", loaded.Dialogues[0].Translation);
        Assert.Null(loaded.Dialogues[0].Audio);
        Assert.Equal(AlignmentStatus.Reviewed, loaded.Dialogues[0].AlignmentStatus);
    }

    [Fact]
    public async Task DeleteDialogueAsync_ExistingDialogue_RemovesContentAndDerivedRowsAndPersistsExclusion()
    {
        var repository = new SqliteNotebookRepository();
        var notebook = Sample();
        await repository.SaveAsync(root, notebook);

        await repository.DeleteDialogueAsync(root, notebook.Dialogues[0].Id);

        var loaded = (await repository.LoadAsync(root))!;
        Assert.Equal(notebook.Dialogues[1].Id, Assert.Single(loaded.Dialogues).Id);
        Assert.Equal(notebook.Dialogues[0].Id, Assert.Single(loaded.DeletedDialogueIds));
        await using var connection = new SqliteConnection($"Data Source={Path.Combine(root, "notebook.db")};Pooling=False");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT (SELECT COUNT(*) FROM analyses) + (SELECT COUNT(*) FROM audio_clips);";
        Assert.Equal(0L, await command.ExecuteScalarAsync());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task DeleteDialogueAsync_LegacyDatabase_LoadsAndUpgradesWithoutLosingContent(int version)
    {
        var repository = new SqliteNotebookRepository();
        var notebook = Sample();
        await repository.SaveAsync(root, notebook);
        await using (var connection = new SqliteConnection($"Data Source={Path.Combine(root, "notebook.db")};Pooling=False"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = $"DROP TABLE manual_dialogues; ALTER TABLE notebook DROP COLUMN revision; " +
                (version == 1 ? "DROP TABLE deleted_dialogues; " : "") + $"PRAGMA user_version = {version};";
            await command.ExecuteNonQueryAsync();
        }

        var legacy = (await repository.LoadAsync(root))!;
        Assert.Empty(legacy.DeletedDialogueIds);
        Assert.Equal(2, legacy.Dialogues.Count);
        await repository.DeleteDialogueAsync(root, legacy.Dialogues[1].Id);

        var loaded = (await repository.LoadAsync(root))!;
        Assert.Equal(notebook.Dialogues[0].Id, Assert.Single(loaded.Dialogues).Id);
        Assert.Equal(notebook.Dialogues[0].Audio, loaded.Dialogues[0].Audio);
        Assert.Equal(notebook.Dialogues[1].Id, Assert.Single(loaded.DeletedDialogueIds));
    }

    [Fact]
    public async Task DeleteDialogueAsync_MissingDialogue_LeavesNotebookUnchanged()
    {
        var repository = new SqliteNotebookRepository();
        var notebook = Sample();
        await repository.SaveAsync(root, notebook);

        await Assert.ThrowsAsync<KeyNotFoundException>(() => repository.DeleteDialogueAsync(root, Guid.NewGuid()));

        var loaded = (await repository.LoadAsync(root))!;
        Assert.Equal(2, loaded.Dialogues.Count);
        Assert.Empty(loaded.DeletedDialogueIds);
    }

    [Fact]
    public async Task EditAsync_StaleRevision_RejectsWithoutLosingNewerContent()
    {
        var repository = new SqliteNotebookRepository();
        var original = Sample();
        await repository.SaveAsync(root, original);
        var changed = await repository.EditAsync(root, original.Revision,
            n => n.SplitDialogue(n.Dialogues[0].Id, TimeSpan.FromSeconds(1.5), "Hello", "there", null, null));

        await Assert.ThrowsAsync<IOException>(() => repository.EditAsync(root, original.Revision, _ => original));

        var loaded = (await repository.LoadAsync(root))!;
        Assert.Equal(changed.Revision, loaded.Revision);
        Assert.Equal(changed.Dialogues.Select(d => d.Id), loaded.Dialogues.Select(d => d.Id));
        Assert.Equal(changed.ManualDialogueIds.Order(), loaded.ManualDialogueIds.Order());
        Assert.Equal(changed.DeletedDialogueIds, loaded.DeletedDialogueIds);
    }

    [Fact]
    public async Task EditAsync_ExpressionsAndDismissals_PersistAfterSourceRemovalAndReopen()
    {
        var repository = new SqliteNotebookRepository();
        var notebook = Sample();
        notebook = notebook.SaveExpression(null, notebook.Dialogues[0].Id, "こんにちは", "greeting", "問候");
        await repository.SaveAsync(root, notebook);
        var saved = await repository.EditAsync(root, notebook.Revision, n =>
            n.DismissExpression(new(n.Dialogues[0].Id, "another candidate")).RemoveDialogue(n.Dialogues[0].Id));

        var reopened = (await repository.LoadAsync(root))!;

        Assert.Equal(saved.Expressions, reopened.Expressions);
        Assert.Equal(saved.DismissedExpressions, reopened.DismissedExpressions);
        Assert.Equal("greeting", Assert.Single(reopened.Expressions).DictionaryForm);
        Assert.DoesNotContain(reopened.Dialogues, d => d.Id == reopened.Expressions[0].DialogueId);

    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task LoadAsync_LegacyAnalysisWithoutCards_UpgradesOnHumanEdit(int version)
    {
        var repository = new SqliteNotebookRepository();
        await repository.SaveAsync(root, Sample());
        await using (var connection = new SqliteConnection($"Data Source={Path.Combine(root, "notebook.db")};Pooling=False"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = (version == 3 ? "DROP TABLE expressions; DROP TABLE dismissed_expressions; " : "") +
                $"ALTER TABLE analyses DROP COLUMN cards_json; PRAGMA user_version = {version};";
            await command.ExecuteNonQueryAsync();
        }

        var old = (await repository.LoadAsync(root))!;
        Assert.Empty(old.Expressions);
        Assert.Equal("note", old.Dialogues[0].Analysis!.Explanation);
        Assert.Null(old.Dialogues[0].Analysis!.Cards);
        var updated = await repository.EditAsync(root, old.Revision,
            n => n.SaveExpression(null, n.Dialogues[0].Id, "こんにちは", null, "問候"));

        Assert.Equal(updated.Expressions, (await repository.LoadAsync(root))!.Expressions);
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, true);
        }
    }

    private static Notebook Sample()
    {
        var first = new Dialogue(Guid.NewGuid(), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), "こんにちは", "你好") { SourceCueSequences = [1] }
            .WithAnalysis(new AnalysisDraft("note", ["fixture"]))
            .WithAudio(new AudioClip("audio/a.opus", "ab", 900, 2100, 1200));
        var second = new Dialogue(Guid.NewGuid(), TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(4), "さようなら", null)
        {
            AlignmentStatus = AlignmentStatus.NeedsReview,
        };
        return new Notebook(Guid.NewGuid(), "Demo", "ja", "zh-Hant", [first, second], DateTimeOffset.UtcNow)
        {
            Media = new MediaItem(Guid.NewGuid(), "Demo", MediaKind.Movie, 10_000, "cd"),
        };
    }
}
