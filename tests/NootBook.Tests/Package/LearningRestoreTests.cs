using Microsoft.Data.Sqlite;
using NootBook.Package.Sqlite;

namespace NootBook.Tests.Package;

public sealed class LearningRestoreTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("nootbook-restore-test-").FullName;
    private readonly Guid notebook = Guid.NewGuid();
    private readonly Guid card = Guid.NewGuid();

    private string Live => Path.Combine(root, "learning.db");

    [Fact]
    public async Task UnreadableLiveDatabase_IsSetAsideWithItsSideFiles_AndTheBackupIsRestored()
    {
        var backup = await BackupAsync();
        await File.WriteAllTextAsync(Live, "this is not a database, but it is all the user has");
        await File.WriteAllTextAsync(Live + "-wal", "wal");
        await File.WriteAllTextAsync(Live + "-shm", "shm");
        var learning = new SqliteLearningStore(Live);

        var aside = await learning.RestoreAsync(backup);

        Assert.Equal(new LearningNote(true, "Kept"), await learning.LoadCardNoteAsync(notebook, card));
        Assert.Equal(aside, Assert.Single(Directory.GetFiles(root, "learning.corrupt-*.db")));
        Assert.StartsWith("this is not a database", await File.ReadAllTextAsync(aside!), StringComparison.Ordinal);
        Assert.Equal("wal", await File.ReadAllTextAsync(aside + "-wal"));
        Assert.Equal("shm", await File.ReadAllTextAsync(aside + "-shm"));
        Assert.Empty(Directory.GetFiles(root, "*.tmp*"));
    }

    [Fact]
    public async Task DamagedPagesBehindAReadableHeader_AreTreatedAsCorrupt()
    {
        var backup = await BackupAsync();
        var bytes = await File.ReadAllBytesAsync(Live);
        Array.Fill(bytes, (byte)0xA5, 4096, bytes.Length - 4096);
        await File.WriteAllBytesAsync(Live, bytes);

        var learning = new SqliteLearningStore(Live);
        await learning.RestoreAsync(backup);

        Assert.Equal(new LearningNote(true, "Kept"), await learning.LoadCardNoteAsync(notebook, card));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(Assert.Single(Directory.GetFiles(root, "learning.corrupt-*.db"))));
    }

    [Fact]
    public async Task BadBackup_LeavesACorruptLiveDatabaseWhereItWas()
    {
        var backup = await BackupAsync();
        await File.WriteAllTextAsync(Live, "damaged");
        var learning = new SqliteLearningStore(Live);

        var garbage = Path.Combine(root, "garbage.nootbackup");
        await File.WriteAllTextAsync(garbage, "not a backup either, although it has the right extension");
        await Assert.ThrowsAsync<InvalidDataException>(() => learning.RestoreAsync(garbage));

        // Passes the file-level checks but fails while its rows are being restored.
        await ExecuteAsync(backup, "INSERT INTO review_exclusion (notebook_id, card_id) VALUES ('bad', 'bad');");
        await Assert.ThrowsAsync<InvalidDataException>(() => learning.RestoreAsync(backup));

        Assert.Equal("damaged", await File.ReadAllTextAsync(Live));
        Assert.Equal(["garbage.nootbackup", "good.nootbackup", "learning.db"], Directory.GetFiles(root).Select(Path.GetFileName).Order());
    }

    [Fact]
    public async Task BadBackup_DoesNotTouchAHealthyLiveDatabase()
    {
        await BackupAsync();
        var garbage = Path.Combine(root, "garbage.nootbackup");
        await File.WriteAllTextAsync(garbage, "not a backup");
        var learning = new SqliteLearningStore(Live);

        await Assert.ThrowsAsync<InvalidDataException>(() => learning.RestoreAsync(garbage));

        Assert.Equal(new LearningNote(true, "Kept"), await learning.LoadCardNoteAsync(notebook, card));
        Assert.Empty(Directory.GetFiles(root, "learning.corrupt-*"));
    }

    [Fact]
    public async Task FailureWhileSettingAside_PutsTheOriginalFilesBack()
    {
        var backup = await BackupAsync();
        await File.WriteAllTextAsync(Live, "damaged");
        await File.WriteAllTextAsync(Live + "-wal", "wal");
        await File.WriteAllTextAsync(Live + "-shm", "shm");
        using (new FileStream(Live + "-shm", FileMode.Open, FileAccess.Read, FileShare.None))
            await Assert.ThrowsAsync<IOException>(() => new SqliteLearningStore(Live).RestoreAsync(backup));

        Assert.Equal("damaged", await File.ReadAllTextAsync(Live));
        Assert.Equal("wal", await File.ReadAllTextAsync(Live + "-wal"));
        Assert.Equal(["good.nootbackup", "learning.db", "learning.db-shm", "learning.db-wal"],
            Directory.GetFiles(root).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task ReadingADamagedDatabase_NamesTheLearningData()
    {
        await File.WriteAllTextAsync(Live, "this is not a database, but it is all the user has");
        var exception = await Assert.ThrowsAsync<LearningDataCorruptException>(() => new SqliteLearningStore(Live).LoadNotebookProgressAsync());
        Assert.True(SqliteLearningStore.IsCorruption(exception));
    }

    [Fact]
    public async Task LockedOrNewerDatabase_IsNeverSetAside()
    {
        var backup = await BackupAsync();
        var learning = new SqliteLearningStore(Live);
        using (new FileStream(Live, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            await Assert.ThrowsAsync<IOException>(() => learning.RestoreAsync(backup));
        Assert.Empty(Directory.GetFiles(root, "learning.corrupt-*"));

        // Even a damaged database is left alone when it was written by a newer version.
        await ExecuteAsync(Live, "PRAGMA user_version = 99;");
        var bytes = await File.ReadAllBytesAsync(Live);
        Array.Fill(bytes, (byte)0xA5, 4096, bytes.Length - 4096);
        await File.WriteAllBytesAsync(Live, bytes);
        await Assert.ThrowsAnyAsync<SqliteException>(() => learning.RestoreAsync(backup));
        Assert.Empty(Directory.GetFiles(root, "learning.corrupt-*"));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(Live));
    }

    [Fact]
    public async Task HealthyLiveDatabase_IsRestoredInPlace()
    {
        var backup = await BackupAsync();
        var learning = new SqliteLearningStore(Live);
        await learning.SaveCardNoteAsync(notebook, card, "Changed");

        await learning.RestoreAsync(backup);

        Assert.Equal(new LearningNote(true, "Kept"), await learning.LoadCardNoteAsync(notebook, card));
        Assert.Empty(Directory.GetFiles(root, "learning.corrupt-*"));
    }

    private async Task<string> BackupAsync()
    {
        var learning = new SqliteLearningStore(Live);
        await learning.SetCardPinnedAsync(notebook, card, true);
        await learning.SaveCardNoteAsync(notebook, card, "Kept");
        var backup = Path.Combine(root, "good.nootbackup");
        await learning.BackupAsync(backup);
        return backup;
    }

    private static async Task ExecuteAsync(string file, string sql)
    {
        await using var database = new SqliteConnection($"Data Source={file};Pooling=False");
        await database.OpenAsync();
        await using var command = database.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    public void Dispose() => Directory.Delete(root, recursive: true);
}
