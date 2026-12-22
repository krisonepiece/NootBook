using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace NootBook.Application.Learning;

/// <summary>The learner's assessment after comparing their response with a reference.</summary>
public enum PracticeOutcome
{
    /// <summary>Recalled without assistance.</summary>
    Independent,
    /// <summary>Recalled using a hint or other assistance.</summary>
    WithHelp,
    /// <summary>Could not recall the answer.</summary>
    NotYet,
    /// <summary>Viewed a flashcard without submitting a response.</summary>
    Viewed,
}

/// <summary>A private practice result, independent of scheduled review events.</summary>
public sealed record PracticeAttempt(Guid Id, Guid RoundId, Guid NotebookId, Guid CardId,
    PracticeKind Kind, string Response, bool UsedHint, PracticeOutcome Outcome, DateTimeOffset AnsweredUtc);

/// <summary>
/// A stable content reference. The fingerprint covers what the question uses, so an edited card is noticed on resume;
/// rounds saved by 1.0.3 and earlier have only the notebook revision.
/// </summary>
public sealed record PracticeItem(Guid NotebookId, Guid CardId, long Revision, PracticeKind Kind,
    bool ScheduledReview = false, Guid? PreviousReviewId = null, Guid? ReviewEventId = null,
    string? Fingerprint = null);

/// <summary>A small resumable round containing only private progress and stable content IDs.</summary>
public sealed record PracticeRound(Guid Id, PracticeItem[] Items, PracticeAttempt[] Attempts,
    bool ActiveAnswering, string Response = "", bool UsedHint = false, bool Revealed = false,
    PracticeOutcome? Outcome = null, int HintLevel = 0)
{
    /// <summary>Whether every planned item has been completed.</summary>
    public bool Complete => Attempts.Length >= Items.Length;
}

/// <summary>Deterministic comparison of written responses. Open expression still requires self-assessment.</summary>
public static partial class PracticeAnswerComparison
{
    /// <summary>Compares spelling while ignoring case, punctuation, and whitespace.</summary>
    public static bool Matches(string response, string reference) =>
        !string.IsNullOrWhiteSpace(response) && Normalize(response) == Normalize(reference);

    /// <summary>Returns reference tokens absent from a partial listening response, retaining repeated words.</summary>
    public static IReadOnlyList<string> MissingWords(string response, string reference)
    {
        var supplied = Tokens(response).ToList();
        var missing = new List<string>();
        foreach (var word in Tokens(reference))
        {
            var index = supplied.IndexOf(word);
            if (index < 0) missing.Add(word);
            else supplied.RemoveAt(index);
        }
        return missing;
    }

    private static string Normalize(string text) => string.Join(' ', Tokens(text));
    private static IEnumerable<string> Tokens(string text) => Words().Matches(
        text.Normalize(NormalizationForm.FormKC).ToLower(CultureInfo.InvariantCulture)).Select(match => match.Value);

    [GeneratedRegex(@"[\p{L}\p{N}\p{M}]+(?:['’][\p{L}\p{N}\p{M}]+)*")]
    private static partial Regex Words();
}
