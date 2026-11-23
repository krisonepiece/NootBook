using System.Globalization;
using System.Text.Json;
using NootBook.Domain.Dialogues;
using NootBook.Domain.Expressions;
using NootBook.Domain.Media;
using NootBook.Domain.Notebooks;
using NootBook.Domain.Subtitles;
using Microsoft.Data.Sqlite;

namespace NootBook.Package.Sqlite;

/// <summary>
/// <c>notebook.db</c> schema (Microsoft.Data.Sqlite), with read support for older versions. The same schema is used by the local work directory and
/// inside a PinPack, so exporting is a copy with private data removed rather than a format conversion.
/// </summary>
public static class NotebookDatabase
{
    /// <summary>Schema version stored in <c>PRAGMA user_version</c>.</summary>
    public const int SchemaVersion = 11;
    internal const int MinimumPackageSchemaVersion = 8;

    private const string Schema = """
        CREATE TABLE notebook (
            id TEXT PRIMARY KEY,
            title TEXT NOT NULL,
            source_language TEXT NOT NULL,
            target_language TEXT NOT NULL,
            created_at TEXT NOT NULL,
            analysis_provider TEXT NOT NULL,
            revision INTEGER NOT NULL DEFAULT 0,
            kind TEXT NOT NULL,
            imported_translation_cues TEXT NOT NULL,
            imported_translation_filename TEXT,
            media_details TEXT,
            original_subtitle_cues TEXT NOT NULL,
            original_subtitle_filename TEXT);
        CREATE TABLE media_items (
            id TEXT PRIMARY KEY,
            title TEXT NOT NULL,
            kind TEXT NOT NULL,
            duration_ms INTEGER NOT NULL,
            sha256 TEXT NOT NULL);
        CREATE TABLE dialogues (
            id TEXT PRIMARY KEY,
            sort_order INTEGER NOT NULL,
            start_ms INTEGER NOT NULL CHECK(start_ms >= 0),
            end_ms INTEGER NOT NULL CHECK(end_ms > start_ms),
            original_text TEXT NOT NULL,
            translation TEXT,
            alignment_status TEXT NOT NULL,
            source_cues_json TEXT NOT NULL,
            translation_cues_json TEXT NOT NULL);
        CREATE TABLE analyses (
            dialogue_id TEXT PRIMARY KEY REFERENCES dialogues(id) ON DELETE CASCADE,
            explanation TEXT NOT NULL,
            expressions_json TEXT NOT NULL,
            cards_json TEXT);
        CREATE TABLE audio_clips (
            dialogue_id TEXT PRIMARY KEY REFERENCES dialogues(id) ON DELETE CASCADE,
            path TEXT NOT NULL,
            sha256 TEXT NOT NULL,
            start_ms INTEGER NOT NULL,
            end_ms INTEGER NOT NULL,
            duration_ms INTEGER NOT NULL);
        CREATE TABLE deleted_dialogues (
            id TEXT PRIMARY KEY);
        CREATE TABLE manual_dialogues (
            id TEXT PRIMARY KEY REFERENCES dialogues(id) ON DELETE CASCADE);
        CREATE TABLE expressions (
            id TEXT PRIMARY KEY,
            dialogue_id TEXT NOT NULL,
            source_text TEXT NOT NULL,
            quote TEXT NOT NULL,
            dictionary_form TEXT,
            meaning TEXT,
            UNIQUE(dialogue_id, quote));
        CREATE TABLE dismissed_expressions (
            dialogue_id TEXT NOT NULL,
            text TEXT NOT NULL,
            PRIMARY KEY(dialogue_id, text));
        CREATE TABLE notebook_sources (id TEXT PRIMARY KEY, payload TEXT NOT NULL);
        """;

