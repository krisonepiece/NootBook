using NootBook.Application.Analysis;
using NootBook.Application.Notebooks.BuildNotebook;

namespace NootBook.Application.Persistence;

/// <summary>Lifecycle of a build job.</summary>
public enum WorkStatus
{
    /// <summary>Created, not started.</summary>
    Pending,

    /// <summary>In progress (or interrupted without a final save).</summary>
    Running,

    /// <summary>Notebook committed.</summary>
    Succeeded,

    /// <summary>Stopped by an error; completed work is kept.</summary>
    Failed,

    /// <summary>Stopped by the user; completed work is kept.</summary>
    Cancelled,
}

/// <summary>Resumable checkpoint of a work directory. Contains local absolute paths; never packaged.</summary>
public sealed class WorkState
{
    /// <summary>Checkpoint format version.</summary>
    public int Version { get; set; } = 1;

    /// <summary>Last build request, reused by resume.</summary>
    public BuildNotebookRequest Request { get; set; } = null!;

    /// <summary>Notebook ID kept across rebuilds.</summary>
    public Guid NotebookId { get; set; } = Guid.NewGuid();

    /// <summary>Notebook creation time.</summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Job status.</summary>
    public WorkStatus Status { get; set; } = WorkStatus.Pending;

    /// <summary>Last error message.</summary>
    public string? Error { get; set; }

    /// <summary>Analyzer used in the latest attempt, for restoring only its matching batches.</summary>
    public string? AnalysisProvider { get; set; }

    /// <summary>Validated analysis results keyed by batch input hash.</summary>
    public Dictionary<string, IReadOnlyList<DialogueAnalysisResult>> Analyses { get; set; } = [];


    /// <summary>Model and source fingerprints; absent on legacy entries, which must be labelled unknown.</summary>
    public Dictionary<string, AnalysisBatchInfo> AnalysisBatches { get; set; } = [];

    /// <summary>Individual clip ranges, applied only while their source and media fingerprint matches.</summary>
    public Dictionary<Guid, AudioRangeOverride> AudioRanges { get; set; } = [];

    /// <summary>Verified clips keyed by dialogue ID.</summary>
    public Dictionary<Guid, ClipCheckpoint> Clips { get; set; } = [];
}

/// <summary>Cached clip entry; reused only when the input hash and file hash still match.</summary>
/// <param name="InputHash">Hash of media fingerprint, range, track and format.</param>
/// <param name="RelativePath">Path relative to the work directory.</param>
/// <param name="Sha256">File hash.</param>
/// <param name="DurationMs">Probed duration.</param>
/// <param name="StartMs">Slice start.</param>
/// <param name="EndMs">Slice end.</param>
public sealed record ClipCheckpoint(string InputHash, string RelativePath, string Sha256, long DurationMs, long StartMs, long EndMs);

/// <summary>Local audio-only range; subtitle text and timing remain unchanged.</summary>
public sealed record AudioRangeOverride(string Fingerprint, long StartMs, long EndMs);
