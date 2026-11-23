using NootBook.Application.Analysis;
using NootBook.Application.Common;
using NootBook.Application.Persistence;
using NootBook.Domain.Expressions;
using NootBook.Domain.Notebooks;

namespace NootBook.Application.Notebooks.Expressions;

/// <summary>Language-independent provenance of an expression draft.</summary>
public enum ExpressionOrigin
{
    /// <summary>A draft already committed to the notebook.</summary>
    Committed,
    /// <summary>A checkpoint with recorded provider and source evidence.</summary>
    Provider,
}

/// <summary>One unadopted generated expression.</summary>
/// <param name="Key">Stable source/text identity.</param>
/// <param name="Explanation">Sentence-level AI explanation, not a reviewed expression meaning.</param>
/// <param name="Provider">Nonsecret provider identifier, if recorded.</param>
/// <param name="MatchesSource">Whether the generated text occurs verbatim in the current sentence.</param>
/// <param name="SourceChanged">Whether known source evidence is stale or missing.</param>
public sealed record ExpressionCandidate(
    ExpressionCandidateKey Key, string Explanation, string? Provider, bool MatchesSource, bool SourceChanged)
{
    /// <summary>Provenance category, localized only by the presentation layer.</summary>
    public ExpressionOrigin Origin { get; init; } = ExpressionOrigin.Provider;
}

/// <summary>Projects committed and checkpointed drafts without promoting them to human-reviewed content.</summary>
public static class ExpressionCatalog
{
    /// <summary>Collects distinct, non-dismissed candidates; explicitly labelled Mock output is excluded.</summary>
    /// <param name="notebook">Current committed notebook.</param>
    /// <param name="state">Optional local checkpoint, including incomplete builds.</param>
    /// <returns>Unadopted candidates, never a modified cache or notebook.</returns>
    public static IReadOnlyList<ExpressionCandidate> Collect(Notebook notebook, WorkState? state)
    {
        var dialogues = notebook.Dialogues.ToDictionary(d => d.Id);
        var hidden = notebook.DismissedExpressions.Concat(
            notebook.Expressions.Select(e => new ExpressionCandidateKey(e.DialogueId, e.Quote))).ToHashSet();
        var candidates = new Dictionary<ExpressionCandidateKey, ExpressionCandidate>();
        if (!IsMock(notebook.AnalysisProvider))
        {
            foreach (var dialogue in notebook.Dialogues.Where(d => d.Analysis is not null))
            {
                Add(new(dialogue.Id, dialogue.Analysis!), ExpressionOrigin.Committed, null);
            }
        }

        if (state is not null)
        {
            if (state.Analyses is null || state.AnalysisBatches is null)
            {
                throw new InvalidDataException("The work cache is missing the expression list or source revision.");
            }

            ReadBatches(state.Analyses);
        }

        return candidates.Values.ToArray();

        void ReadBatches(Dictionary<string, IReadOnlyList<DialogueAnalysisResult>> batches)
        {
            foreach (var (hash, results) in batches)
            {
                var info = state!.AnalysisBatches.GetValueOrDefault(hash);
                if (results is null || info is { SourceTextHashes: null })
                {
                    throw new InvalidDataException("The draft expression or source revision is invalid.");
                }

                if (info is null || IsMock(info.Provider))
                {
                    continue;
                }

                AnalysisResultValidator.Validate(results.Select(r => r?.DialogueId ?? Guid.Empty).ToArray(), results);
                foreach (var result in results)
                {
                    Add(result, ExpressionOrigin.Provider, info);
                }
            }
        }

        void Add(DialogueAnalysisResult result, ExpressionOrigin origin, AnalysisBatchInfo? info)
        {
            var source = dialogues.GetValueOrDefault(result.DialogueId);
            var changed = source is null || (info is not null &&
                (!info.SourceTextHashes.TryGetValue(result.DialogueId, out var hash) || hash != Sha256.OfText(source.OriginalText)));
            foreach (var text in result.Analysis.Expressions)
            {
                var key = new ExpressionCandidateKey(result.DialogueId, text);
                if (!hidden.Contains(key) && source?.OriginalText.Contains(text, StringComparison.Ordinal) == true)
                {
                    var candidate = new ExpressionCandidate(key, result.Analysis.Explanation,
                        info?.Provider,
                        source?.OriginalText.Contains(text, StringComparison.Ordinal) == true, changed) { Origin = origin };
                    if (!candidates.ContainsKey(key) || (info is not null && !changed))
                    {
                        candidates[key] = candidate;
                    }
                }
            }
        }
    }

    private static bool IsMock(string provider) => provider.StartsWith("mock", StringComparison.Ordinal);
}