    /// <summary>Creates a new database file at <paramref name="path"/> containing <paramref name="notebook"/>.</summary>
    public static async Task CreateAsync(string path, Notebook notebook, CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(notebook.Kind))
            throw new InvalidDataException("The notebook media kind is invalid.");
        ValidateSubtitleTrack(notebook.ImportedTranslationCues, notebook.ImportedTranslationFileName);
        ValidateSubtitleTrack(notebook.ReplacementOriginalCues, notebook.OriginalSubtitleFileName);
        var mediaDetails = ValidateMediaDetails(notebook.Kind, notebook.MediaDetails);
        await using var connection = await OpenAsync(path, cancellationToken);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
        await ExecuteAsync(connection, transaction, $"{Schema} PRAGMA user_version = {SchemaVersion};", cancellationToken);
        await ExecuteAsync(
            connection,
            transaction,
            "INSERT INTO notebook VALUES ($id, $title, $source, $target, $created, $provider, $revision, $kind, $cues, $filename, $details, $originalCues, $originalFile);",
            cancellationToken,
            ("$id", notebook.NotebookId.ToString()),
            ("$title", notebook.Title),
            ("$source", notebook.SourceLanguage),
            ("$target", notebook.TargetLanguage),
            ("$created", notebook.CreatedAt.ToString("O", CultureInfo.InvariantCulture)),
            ("$provider", notebook.AnalysisProvider),
            ("$revision", notebook.Revision),
            ("$kind", notebook.Kind.ToString()),
            ("$cues", JsonSerializer.Serialize(notebook.ImportedTranslationCues)),
            ("$filename", notebook.ImportedTranslationFileName),
            ("$details", mediaDetails is null ? null : JsonSerializer.Serialize(mediaDetails)),
            ("$originalCues", JsonSerializer.Serialize(notebook.ReplacementOriginalCues)),
            ("$originalFile", notebook.OriginalSubtitleFileName));
        if (notebook.Media is { } media)
        {
            await ExecuteAsync(
                connection,
                transaction,
                "INSERT INTO media_items VALUES ($id, $title, $kind, $duration, $sha);",
                cancellationToken,
                ("$id", media.Id.ToString()),
                ("$title", media.Title),
                ("$kind", media.Kind.ToString()),
                ("$duration", media.DurationMs),
                ("$sha", media.Sha256));
        }

        for (var i = 0; i < notebook.Dialogues.Count; i++)
        {
            await InsertDialogueAsync(connection, transaction, notebook.Dialogues[i], i, cancellationToken);
        }
        foreach (var current in notebook.Sources)
        {
            ValidateSubtitleTrack(current.ImportedTranslationCues, current.TranslationSubtitleFileName);
            ValidateSubtitleTrack(current.ReplacementOriginalCues, current.OriginalSubtitleFileName);
            var source = current with
            {
                MediaDetails = ValidateMediaDetails(current.Kind ?? current.Media?.Kind ?? MediaKind.Video, current.MediaDetails),
            };
            await ExecuteAsync(connection, transaction, "INSERT INTO notebook_sources VALUES ($id, $payload);",
                cancellationToken, ("$id", source.Id.ToString()), ("$payload", JsonSerializer.Serialize(source)));
        }

        await ExecuteAsync(connection, transaction, "CREATE TABLE final_explanations (dialogue_id TEXT PRIMARY KEY, explanation TEXT NOT NULL);", cancellationToken);
        await ExecuteAsync(connection, transaction, "CREATE TABLE study_cards (id TEXT PRIMARY KEY, payload TEXT NOT NULL);", cancellationToken);
        foreach (var card in notebook.PinCards)
        {
            card.EnsureValid();
            await ExecuteAsync(connection, transaction, "INSERT INTO study_cards VALUES ($id, $payload);",
                cancellationToken, ("$id", card.Id.ToString()), ("$payload", JsonSerializer.Serialize(card)));
        }
        foreach (var (id, explanation) in notebook.FinalExplanations)
        {
            await ExecuteAsync(connection, transaction, "INSERT INTO final_explanations VALUES ($id, $text);",
                cancellationToken, ("$id", id.ToString()), ("$text", explanation));
        }

        foreach (var id in notebook.DeletedDialogueIds)
        {
            await ExecuteAsync(connection, transaction, "INSERT INTO deleted_dialogues VALUES ($id);", cancellationToken, ("$id", id.ToString()));
        }

