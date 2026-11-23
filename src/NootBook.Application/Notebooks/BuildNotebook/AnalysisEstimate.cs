namespace NootBook.Application.Notebooks.BuildNotebook;

/// <summary>Local estimate; input tokens exclude cached batches and do not predict output or retries.</summary>
public sealed record AnalysisEstimate(int DialogueCount, int TotalBatches, int CachedBatches, long InputTokens)
{
    /// <summary>Maximum planned batches requiring a new provider request before retries.</summary>
    public int PendingBatches => TotalBatches - CachedBatches;
}
