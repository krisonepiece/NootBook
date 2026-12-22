using Microsoft.Data.Sqlite;

using NootBook.Application.Common;

namespace NootBook.Package.Sqlite;

/// <summary>Personal learning records keyed by stable teaching content IDs.</summary>
public sealed partial class SqliteLearningStore(string? path = null)
{
    private const int PinSchemaVersion = 1;
    private const int ReviewPauseSchemaVersion = 2;
    private const int PracticeSchemaVersion = 3;
    private const int NotebookProgressSchemaVersion = 4;
    private const int VideoPracticeSchemaVersion = 5;
    private const string ReadLearningNotes = """
        SELECT learning.dialogue_id, my_pin.item_id IS NOT NULL, learning.note
        FROM learning LEFT JOIN my_pin
            ON my_pin.scope_id = learning.notebook_id AND my_pin.item_id = learning.dialogue_id
        WHERE learning.notebook_id = $notebook
        """;

    private readonly string path = Path.GetFullPath(path ?? LocalApplicationStorage.GetPath("learning.db"));

    /// <summary>Loads personal records for a notebook.</summary>
    public async Task<IReadOnlyDictionary<Guid, LearningNote>> LoadAsync(Guid notebookId, CancellationToken token = default)
    {
        await using var connection = await OpenAsync(token);
        await using var command = connection.CreateCommand();
        command.CommandText = ReadLearningNotes;
        command.Parameters.AddWithValue("$notebook", notebookId.ToString("D"));
        var result = new Dictionary<Guid, LearningNote>();
        await using var rows = await command.ExecuteReaderAsync(token);
        while (await rows.ReadAsync(token))
            result.Add(Guid.Parse(rows.GetString(0)), new(rows.GetBoolean(1), rows.GetString(2)));
        return result;
    }

    /// <summary>Saves a personal dialogue note and pin independently of the notebook.</summary>
    public async Task SaveAsync(Guid notebookId, Guid dialogueId, LearningNote note, CancellationToken token = default)
    {
        await using var connection = await OpenAsync(token);
        await using var transaction = connection.BeginTransaction();
        await WriteNoteAsync(connection, transaction, notebookId, dialogueId, note.Note, token);
        await WritePinAsync(connection, transaction, notebookId, dialogueId, note.IsPinned, token);
        await transaction.CommitAsync(token);
    }

    /// <summary>Gets the local playback position for these exact video bytes, in milliseconds.</summary>
    public async Task<long?> LoadVideoPositionAsync(Guid notebookId, Guid sourceId, string sha256, CancellationToken token = default)
    {
        await using var connection = await OpenAsync(token);
        await using var command = VideoPositionCommand(connection, notebookId, sourceId, sha256);
        command.CommandText = """
            SELECT position_ms FROM video_position WHERE notebook_id = $notebook AND source_id = $source AND sha256 = $sha256;
            """;
        return await command.ExecuteScalarAsync(token) as long?;
    }

    /// <summary>Saves local playback progress independently of the teaching content.</summary>
    public async Task SaveVideoPositionAsync(Guid notebookId, Guid sourceId, string sha256, long positionMs, CancellationToken token = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(positionMs);
        await using var connection = await OpenAsync(token);
        await using var command = VideoPositionCommand(connection, notebookId, sourceId, sha256);
        command.CommandText = """
            INSERT INTO video_position (notebook_id, source_id, sha256, position_ms) VALUES ($notebook, $source, $sha256, $position)
            ON CONFLICT (notebook_id, source_id, sha256) DO UPDATE SET position_ms = excluded.position_ms;
            """;
        command.Parameters.AddWithValue("$position", positionMs);
        await command.ExecuteNonQueryAsync(token);
    }

    private static SqliteCommand VideoPositionCommand(SqliteConnection connection, Guid notebookId, Guid sourceId, string sha256)
    {
        var command = connection.CreateCommand();
        command.Parameters.AddWithValue("$notebook", notebookId.ToString("D"));
        command.Parameters.AddWithValue("$source", sourceId.ToString("D"));
        command.Parameters.AddWithValue("$sha256", sha256);
        return command;
    }

