using Microsoft.Data.Sqlite;
using NootBook.Package.Sqlite;

namespace NootBook.Tests.Package;

public sealed class VideoPracticeStoreTests : IDisposable
{
    private static readonly string VideoHash = new('a', 64);
    private static readonly string OtherVideoHash = new('b', 64);
    private readonly string root = Path.Combine(Path.GetTempPath(), "NootBook-VideoPractice-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task CompletionRequiresNinetyPercentOfDistinctPlaybackAndRecordsOnce()
    {
        var dbPath = Path.Combine(root, "store.db");
        var store = new SqliteLearningStore(dbPath);
        var round = Guid.NewGuid();
        await store.SaveVideoPracticeAsync(VideoHash, new(round, [new(0, 600)]));
        var reopened = new SqliteLearningStore(dbPath);
        var resumed = await reopened.LoadVideoPracticeAsync(VideoHash.ToUpperInvariant());
        Assert.Equal(0, resumed.CompletedCount);
        Assert.Equal(round, resumed.Progress!.RoundId);
        Assert.Equal(new VideoPracticeInterval(0, 600), Assert.Single(resumed.Progress.Intervals));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            reopened.CompleteVideoPracticeAsync(VideoHash, new(round, [new(500, 899)]), 1000));
        Assert.Equal(600, (await reopened.LoadVideoPracticeAsync(VideoHash)).Progress!.GetCoveredMilliseconds(1000));
        Assert.Equal(1, await reopened.CompleteVideoPracticeAsync(VideoHash, new(round, [new(500, 900)]), 1000));
        Assert.Equal(1, await store.CompleteVideoPracticeAsync(VideoHash, new(round, []), 1000));
        await store.SaveVideoPracticeAsync(VideoHash, new(round, [new(0, 600)]));
        Assert.Equal(new VideoPracticeState(1, null), await store.LoadVideoPracticeAsync(VideoHash));
        Assert.Equal(new VideoPracticeState(0, null), await store.LoadVideoPracticeAsync(OtherVideoHash));
    }

    [Fact]
    public async Task CheckpointsMergeByRoundAndDoNotReplaceAnotherUnfinishedRound()
    {
        var store = new SqliteLearningStore(Path.Combine(root, "store.db"));
        var round = Guid.NewGuid();
        await store.SaveVideoPracticeAsync(VideoHash, new(round, [new(600, 800), new(0, 250)]));
        await store.SaveVideoPracticeAsync(VideoHash, new(round, [new(200, 600)]));
        var current = (await store.LoadVideoPracticeAsync(VideoHash)).Progress!;
        Assert.Equal(new VideoPracticeInterval(0, 800), Assert.Single(current.Intervals));

        var differentRound = new VideoPracticeProgress(Guid.NewGuid(), [new(0, 1000)]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveVideoPracticeAsync(VideoHash, differentRound));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.CompleteVideoPracticeAsync(VideoHash, differentRound, 1000));
        Assert.Equal(round, (await store.LoadVideoPracticeAsync(VideoHash)).Progress!.RoundId);
        Assert.Equal(1, await store.CompleteVideoPracticeAsync(VideoHash, new(round, [new(800, 900)]), 1000));
        await store.SaveVideoPracticeAsync(VideoHash, differentRound);
        Assert.Equal(differentRound.RoundId, (await store.LoadVideoPracticeAsync(VideoHash)).Progress!.RoundId);
        Assert.Equal(2, await store.CompleteVideoPracticeAsync(VideoHash, differentRound, 1000));
    }

    [Fact]
    public async Task BackupRestoresCountsAndCheckpointsAndLegacyBackupClearsBoth()
    {
        var dbPath = Path.Combine(root, "store.db");
        var store = new SqliteLearningStore(dbPath);
        var notebook = Guid.NewGuid();
        await store.SaveVideoPositionAsync(notebook, Guid.Empty, VideoHash, 1234);
        var legacy = Path.Combine(root, "legacy.nootbackup");
        await store.BackupAsync(legacy);
        await using (var database = new SqliteConnection($"Data Source={legacy};Pooling=False"))
        {
            await database.OpenAsync();
            await using var command = database.CreateCommand();
            command.CommandText = """
                DROP TABLE video_practice_completion;
                DROP TABLE video_practice_progress;
                PRAGMA user_version = 4;
                """;
            await command.ExecuteNonQueryAsync();
        }
        var legacyLive = Path.Combine(root, "legacy.db");
        File.Copy(legacy, legacyLive);
        var upgraded = new SqliteLearningStore(legacyLive);
        Assert.Equal(new VideoPracticeState(0, null), await upgraded.LoadVideoPracticeAsync(VideoHash));
        Assert.Equal(1234, await upgraded.LoadVideoPositionAsync(notebook, Guid.Empty, VideoHash));

        await store.CompleteVideoPracticeAsync(VideoHash, new(Guid.NewGuid(), [new(0, 900)]), 1000);
        var round = Guid.NewGuid();
        await store.SaveVideoPracticeAsync(VideoHash, new(round, [new(0, 400)]));
        var backup = Path.Combine(root, "current.nootbackup");
        await store.BackupAsync(backup);
        await store.CompleteVideoPracticeAsync(VideoHash, new(round, [new(400, 1000)]), 1000);
        await store.RestoreAsync(backup);
        var restored = await store.LoadVideoPracticeAsync(VideoHash);
        Assert.Equal(1, restored.CompletedCount);
        Assert.Equal(round, restored.Progress!.RoundId);
        Assert.Equal(new VideoPracticeInterval(0, 400), Assert.Single(restored.Progress.Intervals));
        await store.RestoreAsync(legacy);
        Assert.Equal(new VideoPracticeState(0, null), await store.LoadVideoPracticeAsync(VideoHash));
        Assert.Equal(1234, await store.LoadVideoPositionAsync(notebook, Guid.Empty, VideoHash));
    }

    [Fact]
    public async Task InvalidCheckpointInBackupLeavesCurrentSnapshotIntact()
    {
        var store = new SqliteLearningStore(Path.Combine(root, "store.db"));
        var notebook = Guid.NewGuid();
        var round = Guid.NewGuid();
        await store.SaveVideoPositionAsync(notebook, Guid.Empty, VideoHash, 100);
        await store.SaveVideoPracticeAsync(VideoHash, new(round, [new(0, 100)]));
        var backup = Path.Combine(root, "invalid.nootbackup");
        await store.BackupAsync(backup);
        await using (var database = new SqliteConnection($"Data Source={backup};Pooling=False"))
        {
            await database.OpenAsync();
            await using var command = database.CreateCommand();
            command.CommandText = "UPDATE video_practice_progress SET intervals = '[null]';";
            await command.ExecuteNonQueryAsync();
        }

        await store.SaveVideoPositionAsync(notebook, Guid.Empty, VideoHash, 234);
        await store.CompleteVideoPracticeAsync(VideoHash, new(round, [new(0, 1000)]), 1000);
        await Assert.ThrowsAsync<InvalidDataException>(() => store.RestoreAsync(backup));
        Assert.Equal(new VideoPracticeState(1, null), await store.LoadVideoPracticeAsync(VideoHash));
        Assert.Equal(234, await store.LoadVideoPositionAsync(notebook, Guid.Empty, VideoHash));
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
            Directory.Delete(root, recursive: true);
    }
}
