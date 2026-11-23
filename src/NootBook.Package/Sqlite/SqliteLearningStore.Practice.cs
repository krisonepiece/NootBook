using System.Text.Json;
using NootBook.Application.Learning;

namespace NootBook.Package.Sqlite;

public sealed partial class SqliteLearningStore
{
    /// <summary>Remembers a difficult sentence without modifying or exporting the notebook.</summary>
    public async Task SaveDifficultDialogueAsync(DifficultDialogue dialogue, CancellationToken token = default)
    {
        await using var db = await OpenAsync(token);
        await using var command = db.CreateCommand();
        command.CommandText = """
            INSERT INTO difficult_dialogue VALUES ($notebook, $source, $dialogue, $fingerprint)
            ON CONFLICT(notebook_id, source_id, dialogue_id) DO UPDATE SET fingerprint = excluded.fingerprint;
            """;
        command.Parameters.AddWithValue("$notebook", dialogue.NotebookId.ToString("D"));
        command.Parameters.AddWithValue("$source", dialogue.SourceId.ToString("D"));
        command.Parameters.AddWithValue("$dialogue", dialogue.DialogueId.ToString("D"));
        command.Parameters.AddWithValue("$fingerprint", dialogue.Fingerprint);
        await command.ExecuteNonQueryAsync(token);
    }

    /// <summary>Returns the learner's difficult source references.</summary>
    public Task<IReadOnlyList<DifficultDialogue>> LoadDifficultDialoguesAsync(CancellationToken token = default) =>
        LoadDifficultDialoguesAsync(null, token);

    /// <summary>Returns difficult source references in one notebook.</summary>
    public async Task<IReadOnlyList<DifficultDialogue>> LoadDifficultDialoguesAsync(Guid? notebookId, CancellationToken token = default)
    {
        await using var db = await OpenAsync(token);
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT notebook_id, source_id, dialogue_id, fingerprint FROM difficult_dialogue";
        if (notebookId is { } id)
        {
            command.CommandText += " WHERE notebook_id = $notebook";
            command.Parameters.AddWithValue("$notebook", id.ToString("D"));
        }
        var items = new List<DifficultDialogue>();
        await using var rows = await command.ExecuteReaderAsync(token);
        while (await rows.ReadAsync(token))
            items.Add(new(Guid.Parse(rows.GetString(0)), Guid.Parse(rows.GetString(1)), Guid.Parse(rows.GetString(2)), rows.GetString(3)));
        return items;
    }

    /// <summary>Removes the learner's difficult-sentence marker for this source.</summary>
    public async Task RemoveDifficultDialogueAsync(Guid notebookId, Guid sourceId, Guid dialogueId, CancellationToken token = default)
    {
        await using var db = await OpenAsync(token);
        await using var command = db.CreateCommand();
        command.CommandText = """
            DELETE FROM difficult_dialogue WHERE notebook_id = $notebook AND source_id = $source AND dialogue_id = $dialogue;
            """;
        command.Parameters.AddWithValue("$notebook", notebookId.ToString("D"));
        command.Parameters.AddWithValue("$source", sourceId.ToString("D"));
        command.Parameters.AddWithValue("$dialogue", dialogueId.ToString("D"));
        await command.ExecuteNonQueryAsync(token);
    }
    /// <summary>Loads the last practice or today checkpoint without reading teaching content.</summary>
    public async Task<PracticeRound?> LoadPracticeRoundAsync(string slot, CancellationToken token = default)
    {
        await using var db = await OpenAsync(token);
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT state FROM practice_round WHERE slot = $slot";
        command.Parameters.AddWithValue("$slot", slot);
        return await command.ExecuteScalarAsync(token) is string json
            ? JsonSerializer.Deserialize<PracticeRound>(json) : null;
    }

    /// <summary>Saves a checkpoint and its immutable results atomically. Repeated saves cannot duplicate attempts.</summary>
    public async Task SavePracticeRoundAsync(string slot, PracticeRound round, CancellationToken token = default)
    {
        await using var db = await OpenAsync(token);
        await using var transaction = db.BeginTransaction();
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO practice_round (slot, state) VALUES ($slot, $state)
            ON CONFLICT(slot) DO UPDATE SET state = excluded.state;
            """;
        command.Parameters.AddWithValue("$slot", slot);
        command.Parameters.AddWithValue("$state", JsonSerializer.Serialize(round));
        await command.ExecuteNonQueryAsync(token);
        foreach (var attempt in round.Attempts)
        {
            command.Parameters.Clear();
            command.CommandText = "INSERT INTO practice_attempt (id, result) VALUES ($id, $result) ON CONFLICT DO NOTHING";
            command.Parameters.AddWithValue("$id", attempt.Id.ToString("D"));
            command.Parameters.AddWithValue("$result", JsonSerializer.Serialize(attempt));
            await command.ExecuteNonQueryAsync(token);
        }
        await transaction.CommitAsync(token);
    }

    /// <summary>Loads free-practice results without changing scheduled reviews.</summary>
    public async Task<IReadOnlyList<PracticeAttempt>> LoadPracticeAttemptsAsync(CancellationToken token = default)
    {
        await using var db = await OpenAsync(token);
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT result FROM practice_attempt ORDER BY rowid";
        var attempts = new List<PracticeAttempt>();
        await using var rows = await command.ExecuteReaderAsync(token);
        while (await rows.ReadAsync(token))
            attempts.Add(JsonSerializer.Deserialize<PracticeAttempt>(rows.GetString(0))
                ?? throw new InvalidDataException("Invalid practice result."));
        return attempts;
    }
}
