using NootBook.Application.Analysis;
using NootBook.Domain.Dialogues;

namespace NootBook.Application.Notebooks.BuildNotebook;

/// <summary>Local progress for a single batch. This object is never sent to the analyzer.</summary>
/// <param name="Number">One-based batch number.</param>
/// <param name="Total">Total batches in the run.</param>
/// <param name="FirstIndex">Zero-based index of the first core dialogue.</param>
/// <param name="Input">Exact subtitle text and context used by the analyzer.</param>
/// <param name="FromCache">Whether this batch is being restored from disk.</param>
/// <param name="Sources">Subtitle timeline used to verify the cards.</param>
/// <param name="Results">Validated dialogues once the batch has been saved to the checkpoint.</param>
/// <param name="SkippedSentences">Sentence cards whose quotes could not be matched to the source.</param>
public sealed record NotebookAnalysisBatchProgress(int Number, int Total, int FirstIndex, SubtitleAnalysisBatch Input,
    bool FromCache, IReadOnlyList<Dialogue> Sources, IReadOnlyList<Dialogue>? Results = null, int SkippedSentences = 0);
