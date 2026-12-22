using NootBook.Application.Learning;
using Microsoft.Data.Sqlite;

namespace NootBook.Package.Sqlite;

public sealed partial class SqliteLearningStore
{
    /// <summary>File extension used for new NootBook personal backups.</summary>
    public const string BackupExtension = ".nootbackup";

    private const int LearningBackupIdentifier = 0x4C534C42;
    private const string ReviewFields = "id, notebook_id, card_id, reviewed_utc, rating, step, interval_days, version";

    /// <summary>Reads the review history in append order.</summary>
    public async Task<IReadOnlyList<ReviewEvent>> LoadReviewsAsync(CancellationToken token = default)
    {
        await using var connection = await OpenAsync(token);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {ReviewFields} FROM review_event ORDER BY sequence";
        var events = new List<ReviewEvent>();
        await using var result = await command.ExecuteReaderAsync(token);
        while (await result.ReadAsync(token))
            events.Add(ReadReview(result));
        return events;
    }

    /// <summary>Reads legacy pause flags retained for compatibility with existing backups.</summary>
    public async Task<HashSet<(Guid NotebookId, Guid CardId)>> LoadPausedReviewsAsync(CancellationToken token = default)
    {
        await using var db = await OpenAsync(token);
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT notebook_id, card_id FROM review_pause";
        var paused = new HashSet<(Guid, Guid)>();
        await using var rows = await command.ExecuteReaderAsync(token);
        while (await rows.ReadAsync(token))
            paused.Add((Guid.Parse(rows.GetString(0)), Guid.Parse(rows.GetString(1))));
        return paused;
    }

    /// <summary>Writes a legacy pause flag for backup compatibility.</summary>
    public async Task SetReviewPausedAsync(Guid notebook, Guid card, bool paused, CancellationToken token = default)
    {
        await using var db = await OpenAsync(token);
        await using var command = db.CreateCommand();
        command.CommandText = paused
            ? "INSERT INTO review_pause (notebook_id, card_id) VALUES ($notebook, $card) ON CONFLICT DO NOTHING"
            : "DELETE FROM review_pause WHERE notebook_id = $notebook AND card_id = $card";
        command.Parameters.AddWithValue("$notebook", notebook.ToString("D"));
        command.Parameters.AddWithValue("$card", card.ToString("D"));
        await command.ExecuteNonQueryAsync(token);
    }

