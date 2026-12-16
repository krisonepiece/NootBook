using System.Security.Cryptography;
using System.Text;

namespace NootBook.Package.Sqlite;

public sealed partial class SqliteLearningStore
{
    // Keep the scope used by existing personal card notes and backups.
    private static Guid CardScope(Guid notebook) => new(SHA256.HashData(
        Encoding.UTF8.GetBytes($"study-cards:{notebook:D}")).AsSpan(0, 16));

    /// <summary>Reads personal records for the cards in one notebook.</summary>
    public Task<IReadOnlyDictionary<Guid, LearningNote>> LoadCardNotesAsync(Guid notebook, CancellationToken token = default) =>
        LoadAsync(CardScope(notebook), token);

    /// <summary>Imports personal card notes while preserving collection status.</summary>
    public Task MergeCardNotesAsync(Guid notebook, IReadOnlyDictionary<Guid, string> selected,
        IReadOnlyDictionary<Guid, LearningNote> expected, CancellationToken token = default) =>
        MergeNotesAsync(CardScope(notebook), selected, expected, token);

    /// <summary>Reads one card's personal note and collection status.</summary>
    public async Task<LearningNote?> LoadCardNoteAsync(Guid notebook, Guid card, CancellationToken token = default)
    {
        await using var db = await OpenAsync(token);
        await using var command = db.CreateCommand();
        command.CommandText = ReadLearningNotes + " AND learning.dialogue_id = $card";
        command.Parameters.AddWithValue("$notebook", CardScope(notebook).ToString("D"));
        command.Parameters.AddWithValue("$card", card.ToString("D"));
        await using var row = await command.ExecuteReaderAsync(token);
        return await row.ReadAsync(token) ? new(row.GetBoolean(1), row.GetString(2)) : null;
    }

    /// <summary>Reads personal pins for the given notebooks in one pass.</summary>
    public async Task<IReadOnlyList<MyPin>> LoadMyPinsAsync(IEnumerable<Guid> notebooks,
        CancellationToken token = default)
    {
        var scopes = notebooks.Distinct().ToDictionary(CardScope);
        var pins = new List<MyPin>();
        if (scopes.Count == 0)
            return pins;

        await using var db = await OpenAsync(token);
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT scope_id, item_id, pinned_utc FROM my_pin";
        await using (var rows = await command.ExecuteReaderAsync(token))
            while (await rows.ReadAsync(token))
                if (scopes.TryGetValue(Guid.Parse(rows.GetString(0)), out var notebook))
                    pins.Add(new(notebook, Guid.Parse(rows.GetString(1)),
                        rows.IsDBNull(2) ? null : DateTimeOffset.FromUnixTimeMilliseconds(rows.GetInt64(2))));
        var excluded = await LoadReviewExclusionsAsync(db, token);
        return excluded.Count == 0 ? pins
            : pins.Select(pin => excluded.Contains((pin.NotebookId, pin.CardId)) ? pin with { IsReviewScheduled = false } : pin).ToList();
    }

    /// <summary>
    /// Keeps a pinned card in the collection while taking it out of scheduled review, or puts it back.
    /// The choice survives unpinning so undoing an unpin restores it.
    /// </summary>
    public async Task SetCardReviewScheduledAsync(Guid notebook, Guid card, bool scheduled, CancellationToken token = default)
    {
        await using var db = await OpenAsync(token);
        await using var command = db.CreateCommand();
        command.CommandText = scheduled
            ? "DELETE FROM review_exclusion WHERE notebook_id = $notebook AND card_id = $card"
            : "INSERT INTO review_exclusion (notebook_id, card_id) VALUES ($notebook, $card) ON CONFLICT DO NOTHING";
        command.Parameters.AddWithValue("$notebook", notebook.ToString("D"));
        command.Parameters.AddWithValue("$card", card.ToString("D"));
        await command.ExecuteNonQueryAsync(token);
    }

    private static async Task<HashSet<(Guid, Guid)>> LoadReviewExclusionsAsync(Microsoft.Data.Sqlite.SqliteConnection db,
        CancellationToken token)
    {
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT notebook_id, card_id FROM review_exclusion";
        var excluded = new HashSet<(Guid, Guid)>();
        await using var rows = await command.ExecuteReaderAsync(token);
        while (await rows.ReadAsync(token))
            excluded.Add((Guid.Parse(rows.GetString(0)), Guid.Parse(rows.GetString(1))));
        return excluded;
    }

    /// <summary>Changes collection status without overwriting the card's note.</summary>
    public async Task SetCardPinnedAsync(Guid notebook, Guid card, bool pinned, CancellationToken token = default)
    {
        await using var db = await OpenAsync(token);
        await using var transaction = db.BeginTransaction();
        var scope = CardScope(notebook);
        if (pinned)
        {
            await using var command = db.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO learning (notebook_id, dialogue_id, note) VALUES ($scope, $card, '')
                ON CONFLICT (notebook_id, dialogue_id) DO NOTHING
                """;
            command.Parameters.AddWithValue("$scope", scope.ToString("D"));
            command.Parameters.AddWithValue("$card", card.ToString("D"));
            await command.ExecuteNonQueryAsync(token);
        }
        await WritePinAsync(db, transaction, scope, card, pinned, token);
        await transaction.CommitAsync(token);
    }

    /// <summary>Saves a card's note without overwriting its collection status.</summary>
    public async Task SaveCardNoteAsync(Guid notebook, Guid card, string note, CancellationToken token = default)
    {
        await using var db = await OpenAsync(token);
        await WriteNoteAsync(db, null, CardScope(notebook), card, note, token);
    }
}