        foreach (var id in notebook.ManualDialogueIds)
        {
            await ExecuteAsync(connection, transaction, "INSERT INTO manual_dialogues VALUES ($id);", cancellationToken, ("$id", id.ToString()));
        }

        foreach (var expression in notebook.Expressions)
        {
            expression.EnsureValid();
            await ExecuteAsync(connection, transaction, "INSERT INTO expressions VALUES ($id, $dialogue, $source, $quote, $form, $meaning);",
                cancellationToken, ("$id", expression.Id.ToString()), ("$dialogue", expression.DialogueId.ToString()),
                ("$source", expression.SourceText), ("$quote", expression.Quote),
                ("$form", expression.DictionaryForm), ("$meaning", expression.Meaning));
        }

        foreach (var key in notebook.DismissedExpressions)
        {
            await ExecuteAsync(connection, transaction, "INSERT INTO dismissed_expressions VALUES ($dialogue, $text);",
                cancellationToken, ("$dialogue", key.DialogueId.ToString()), ("$text", key.Text));
        }

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Reads the notebook stored at <paramref name="path"/>.</summary>
    /// <exception cref="InvalidDataException">The schema version is unsupported or the content is invalid.</exception>
    public static Task<Notebook> ReadAsync(string path, CancellationToken cancellationToken) =>
        ReadAsync(path, null, cancellationToken);

    internal static Task<Notebook> ReadPackageAsync(string path, int expectedVersion, CancellationToken cancellationToken) =>
        ReadAsync(path, expectedVersion, cancellationToken);