    /// <summary>Appends one rating if the card is pinned and the prior event still matches.</summary>
    public async Task<ReviewEvent> RateAsync(Guid notebook, Guid card, Guid eventId, Guid? expectedPrevious,
        DateTimeOffset now, ReviewRating rating, CancellationToken token = default)
    {
        await using var db = await OpenAsync(token);
        await using var transaction = db.BeginTransaction();
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$notebook", notebook.ToString("D"));
        command.Parameters.AddWithValue("$card", card.ToString("D"));
        command.Parameters.AddWithValue("$id", eventId.ToString("D"));
        command.CommandText = $"SELECT {ReviewFields} FROM review_event WHERE id = $id AND notebook_id = $notebook AND card_id = $card";
        await using (var existing = await command.ExecuteReaderAsync(token))
            if (await existing.ReadAsync(token))
                return ReadReview(existing);

        command.Parameters.AddWithValue("$scope", CardScope(notebook).ToString("D"));
        command.CommandText = "SELECT 1 FROM my_pin WHERE scope_id = $scope AND item_id = $card";
        if (await command.ExecuteScalarAsync(token) is null)
            throw new InvalidOperationException("The card is no longer in the review collection.");

        command.CommandText = $"SELECT {ReviewFields} FROM review_event WHERE notebook_id = $notebook AND card_id = $card ORDER BY sequence DESC LIMIT 1";
        ReviewEvent? previous;
        await using (var rows = await command.ExecuteReaderAsync(token))
            previous = await rows.ReadAsync(token) ? ReadReview(rows) : null;
        if (previous?.Id != expectedPrevious)
            throw new InvalidOperationException("Review position changed. Reload the queue.");

        var review = ReviewScheduler.Record(eventId, notebook, card, now, rating, previous);
        command.CommandText = $"INSERT INTO review_event ({ReviewFields}) VALUES ($id,$notebook,$card,$utc,$rating,$step,$days,$version)";
        command.Parameters.AddWithValue("$utc", review.ReviewedUtc.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$rating", (int)rating);
        command.Parameters.AddWithValue("$step", review.Step);
        command.Parameters.AddWithValue("$days", review.IntervalDays);
        command.Parameters.AddWithValue("$version", review.ScheduleVersion);
        await command.ExecuteNonQueryAsync(token);
        await transaction.CommitAsync(token);
        return review;
    }

    /// <summary>Copies the private learning database to an independent backup file.</summary>
    public async Task BackupAsync(string file, CancellationToken token = default)
    {
        file = BackupPath(file);
        var temporary = $"{file}.{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var source = await OpenAsync(token))
            await using (var target = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = temporary, Pooling = false }.ToString()))
            {
                await target.OpenAsync(token);
                source.BackupDatabase(target);
                await using var marker = target.CreateCommand();
                marker.CommandText = $"PRAGMA application_id = {LearningBackupIdentifier}";
                await marker.ExecuteNonQueryAsync(token);
            }
            token.ThrowIfCancellationRequested();
            File.Move(temporary, file, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    /// <summary>
    /// Restores the private learning tables atomically from a marked backup. A live database that SQLite reports as
    /// corrupt is set aside next to the original, never deleted, once the backup has been restored into a fresh one.
    /// </summary>
    /// <returns>Where the corrupt database was kept, or null when the live database was restored in place.</returns>
    public async Task<string?> RestoreAsync(string file, CancellationToken token = default)
    {
        file = BackupPath(file);
        if (!File.Exists(file))
            throw new FileNotFoundException("Learning backup not found.", file);
        var version = await ValidateBackupAsync(file, token);
        if (!await IsCorruptAsync(token))
        {
            await RestoreTablesAsync(file, version, token);
            return null;
        }

        // The originals stay in place until a complete replacement exists.
        var fresh = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            await new SqliteLearningStore(fresh).RestoreTablesAsync(file, version, token);
            token.ThrowIfCancellationRequested();
            return ReplaceCorruptDatabase(fresh);
        }
        finally
        {
            foreach (var suffix in DatabaseFileSuffixes)
                File.Delete(fresh + suffix);
        }
    }

    // A leftover journal or write-ahead log would be replayed into the new database, so all of them move together.
    private static readonly string[] DatabaseFileSuffixes = ["-wal", "-shm", "-journal", ""];

    private string ReplaceCorruptDatabase(string fresh)
    {
        var aside = Path.Combine(Path.GetDirectoryName(path)!,
            $"{Path.GetFileNameWithoutExtension(path)}.corrupt-{DateTime.Now:yyyyMMdd-HHmmssfff}{Path.GetExtension(path)}");
        var moved = new List<string>();
        try
        {
            foreach (var suffix in DatabaseFileSuffixes.Where(suffix => File.Exists(path + suffix)))
            {
                File.Move(path + suffix, aside + suffix);
                moved.Add(suffix);
            }
            File.Move(fresh, path);
            return aside;
        }
        catch
        {
            foreach (var suffix in moved)
                File.Move(aside + suffix, path + suffix, overwrite: true);
            throw;
        }
    }

