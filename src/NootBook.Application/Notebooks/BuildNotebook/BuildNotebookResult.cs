using NootBook.Domain.Notebooks;

namespace NootBook.Application.Notebooks.BuildNotebook;

/// <summary>Result summary written next to the notebook (<c>build-summary.json</c>).</summary>
/// <param name="DialogueCount">Dialogues in this build's range.</param>
/// <param name="Matched">Matched by time.</param>
/// <param name="NeedsReview">Ambiguous or shared.</param>
/// <param name="Unmatched">No translation.</param>
/// <param name="Reviewed">Confirmed by a person.</param>
/// <param name="AnalysisBatches">Batches in range.</param>
/// <param name="CachedAnalysisBatches">Batches reused from the checkpoint.</param>
/// <param name="AudioClips">Clips in range.</param>
/// <param name="CachedAudioClips">Clips reused from the checkpoint.</param>
/// <param name="AnalysisProvider">Analyzer cache key, or none for a notebook without analysis.</param>
public sealed record BuildSummary(
    int DialogueCount,
    int Matched,
    int NeedsReview,
    int Unmatched,
    int Reviewed,
    int AnalysisBatches,
    int CachedAnalysisBatches,
    int AudioClips,
    int CachedAudioClips,
    string AnalysisProvider);

/// <summary>Output of the BuildNotebook use case.</summary>
/// <param name="Notebook">Committed notebook.</param>
/// <param name="Summary">Result summary.</param>
public sealed record BuildNotebookResult(Notebook Notebook, BuildSummary Summary);
