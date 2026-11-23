using System.Text.Json;
using NootBook.Application.Persistence;
using Microsoft.Data.Sqlite;

namespace NootBook.Infrastructure.Persistence;

/// <summary>Stores build checkpoints in the work directory's SQLite job database, falling back to legacy JSON files.</summary>
public sealed class SqliteWorkStore : JsonWorkStore
{
    /// <inheritdoc />
    public override async Task<WorkState?> LoadAsync(string directory, CancellationToken cancellationToken = default)
    {
        var path = Path.Combine(directory, WorkDirectoryLayout.JobsDatabase);
        if (!File.Exists(path))
            return await base.LoadAsync(directory, cancellationToken);

        await using var connection = CreateConnection(path, SqliteOpenMode.ReadOnly);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT payload FROM checkpoint WHERE id = 1;";
        if (await command.ExecuteScalarAsync(cancellationToken) is not string json)
            throw new InvalidDataException("The work database is missing its checkpoint.");

        var state = JsonSerializer.Deserialize<WorkState>(json, JsonFile.Options);
        return state is { Version: 1, Request: not null, Analyses: not null, Clips: not null, AudioRanges: not null }
            ? state : throw new InvalidDataException("The work database version or content is invalid.");
    }

    /// <inheritdoc />
    public override async Task SaveAsync(string directory, WorkState state, CancellationToken cancellationToken = default)
    {
        var path = Path.Combine(directory, WorkDirectoryLayout.JobsDatabase);
        await using var connection = CreateConnection(path, SqliteOpenMode.ReadWriteCreate);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = connection.BeginTransaction();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS checkpoint (id INTEGER PRIMARY KEY CHECK (id = 1), payload TEXT NOT NULL);
            INSERT INTO checkpoint (id, payload) VALUES (1, $payload)
            ON CONFLICT (id) DO UPDATE SET payload = excluded.payload;
            """;
        command.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(state, JsonFile.Options));
        await command.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static SqliteConnection CreateConnection(string path, SqliteOpenMode mode) =>
        new(new SqliteConnectionStringBuilder { DataSource = path, Mode = mode, Pooling = false }.ToString());
}