    /// <summary>Checks a backup on its own, so its errors are never mistaken for a problem with the live database.</summary>
    private static async Task<int> ValidateBackupAsync(string file, CancellationToken token)
    {
        try
        {
            await using var backup = new SqliteConnection(new SqliteConnectionStringBuilder
                { DataSource = file, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
            await backup.OpenAsync(token);
            await using var command = backup.CreateCommand();
            command.CommandText = "PRAGMA trusted_schema=OFF; PRAGMA application_id";
            if (Convert.ToInt64(await command.ExecuteScalarAsync(token)) != LearningBackupIdentifier)
                throw new InvalidDataException("Unrecognized learning backup.");
            command.CommandText = "PRAGMA quick_check";
            if (await command.ExecuteScalarAsync(token) as string != "ok")
                throw new InvalidDataException("The learning backup failed its integrity check.");
            command.CommandText = "PRAGMA user_version";
            var version = Convert.ToInt32(await command.ExecuteScalarAsync(token));
            if (version is < ReviewPauseSchemaVersion or > VideoPracticeSchemaVersion)
                throw new InvalidDataException("The learning backup format is unsupported.");
            return version;
        }
        catch (SqliteException exception) when (IsCorruption(exception))
        {
            throw new InvalidDataException("The learning backup failed its integrity check.", exception);
        }
    }

    /// <summary>
    /// Whether SQLite reports the live database itself as damaged. A locked or inaccessible file throws instead, and a
    /// database written by a newer version is never treated as corrupt.
    /// </summary>
    public async Task<bool> IsCorruptAsync(CancellationToken token = default)
    {
        if (!File.Exists(path))
            return false;
        // Opening a file that is not a database makes SQLite discard its write-ahead log, so look at the header first.
        if (!await HasSqliteHeaderAsync(token))
            return true;
        try
        {
            await using var live = new SqliteConnection(new SqliteConnectionStringBuilder
                { DataSource = path, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString());
            await live.OpenAsync(token);
            await using var command = live.CreateCommand();
            command.CommandText = "PRAGMA user_version";
            if (Convert.ToInt32(await command.ExecuteScalarAsync(token)) > VideoPracticeSchemaVersion)
                return false;
            command.CommandText = "PRAGMA quick_check";
            return await command.ExecuteScalarAsync(token) as string != "ok";
        }
        catch (SqliteException exception) when (IsCorruption(exception))
        {
            return true;
        }
    }

    // An empty file is a valid new database.
    private async Task<bool> HasSqliteHeaderAsync(CancellationToken token)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var header = new byte[16];
        var read = await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, token);
        return read == 0 || header.AsSpan(0, read).SequenceEqual("SQLite format 3\0"u8);
    }

    /// <summary>Whether a failed call to this store means that the private learning database is damaged.</summary>
    // SQLITE_CORRUPT and SQLITE_NOTADB.
    public static bool IsCorruption(Exception exception) => exception is SqliteException { SqliteErrorCode: 11 or 26 };

    private async Task RestoreTablesAsync(string file, int version, CancellationToken token)
    {
        await using var db = await OpenAsync(token);
        await using var command = db.CreateCommand();
        command.CommandText = "PRAGMA trusted_schema=OFF; ATTACH DATABASE $file AS snapshot;";
        command.Parameters.AddWithValue("$file", file);
        await command.ExecuteNonQueryAsync(token);

        await using var transaction = db.BeginTransaction();
        command.Transaction = transaction;
        command.CommandText = $"SELECT {ReviewFields} FROM snapshot.review_event";
        await using (var rows = await command.ExecuteReaderAsync(token))
            while (await rows.ReadAsync(token))
                _ = ReadReview(rows);
        command.CommandText = $"""
            DELETE FROM learning;
            INSERT INTO learning SELECT notebook_id, dialogue_id, note FROM snapshot.learning;
            DELETE FROM my_pin;
            INSERT INTO my_pin (scope_id, item_id, pinned_utc) SELECT scope_id, item_id, pinned_utc FROM snapshot.my_pin;
            DELETE FROM review_pause;
            INSERT INTO review_pause (notebook_id, card_id) SELECT notebook_id, card_id FROM snapshot.review_pause;
            DELETE FROM video_position;
            INSERT INTO video_position SELECT notebook_id, source_id, sha256, position_ms FROM snapshot.video_position;
            DELETE FROM review_event;
            INSERT INTO review_event (sequence, {ReviewFields}) SELECT sequence, {ReviewFields} FROM snapshot.review_event;
            """;
        await command.ExecuteNonQueryAsync(token);
        command.CommandText = "DELETE FROM practice_round; DELETE FROM practice_attempt; DELETE FROM difficult_dialogue;";
        await command.ExecuteNonQueryAsync(token);
        if (version >= PracticeSchemaVersion)
        {
            command.CommandText = """
                INSERT INTO practice_round SELECT slot, state FROM snapshot.practice_round;
                INSERT INTO practice_attempt SELECT id, result FROM snapshot.practice_attempt;
                INSERT INTO difficult_dialogue SELECT notebook_id, source_id, dialogue_id, fingerprint FROM snapshot.difficult_dialogue;
                """;
            await command.ExecuteNonQueryAsync(token);
        }
        command.CommandText = "DELETE FROM notebook_progress;";
        await command.ExecuteNonQueryAsync(token);
        if (version >= NotebookProgressSchemaVersion)
        {
            command.CommandText = "SELECT notebook_id, dialogue_id FROM snapshot.notebook_progress;";
            await using (var rows = await command.ExecuteReaderAsync(token))
                while (await rows.ReadAsync(token))
                    if (!Guid.TryParseExact(rows.GetString(0), "D", out _) ||
                        (!rows.IsDBNull(1) && !Guid.TryParseExact(rows.GetString(1), "D", out _)))
                        throw new InvalidDataException("The learning backup has invalid notebook progress identifiers.");
            command.CommandText = """
                INSERT INTO notebook_progress (notebook_id, completed, dialogue_id, studied_utc)
                SELECT notebook_id, completed, dialogue_id, studied_utc FROM snapshot.notebook_progress;
                """;
            await command.ExecuteNonQueryAsync(token);
        }
        await RestoreVideoPracticeAsync(command, version, token);
        // Backups made before the review switch existed have no exclusions, so every pin is scheduled again.
        command.CommandText = "DELETE FROM review_exclusion;";
        await command.ExecuteNonQueryAsync(token);
        command.CommandText = "SELECT 1 FROM snapshot.sqlite_master WHERE type = 'table' AND name = 'review_exclusion'";
        if (await command.ExecuteScalarAsync(token) is not null)
        {
            command.CommandText = "SELECT notebook_id, card_id FROM snapshot.review_exclusion;";
            await using (var rows = await command.ExecuteReaderAsync(token))
                while (await rows.ReadAsync(token))
                    if (!Guid.TryParseExact(rows.GetString(0), "D", out _) || !Guid.TryParseExact(rows.GetString(1), "D", out _))
                        throw new InvalidDataException("The learning backup has invalid review identifiers.");
            command.CommandText = """
                INSERT INTO review_exclusion (notebook_id, card_id) SELECT notebook_id, card_id FROM snapshot.review_exclusion;
                """;
            await command.ExecuteNonQueryAsync(token);
        }
        await transaction.CommitAsync(token);
    }

    private string BackupPath(string file)
    {
        var target = Path.GetFullPath(file);
        if (string.Equals(path, target, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Path.GetExtension(target), BackupExtension, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"Choose a separate {BackupExtension} backup file.", nameof(file));
        return target;
    }

    private static ReviewEvent ReadReview(SqliteDataReader row) => new(Guid.Parse(row.GetString(0)), Guid.Parse(row.GetString(1)),
        Guid.Parse(row.GetString(2)), DateTimeOffset.FromUnixTimeMilliseconds(row.GetInt64(3)), (ReviewRating)row.GetInt32(4),
        row.GetInt32(5), row.GetInt32(6), row.GetInt32(7));
}