    private static async Task<Notebook> ReadAsync(string path, int? expectedVersion, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(path, cancellationToken, SqliteOpenMode.ReadOnly);
        var version = Convert.ToInt32(await ScalarAsync(connection, "PRAGMA user_version;", cancellationToken), CultureInfo.InvariantCulture);
        if (version is < 1 or > SchemaVersion || (expectedVersion is { } expected && expected != version))
        {
            throw new InvalidDataException($"Unsupported notebook.db schema version {version}.");
        }

        if (expectedVersion is not null &&
            !Equals(await ScalarAsync(connection, "PRAGMA integrity_check(1);", cancellationToken), "ok"))
            throw new InvalidDataException("The study package database is corrupted.");

        var studyCards = new List<PinCard>();
        if (version >= 7)
        {
            await foreach (var row in QueryAsync(connection, "SELECT id, payload FROM study_cards ORDER BY rowid;", cancellationToken))
            {
                var card = JsonSerializer.Deserialize<PinCard>(row.GetString(1)) ?? throw new InvalidDataException("The study card content is invalid.");
                card.EnsureValid();
                if (card.Id != Guid.Parse(row.GetString(0)))
                    throw new InvalidDataException("The study card ID does not match its database row.");
                studyCards.Add(card);
            }
        }

        var finalExplanations = new Dictionary<Guid, string>();
        if (version >= 6)
        {
            await foreach (var row in QueryAsync(connection, "SELECT dialogue_id, explanation FROM final_explanations;", cancellationToken))
                finalExplanations.Add(Guid.Parse(row.GetString(0)), row.GetString(1));
        }

        var analyses = new Dictionary<string, AnalysisDraft>();
        await foreach (var row in QueryAsync(connection,
            $"SELECT dialogue_id, explanation, expressions_json, {(version >= 5 ? "cards_json" : "NULL")} FROM analyses;", cancellationToken))
        {
            analyses[row.GetString(0)] = new AnalysisDraft(row.GetString(1), JsonSerializer.Deserialize<string[]>(row.GetString(2)) ?? [])
            {
                Cards = row.IsDBNull(3) ? null : JsonSerializer.Deserialize<LearningCard[]>(row.GetString(3)),
            };
        }

        var audio = new Dictionary<string, AudioClip>();
        await foreach (var row in QueryAsync(
            connection, "SELECT dialogue_id, path, sha256, start_ms, end_ms, duration_ms FROM audio_clips;", cancellationToken))
        {
            audio[row.GetString(0)] = new AudioClip(row.GetString(1), row.GetString(2), row.GetInt64(3), row.GetInt64(4), row.GetInt64(5));
        }

        var dialogues = new List<Dialogue>();
        await foreach (var row in QueryAsync(
            connection,
            "SELECT id, start_ms, end_ms, original_text, translation, alignment_status, source_cues_json, translation_cues_json " +
            "FROM dialogues ORDER BY sort_order;",
            cancellationToken))
        {
            var id = row.GetString(0);
            dialogues.Add(new Dialogue(
                Guid.Parse(id),
                TimeSpan.FromMilliseconds(row.GetInt64(1)),
                TimeSpan.FromMilliseconds(row.GetInt64(2)),
                row.GetString(3),
                row.IsDBNull(4) ? null : row.GetString(4))
            {
                AlignmentStatus = Enum.Parse<AlignmentStatus>(row.GetString(5)),
                SourceCueSequences = JsonSerializer.Deserialize<int[]>(row.GetString(6)) ?? [],
                TranslationCueSequences = JsonSerializer.Deserialize<int[]>(row.GetString(7)) ?? [],
                Analysis = analyses.GetValueOrDefault(id),
                Audio = audio.GetValueOrDefault(id),
            });
        }

        MediaItem? media = null;
        await foreach (var row in QueryAsync(connection, "SELECT id, title, kind, duration_ms, sha256 FROM media_items LIMIT 1;", cancellationToken))
        {
            media = new MediaItem(Guid.Parse(row.GetString(0)), row.GetString(1), Enum.Parse<MediaKind>(row.GetString(2)), row.GetInt64(3), row.GetString(4));
        }

        var sources = new List<NotebookSource>();
        if (version >= 8)
        {
            var linked = new HashSet<Guid>();
            var linkedCards = new HashSet<Guid>();
            var dialogueIds = dialogues.Select(dialogue => dialogue.Id).ToHashSet();
            var cardIds = studyCards.Select(card => card.Id).ToHashSet();
            await foreach (var row in QueryAsync(connection, "SELECT id, payload FROM notebook_sources ORDER BY rowid;", cancellationToken))
            {
                var source = JsonSerializer.Deserialize<NotebookSource>(row.GetString(1));
                if (source is null || source.Id == Guid.Empty || source.Id != Guid.Parse(row.GetString(0)) ||
                    source.NotebookId == Guid.Empty || string.IsNullOrWhiteSpace(source.Title) || source.DialogueOrigins is null ||
                    source.Kind is { } sourceKind && !Enum.IsDefined(sourceKind) ||
                    source.DialogueOrigins.Any(pair => !dialogueIds.Contains(pair.Key) || pair.Value is not { Length: > 0 } ||
                        pair.Value.Contains(Guid.Empty) || !linked.Add(pair.Key)) ||
                    source.CardIds?.Any(id => !cardIds.Contains(id) || !linkedCards.Add(id)) == true)
                    throw new InvalidDataException("The notebook source information is invalid.");
                ValidateSubtitleTrack(source.ImportedTranslationCues, source.TranslationSubtitleFileName);
                ValidateSubtitleTrack(source.ReplacementOriginalCues, source.OriginalSubtitleFileName);
                sources.Add(source with
                {
                    MediaDetails = ValidateMediaDetails(source.Kind ?? source.Media?.Kind ?? MediaKind.Video, source.MediaDetails),
                });
            }
        }

        var deletedIds = new List<Guid>();
        if (version >= 2)
        {
            await foreach (var row in QueryAsync(connection, "SELECT id FROM deleted_dialogues ORDER BY id;", cancellationToken))
            {
                deletedIds.Add(Guid.Parse(row.GetString(0)));
            }
        }

        var manualIds = new List<Guid>();
        if (version >= 3)
        {
            await foreach (var row in QueryAsync(connection, "SELECT id FROM manual_dialogues ORDER BY id;", cancellationToken))
            {
                manualIds.Add(Guid.Parse(row.GetString(0)));
            }
        }

        var expressions = new List<NotebookExpression>();
        var dismissed = new List<ExpressionCandidateKey>();
        if (version >= 4)
        {
            await foreach (var row in QueryAsync(connection,
                "SELECT id, dialogue_id, source_text, quote, dictionary_form, meaning FROM expressions ORDER BY rowid;", cancellationToken))
            {
                var expression = new NotebookExpression(Guid.Parse(row.GetString(0)), Guid.Parse(row.GetString(1)), row.GetString(2),
                    row.GetString(3), row.IsDBNull(4) ? null : row.GetString(4), row.IsDBNull(5) ? null : row.GetString(5));
                expression.EnsureValid();
                expressions.Add(expression);
            }

            await foreach (var row in QueryAsync(connection, "SELECT dialogue_id, text FROM dismissed_expressions;", cancellationToken))
            {
                dismissed.Add(new(Guid.Parse(row.GetString(0)), row.GetString(1)));
            }
        }

        await foreach (var row in QueryAsync(
            connection,
            $"SELECT id, title, source_language, target_language, created_at, analysis_provider, {(version >= 3 ? "revision" : "0")}, " +
            $"{(version >= 9 ? "kind, imported_translation_cues, imported_translation_filename" : "NULL, '[]', NULL")}, " +
            $"{(version >= 10 ? "media_details" : "NULL")}, " +
            $"{(version >= 11 ? "original_subtitle_cues, original_subtitle_filename" : "'[]', NULL")} FROM notebook LIMIT 1;",
            cancellationToken))
        {
            var provider = row.GetString(5);
            var hasPlaceholderAnalysis = provider.StartsWith("mock", StringComparison.OrdinalIgnoreCase);
            var kind = media?.Kind ?? (sources.Count > 0 ? MediaKind.Mixed : MediaKind.Video);
            if (!row.IsDBNull(7) && (!Enum.TryParse(row.GetString(7), out kind) || !Enum.IsDefined(kind)))
                throw new InvalidDataException("The notebook media kind is invalid.");
            var importedTranslations = JsonSerializer.Deserialize<SubtitleCue[]>(row.GetString(8))
                ?? throw new InvalidDataException("The imported translation track is invalid.");
            var translationFileName = row.IsDBNull(9) ? null : row.GetString(9);
            ValidateSubtitleTrack(importedTranslations, translationFileName);
            var replacementOriginals = JsonSerializer.Deserialize<SubtitleCue[]>(row.GetString(11))
                ?? throw new InvalidDataException("The original subtitle replacement is invalid.");
            var originalFileName = row.IsDBNull(12) ? null : row.GetString(12);
            ValidateSubtitleTrack(replacementOriginals, originalFileName);
            return new Notebook(
                Guid.Parse(row.GetString(0)),
                row.GetString(1),
                row.GetString(2),
                row.GetString(3),
                hasPlaceholderAnalysis ? dialogues.Select(dialogue => dialogue with { Analysis = null }).ToArray() : dialogues,
                DateTimeOffset.Parse(row.GetString(4), CultureInfo.InvariantCulture))
            {
                AnalysisProvider = hasPlaceholderAnalysis ? "none" : provider,
                Media = media,
                Kind = kind,
                MediaDetails = row.IsDBNull(10) ? null
                    : ValidateMediaDetails(kind, JsonSerializer.Deserialize<NotebookMediaDetails>(row.GetString(10))),
                ImportedTranslationCues = importedTranslations,
                ImportedTranslationFileName = translationFileName,
                ReplacementOriginalCues = replacementOriginals,
                OriginalSubtitleFileName = originalFileName,
                DeletedDialogueIds = deletedIds,
                ManualDialogueIds = manualIds,
                Revision = row.GetInt64(6),
                Expressions = expressions,
                DismissedExpressions = dismissed,
                FinalExplanations = finalExplanations,
                PinCards = studyCards,
                Sources = sources,
            };
        }

        throw new InvalidDataException("notebook.db has no notebook row.");
    }

