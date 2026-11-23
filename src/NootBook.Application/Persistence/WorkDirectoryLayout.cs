namespace NootBook.Application.Persistence;

/// <summary>File names inside a notebook work directory.</summary>
public static class WorkDirectoryLayout
{
    /// <summary>Committed notebook (JSON export for debugging and V0 compatibility).</summary>
    public const string Notebook = "notebook.json";

    /// <summary>Committed notebook database; the source of truth from V1.</summary>
    public const string NotebookDatabase = "notebook.db";

    /// <summary>Local checkpoint with absolute paths; never shared.</summary>
    public const string JobState = "job-state.json";

    /// <summary>Desktop checkpoint database, independent of teaching and learning content.</summary>
    public const string JobsDatabase = "jobs.db";

    /// <summary>Editable alignment intermediate file.</summary>
    public const string AlignmentReview = "alignment-review.json";

    /// <summary>Review queue and unused translations.</summary>
    public const string AlignmentSummary = "alignment-summary.json";

    /// <summary>Parsed source cues.</summary>
    public const string SubtitleSources = "subtitle-sources.json";

    /// <summary>Result summary of the last successful build.</summary>
    public const string BuildSummary = "build-summary.json";

    /// <summary>Exclusive writer lock.</summary>
    public const string Lock = ".build.lock";

    /// <summary>Audio clip folder.</summary>
    public const string AudioFolder = "audio";

    /// <summary>Files an input or export must never overwrite.</summary>
    public static IReadOnlyList<string> ReservedFiles { get; } =
        [Notebook, NotebookDatabase, JobState, JobsDatabase, AlignmentReview, AlignmentSummary, SubtitleSources, BuildSummary, Lock];

    /// <summary>Returns true when <paramref name="path"/> is one of the reserved files in <paramref name="workDirectory"/>.</summary>
    public static bool IsReserved(string workDirectory, string path) =>
        ReservedFiles.Any(name => string.Equals(Path.Combine(workDirectory, name), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase));
}