    /// <summary>Imports selected note text in one transaction while preserving pins.</summary>
    public async Task MergeNotesAsync(Guid scope, IReadOnlyDictionary<Guid, string> selected,
        IReadOnlyDictionary<Guid, LearningNote> expected, CancellationToken token = default)
    {
        await using var connection = await OpenAsync(token);
        await using var transaction = connection.BeginTransaction();
        foreach (var (id, text) in selected)
        {
            await using var read = connection.CreateCommand();
            read.Transaction = transaction;
            read.CommandText = ReadLearningNotes + " AND learning.dialogue_id = $dialogue";
            read.Parameters.AddWithValue("$notebook", scope.ToString("D"));
            read.Parameters.AddWithValue("$dialogue", id.ToString("D"));
            LearningNote? current;
            await using (var rows = await read.ExecuteReaderAsync(token))
                current = await rows.ReadAsync(token) ? new(rows.GetBoolean(1), rows.GetString(2)) : null;
            if (current != expected.GetValueOrDefault(id))
                throw new IOException("Personal notes have changed. Preview the import again.");
            await WriteNoteAsync(connection, transaction, scope, id, text, token);
        }
        await transaction.CommitAsync(token);
    }

    private static async Task WriteNoteAsync(SqliteConnection connection, SqliteTransaction? transaction,
        Guid scope, Guid item, string note, CancellationToken token)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO learning (notebook_id, dialogue_id, note) VALUES ($scope, $item, $note)
            ON CONFLICT (notebook_id, dialogue_id) DO UPDATE SET note = excluded.note;
            """;
        command.Parameters.AddWithValue("$scope", scope.ToString("D"));
        command.Parameters.AddWithValue("$item", item.ToString("D"));
        command.Parameters.AddWithValue("$note", note);
        await command.ExecuteNonQueryAsync(token);
    }

    private static async Task WritePinAsync(SqliteConnection connection, SqliteTransaction transaction,
        Guid scope, Guid item, bool pinned, CancellationToken token)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = pinned ? """
            INSERT INTO my_pin (scope_id, item_id, pinned_utc) VALUES ($scope, $item, $now)
            ON CONFLICT (scope_id, item_id) DO NOTHING
            """ : "DELETE FROM my_pin WHERE scope_id = $scope AND item_id = $item";
        command.Parameters.AddWithValue("$scope", scope.ToString("D"));
        command.Parameters.AddWithValue("$item", item.ToString("D"));
        command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        await command.ExecuteNonQueryAsync(token);
    }

    private async Task<SqliteConnection> OpenAsync(CancellationToken token)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        try
        {
            await connection.OpenAsync(token);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS learning (
                    notebook_id TEXT NOT NULL,
                    dialogue_id TEXT NOT NULL,
                    favorite INTEGER NOT NULL CHECK (favorite IN (0, 1)),
                    note TEXT NOT NULL,
                    PRIMARY KEY (notebook_id, dialogue_id)
                );
                CREATE TABLE IF NOT EXISTS video_position (
                    notebook_id TEXT NOT NULL,
                    source_id TEXT NOT NULL,
                    sha256 TEXT NOT NULL,
                    position_ms INTEGER NOT NULL CHECK (position_ms >= 0),
                    PRIMARY KEY (notebook_id, source_id, sha256)
                );
                CREATE TABLE IF NOT EXISTS notebook_progress (
                    notebook_id TEXT PRIMARY KEY,
                    completed INTEGER NOT NULL CHECK (completed IN (0, 1)),
                    dialogue_id TEXT,
                    studied_utc INTEGER CHECK (studied_utc BETWEEN -62135596800000 AND 253402300799999)
                );
                CREATE TABLE IF NOT EXISTS review_event (
                    sequence INTEGER PRIMARY KEY,
                    id TEXT NOT NULL UNIQUE,
                    notebook_id TEXT NOT NULL,
                    card_id TEXT NOT NULL,
                    reviewed_utc INTEGER NOT NULL,
                    rating INTEGER NOT NULL CHECK (rating BETWEEN 0 AND 3),
                    step INTEGER NOT NULL CHECK (step BETWEEN 0 AND 6),
                    interval_days INTEGER NOT NULL CHECK (interval_days BETWEEN 0 AND 365),
                    version INTEGER NOT NULL CHECK (version > 0)
                );
                CREATE INDEX IF NOT EXISTS review_card ON review_event (notebook_id, card_id, sequence DESC);
                CREATE TABLE IF NOT EXISTS review_pause (
                    notebook_id TEXT NOT NULL,
                    card_id TEXT NOT NULL,
                    PRIMARY KEY (notebook_id, card_id)
                );
                CREATE TABLE IF NOT EXISTS review_exclusion (
                    notebook_id TEXT NOT NULL,
                    card_id TEXT NOT NULL,
                    PRIMARY KEY (notebook_id, card_id)
                );
                CREATE TABLE IF NOT EXISTS practice_round (slot TEXT PRIMARY KEY, state TEXT NOT NULL);
                CREATE TABLE IF NOT EXISTS practice_attempt (id TEXT PRIMARY KEY, result TEXT NOT NULL);
                CREATE TABLE IF NOT EXISTS difficult_dialogue (
                    notebook_id TEXT NOT NULL, source_id TEXT NOT NULL, dialogue_id TEXT NOT NULL,
                    fingerprint TEXT NOT NULL, PRIMARY KEY (notebook_id, source_id, dialogue_id)
                );
                """;
            await command.ExecuteNonQueryAsync(token);
            command.CommandText = "PRAGMA user_version";
            if (Convert.ToInt32(await command.ExecuteScalarAsync(token)) < VideoPracticeSchemaVersion)
            {
                await using var transaction = connection.BeginTransaction();
                command.Transaction = transaction;
                var version = Convert.ToInt32(await command.ExecuteScalarAsync(token));
                if (version < PinSchemaVersion)
                {
                    command.CommandText = """
                        CREATE TABLE my_pin (
                            scope_id TEXT NOT NULL,
                            item_id TEXT NOT NULL,
                            pinned_utc INTEGER,
                            PRIMARY KEY (scope_id, item_id)
                        );
                        INSERT INTO my_pin (scope_id, item_id)
                            SELECT notebook_id, dialogue_id FROM learning WHERE favorite = 1;
                        ALTER TABLE learning DROP COLUMN favorite;
                        """;
                    await command.ExecuteNonQueryAsync(token);
                }
                if (version < VideoPracticeSchemaVersion)
                {
                    command.CommandText = VideoPracticeSchema;
                    await command.ExecuteNonQueryAsync(token);
                    command.CommandText = $"PRAGMA user_version = {VideoPracticeSchemaVersion}";
                    await command.ExecuteNonQueryAsync(token);
                }
                await transaction.CommitAsync(token);
            }
            return connection;
        }
        catch (Exception exception)
        {
            await connection.DisposeAsync();
            if (exception is SqliteException error && IsCorruption(error))
                throw new LearningDataCorruptException(error);
            throw;
        }
    }
}

/// <summary>The private learning database is damaged. Restoring a personal backup replaces it.</summary>
public sealed class LearningDataCorruptException(SqliteException cause)
    : SqliteException(cause.Message, cause.SqliteErrorCode, cause.SqliteExtendedErrorCode);

/// <summary>Private pin state and note for a local learning item.</summary>
public sealed record LearningNote(bool IsPinned, string Note);

/// <summary>A personal reference to a local PinCard. Older pins have no recorded pin date.</summary>
public sealed record MyPin(Guid NotebookId, Guid CardId, DateTimeOffset? PinnedAt)
{
    /// <summary>Whether the pin takes part in scheduled review. Pins are scheduled unless the learner turned it off.</summary>
    public bool IsReviewScheduled { get; init; } = true;
}