    private static void ValidateSubtitleTrack(IReadOnlyList<SubtitleCue>? cues, string? fileName)
    {
        if (fileName is not null && (string.IsNullOrWhiteSpace(fileName) ||
            fileName.IndexOfAny(['/', '\\', ':']) >= 0 || fileName is "." or ".."))
            throw new InvalidDataException("A subtitle track must contain a filename without a directory.");
        var sequences = new HashSet<int>();
        if (cues is null || cues.Any(cue => cue is null || cue.Sequence <= 0 || cue.Start < TimeSpan.Zero ||
            cue.End <= cue.Start || cue.Start.Ticks % TimeSpan.TicksPerMillisecond != 0 ||
            cue.End.Ticks % TimeSpan.TicksPerMillisecond != 0 ||
            string.IsNullOrWhiteSpace(cue.Text) || !sequences.Add(cue.Sequence)))
            throw new InvalidDataException("The stored subtitle cues are invalid.");
    }

    private static NotebookMediaDetails? ValidateMediaDetails(MediaKind kind, NotebookMediaDetails? details)
    {
        try
        {
            return NotebookMediaDetails.Normalize(kind, details);
        }
        catch (ArgumentException exception)
        {
            throw new InvalidDataException("The notebook media details are invalid.", exception);
        }
    }

