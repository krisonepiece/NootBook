using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace NootBook.Package.Sqlite;

/// <summary>A half-open interval of played video time in milliseconds.</summary>
public sealed record VideoPracticeInterval(long StartMs, long EndMs);

/// <summary>The played ranges of an unfinished 100LS round.</summary>
public sealed record VideoPracticeProgress(Guid RoundId, IReadOnlyList<VideoPracticeInterval> Intervals)
{
    /// <summary>Minimum percent of distinct played time required to complete a round.</summary>
    public const int CompletionThresholdPercent = 90;

    /// <summary>Returns unique covered milliseconds bounded by the media duration.</summary>
    public long GetCoveredMilliseconds(long durationMs)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(durationMs);
        return MergeIntervals(Intervals)
            .Sum(interval => Math.Min(interval.EndMs, durationMs) - Math.Min(interval.StartMs, durationMs));
    }

    /// <summary>Tests the exact coverage ratio without rounding displayed percentages.</summary>
    public bool MeetsCompletionThreshold(long durationMs) => durationMs > 0 &&
        GetCoveredMilliseconds(durationMs) * 100m >= durationMs * (decimal)CompletionThresholdPercent;

    /// <summary>Unions overlapping or adjacent ranges and returns them in playback order.</summary>
    public static IReadOnlyList<VideoPracticeInterval> MergeIntervals(IEnumerable<VideoPracticeInterval> intervals)
    {
        ArgumentNullException.ThrowIfNull(intervals);
        var ordered = intervals.ToArray();
        if (ordered.Any(interval => interval is null || interval.StartMs < 0 || interval.EndMs <= interval.StartMs))
            throw new ArgumentException("Video practice intervals must have increasing nonnegative endpoints.", nameof(intervals));
        var merged = new List<VideoPracticeInterval>();
        foreach (var interval in ordered.OrderBy(interval => interval.StartMs))
        {
            if (merged.Count == 0 || interval.StartMs > merged[^1].EndMs)
                merged.Add(interval);
            else if (interval.EndMs > merged[^1].EndMs)
                merged[^1] = merged[^1] with { EndMs = interval.EndMs };
        }
        return merged;
    }
}

/// <summary>The completed round count and optional unfinished round for a video.</summary>
public sealed record VideoPracticeState(int CompletedCount, VideoPracticeProgress? Progress);

public sealed partial class SqliteLearningStore
{
    private const string VideoPracticeSchema = """
        CREATE TABLE IF NOT EXISTS video_practice_progress (
            sha256 TEXT NOT NULL PRIMARY KEY,
            round_id TEXT NOT NULL,
            intervals TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS video_practice_completion (
            sha256 TEXT NOT NULL,
            round_id TEXT NOT NULL,
            completed_utc INTEGER NOT NULL CHECK (completed_utc BETWEEN -62135596800000 AND 253402300799999),
            PRIMARY KEY (sha256, round_id)
        );
        """;

    /// <summary>Loads the 100LS count and unfinished round for the exact video bytes.</summary>
    public async Task<VideoPracticeState> LoadVideoPracticeAsync(string sha256, CancellationToken token = default)
    {
        sha256 = NormalizeVideoFingerprint(sha256);
        await using var db = await OpenAsync(token);
        await using var command = CreateVideoPracticeCommand(db, null, sha256);
        command.CommandText = """
            SELECT (SELECT COUNT(*) FROM video_practice_completion WHERE sha256 = $sha256), round_id, intervals
            FROM (SELECT 1)
            LEFT JOIN video_practice_progress ON sha256 = $sha256;
            """;
        await using var records = await command.ExecuteReaderAsync(token);
        await records.ReadAsync(token);
        return new(records.GetInt32(0), records.IsDBNull(1) ? null : ReadVideoPracticeProgress(records, 1));
    }

    /// <summary>Saves an unfinished round and merges new ranges with previous checkpoints.</summary>
    public async Task SaveVideoPracticeAsync(string sha256, VideoPracticeProgress progress, CancellationToken token = default)
    {
        sha256 = NormalizeVideoFingerprint(sha256);
        progress = NormalizeVideoPracticeProgress(progress);
        await using var db = await OpenAsync(token);
        await using var transaction = db.BeginTransaction();
        await using var command = CreateVideoPracticeCommand(db, transaction, sha256, progress.RoundId);
        if (await VideoPracticeRoundCompletedAsync(command, token))
            return;

        progress = await MergeSavedVideoPracticeAsync(command, progress, token);
        command.CommandText = """
            INSERT INTO video_practice_progress (sha256, round_id, intervals) VALUES ($sha256, $round, $intervals)
            ON CONFLICT (sha256) DO UPDATE SET intervals = excluded.intervals;
            """;
        command.Parameters.AddWithValue("$intervals", JsonSerializer.Serialize(progress.Intervals));
        await command.ExecuteNonQueryAsync(token);
        await transaction.CommitAsync(token);
    }

