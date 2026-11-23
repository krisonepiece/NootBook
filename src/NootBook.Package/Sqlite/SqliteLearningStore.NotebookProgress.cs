namespace NootBook.Package.Sqlite;

/// <summary>A notebook's personal learning progress, independent of its teaching contents.</summary>
public sealed record NotebookStudyProgress(bool IsCompleted, Guid? DialogueId, DateTimeOffset? LastStudiedAt, long? VideoPositionMs)
{
    /// <summary>Whether the notebook has a recorded playback or subtitle position.</summary>
    public bool HasActivity => LastStudiedAt.HasValue || VideoPositionMs > 0;
}

public sealed partial class SqliteLearningStore
{
    /// <summary>Loads subtitle resume markers, completion and recorded video activity for the shelf.</summary>
    public async Task<IReadOnlyDictionary<Guid, NotebookStudyProgress>> LoadNotebookProgressAsync(CancellationToken token = default)
    {
        await using var db = await OpenAsync(token);
        await using var command = db.CreateCommand();
        command.CommandText = """
            WITH video AS (
                SELECT notebook_id, MAX(position_ms) AS position_ms FROM video_position
                WHERE position_ms > 0 GROUP BY notebook_id
            ), ids AS (
                SELECT notebook_id FROM notebook_progress UNION SELECT notebook_id FROM video
            )
            SELECT ids.notebook_id, COALESCE(progress.completed, 0), progress.dialogue_id, progress.studied_utc, video.position_ms
            FROM ids LEFT JOIN notebook_progress AS progress USING (notebook_id) LEFT JOIN video USING (notebook_id);
            """;
        var progress = new Dictionary<Guid, NotebookStudyProgress>();
        await using var rows = await command.ExecuteReaderAsync(token);
        while (await rows.ReadAsync(token))
        {
            progress.Add(Guid.Parse(rows.GetString(0)), new(rows.GetBoolean(1),
                rows.IsDBNull(2) ? null : Guid.Parse(rows.GetString(2)),
                rows.IsDBNull(3) ? null : DateTimeOffset.FromUnixTimeMilliseconds(rows.GetInt64(3)),
                rows.IsDBNull(4) ? null : rows.GetInt64(4)));
        }
        return progress;
    }

    /// <summary>Saves an explicit completion mark while retaining any saved resume position.</summary>
    public async Task SetNotebookCompletedAsync(Guid notebookId, bool completed, CancellationToken token = default)
    {
        await using var db = await OpenAsync(token);
        await using var command = db.CreateCommand();
        command.CommandText = """
            INSERT INTO notebook_progress (notebook_id, completed) VALUES ($id, $completed)
            ON CONFLICT (notebook_id) DO UPDATE SET completed = excluded.completed;
            """;
        command.Parameters.AddWithValue("$id", notebookId.ToString("D"));
        command.Parameters.AddWithValue("$completed", completed);
        await command.ExecuteNonQueryAsync(token);
    }

    /// <summary>Saves the subtitle to resume, favoring newer interactions if writes finish out of order.</summary>
    public async Task SaveSubtitlePositionAsync(Guid notebookId, Guid dialogueId, DateTimeOffset studiedAt, CancellationToken token = default)
    {
        await using var db = await OpenAsync(token);
        await using var command = db.CreateCommand();
        command.CommandText = """
            INSERT INTO notebook_progress (notebook_id, completed, dialogue_id, studied_utc) VALUES ($id, 0, $line, $time)
            ON CONFLICT (notebook_id) DO UPDATE SET dialogue_id = excluded.dialogue_id, studied_utc = excluded.studied_utc
            WHERE notebook_progress.studied_utc IS NULL OR excluded.studied_utc >= notebook_progress.studied_utc;
            """;
        command.Parameters.AddWithValue("$id", notebookId.ToString("D"));
        command.Parameters.AddWithValue("$line", dialogueId.ToString("D"));
        command.Parameters.AddWithValue("$time", studiedAt.ToUnixTimeMilliseconds());
        await command.ExecuteNonQueryAsync(token);
    }
}