    private static async Task InsertDialogueAsync(
        SqliteConnection connection, SqliteTransaction transaction, Dialogue dialogue, int sortOrder, CancellationToken cancellationToken)
    {
        var id = dialogue.Id.ToString();
        await ExecuteAsync(
            connection,
            transaction,
            "INSERT INTO dialogues VALUES ($id, $order, $start, $end, $original, $translation, $status, $sourceCues, $targetCues);",
            cancellationToken,
            ("$id", id),
            ("$order", sortOrder),
            ("$start", dialogue.Range.StartMs),
            ("$end", dialogue.Range.EndMs),
            ("$original", dialogue.OriginalText),
            ("$translation", dialogue.Translation),
            ("$status", dialogue.AlignmentStatus.ToString()),
            ("$sourceCues", JsonSerializer.Serialize(dialogue.SourceCueSequences)),
            ("$targetCues", JsonSerializer.Serialize(dialogue.TranslationCueSequences)));
        if (dialogue.Analysis is { } analysis)
        {
            await ExecuteAsync(
                connection,
                transaction,
                "INSERT INTO analyses VALUES ($id, $explanation, $expressions, $cards);",
                cancellationToken,
                ("$id", id),
                ("$explanation", analysis.Explanation),
                ("$expressions", JsonSerializer.Serialize(analysis.Expressions)),
                ("$cards", analysis.Cards is null ? null : JsonSerializer.Serialize(analysis.Cards)));
        }

        if (dialogue.Audio is { } audio)
        {
            await ExecuteAsync(
                connection,
                transaction,
                "INSERT INTO audio_clips VALUES ($id, $path, $sha, $start, $end, $duration);",
                cancellationToken,
                ("$id", id),
                ("$path", audio.Path),
                ("$sha", audio.Sha256),
                ("$start", audio.StartMs),
                ("$end", audio.EndMs),
                ("$duration", audio.DurationMs));
        }
    }

    private static async Task<SqliteConnection> OpenAsync(string path, CancellationToken cancellationToken,
        SqliteOpenMode mode = SqliteOpenMode.ReadWriteCreate)
    {
        // Pooling off so the file can be replaced or zipped right after the connection is disposed.
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false, Mode = mode }.ToString());
        await connection.OpenAsync(cancellationToken);
        await using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON; PRAGMA trusted_schema = OFF;";
        await pragma.ExecuteNonQueryAsync(cancellationToken);
        return connection;
    }

    private static async Task ExecuteAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string sql,
        CancellationToken cancellationToken,
        params (string Name, object? Value)[] parameters)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<object?> ScalarAsync(
        SqliteConnection connection,
        string sql,
        CancellationToken cancellationToken,
        SqliteTransaction? transaction = null,
        params (string Name, object? Value)[] parameters)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return await command.ExecuteScalarAsync(cancellationToken);
    }

    private static async IAsyncEnumerable<SqliteDataReader> QueryAsync(
        SqliteConnection connection, string sql, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            yield return reader;
        }
    }
}