    /// <summary>Records an eligible round once, clears its checkpoint and returns the total count.</summary>
    public async Task<int> CompleteVideoPracticeAsync(string sha256, VideoPracticeProgress progress, long durationMs,
        CancellationToken token = default)
    {
        sha256 = NormalizeVideoFingerprint(sha256);
        progress = NormalizeVideoPracticeProgress(progress);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(durationMs);
        await using var db = await OpenAsync(token);
        await using var transaction = db.BeginTransaction();
        await using var command = CreateVideoPracticeCommand(db, transaction, sha256, progress.RoundId);
        if (!await VideoPracticeRoundCompletedAsync(command, token))
        {
            progress = await MergeSavedVideoPracticeAsync(command, progress, token);
            if (!progress.MeetsCompletionThreshold(durationMs))
                throw new InvalidOperationException("The video practice round has insufficient playback coverage.");

            command.CommandText = """
                INSERT INTO video_practice_completion (sha256, round_id, completed_utc) VALUES ($sha256, $round, $now);
                DELETE FROM video_practice_progress WHERE sha256 = $sha256 AND round_id = $round;
                """;
            command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            await command.ExecuteNonQueryAsync(token);
        }
        command.CommandText = "SELECT COUNT(*) FROM video_practice_completion WHERE sha256 = $sha256;";
        var count = Convert.ToInt32(await command.ExecuteScalarAsync(token));
        await transaction.CommitAsync(token);
        return count;
    }

    private static SqliteCommand CreateVideoPracticeCommand(SqliteConnection db, SqliteTransaction? transaction, string sha256,
        Guid? roundId = null)
    {
        var command = db.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$sha256", sha256);
        if (roundId is { } round)
            command.Parameters.AddWithValue("$round", round.ToString("D"));
        return command;
    }

    private static async Task<bool> VideoPracticeRoundCompletedAsync(SqliteCommand command, CancellationToken token)
    {
        command.CommandText = "SELECT 1 FROM video_practice_completion WHERE sha256 = $sha256 AND round_id = $round;";
        return await command.ExecuteScalarAsync(token) is not null;
    }

    private static async Task<VideoPracticeProgress> MergeSavedVideoPracticeAsync(SqliteCommand command,
        VideoPracticeProgress progress, CancellationToken token)
    {
        command.CommandText = "SELECT round_id, intervals FROM video_practice_progress WHERE sha256 = $sha256;";
        await using var rows = await command.ExecuteReaderAsync(token);
        if (!await rows.ReadAsync(token))
            return progress;
        var saved = ReadVideoPracticeProgress(rows, 0);
        if (saved.RoundId != progress.RoundId)
            throw new InvalidOperationException("Another video practice round is already in progress.");
        return progress with { Intervals = VideoPracticeProgress.MergeIntervals(saved.Intervals.Concat(progress.Intervals)) };
    }

    private static VideoPracticeProgress ReadVideoPracticeProgress(SqliteDataReader rows, int column)
    {
        try
        {
            var round = Guid.ParseExact(rows.GetString(column), "D");
            var intervals = JsonSerializer.Deserialize<VideoPracticeInterval[]>(rows.GetString(column + 1));
            return NormalizeVideoPracticeProgress(new(round, intervals ?? throw new InvalidDataException("Video practice ranges are missing.")));
        }
        catch (Exception error) when (error is FormatException or JsonException or ArgumentException)
        {
            throw new InvalidDataException("Video practice progress is invalid.", error);
        }
    }

    private static VideoPracticeProgress NormalizeVideoPracticeProgress(VideoPracticeProgress progress)
    {
        ArgumentNullException.ThrowIfNull(progress);
        if (progress.RoundId == Guid.Empty)
            throw new ArgumentException("A video practice round identifier is required.", nameof(progress));
        return progress with { Intervals = VideoPracticeProgress.MergeIntervals(progress.Intervals) };
    }

    private static string NormalizeVideoFingerprint(string sha256)
    {
        if (!IsVideoFingerprint(sha256))
            throw new ArgumentException("A SHA-256 video fingerprint is required.", nameof(sha256));
        return sha256.ToLowerInvariant();
    }

    private static bool IsVideoFingerprint(string? sha256) => sha256 is { Length: 64 } && sha256.All(Uri.IsHexDigit);

    private static async Task RestoreVideoPracticeAsync(SqliteCommand command, int version, CancellationToken token)
    {
        command.CommandText = "DELETE FROM video_practice_progress; DELETE FROM video_practice_completion;";
        await command.ExecuteNonQueryAsync(token);
        if (version < VideoPracticeSchemaVersion)
            return;

        command.CommandText = """
            SELECT sha256, round_id FROM snapshot.video_practice_completion;
            SELECT sha256, round_id, intervals FROM snapshot.video_practice_progress;
            """;
        await using (var rows = await command.ExecuteReaderAsync(token))
        {
            while (await rows.ReadAsync(token))
                ValidateVideoPracticeBackupKey(rows);
            await rows.NextResultAsync(token);
            while (await rows.ReadAsync(token))
            {
                ValidateVideoPracticeBackupKey(rows);
                _ = ReadVideoPracticeProgress(rows, 1);
            }
        }

        command.CommandText = """
            INSERT INTO video_practice_completion (sha256, round_id, completed_utc)
            SELECT sha256, round_id, completed_utc FROM snapshot.video_practice_completion;
            INSERT INTO video_practice_progress (sha256, round_id, intervals)
            SELECT sha256, round_id, intervals FROM snapshot.video_practice_progress
            WHERE NOT EXISTS (SELECT 1 FROM video_practice_completion
                WHERE sha256 = snapshot.video_practice_progress.sha256 AND round_id = snapshot.video_practice_progress.round_id);
            """;
        await command.ExecuteNonQueryAsync(token);
    }

    private static void ValidateVideoPracticeBackupKey(SqliteDataReader rows)
    {
        var hash = rows.GetString(0);
        var round = rows.GetString(1);
        if (!IsVideoFingerprint(hash) || hash != hash.ToLowerInvariant() ||
            !Guid.TryParseExact(round, "D", out var id) || id == Guid.Empty || round != id.ToString("D"))
            throw new InvalidDataException("The learning backup has invalid video practice identifiers.");
    }
}
