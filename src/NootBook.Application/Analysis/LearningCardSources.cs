using System.Text.Json;
using NootBook.Application.Common;
using NootBook.Domain.Dialogues;

namespace NootBook.Application.Analysis;

/// <summary>Checks card quotes and ties them to the exact subtitle cues used for analysis and clipping.</summary>
public static class LearningCardSources
{
    /// <summary>Checks a verbatim quote and requires a multi-cue quote to touch both ends of its span.</summary>
    public static bool MatchesQuote(string quote, IReadOnlyList<string> texts)
    {
        if (texts.Count == 1)
        {
            return texts[0].Contains(quote, StringComparison.Ordinal);
        }

        var joined = string.Join(' ', texts);
        var lastCueStart = joined.Length - texts[^1].Length;
        var earliest = Math.Max(0, lastCueStart - quote.Length + 1);
        var offset = joined.IndexOf(quote, earliest, StringComparison.Ordinal);
        return offset >= 0 && offset < texts[0].Length;
    }

    /// <summary>Returns the current sources when they still match the cues, text and timing used at build time.</summary>
    public static Dialogue[]? Resolve(IReadOnlyList<Dialogue> dialogues, int index, LearningCard card)
    {
        if (card.SourceFingerprint is null || card.FollowingCues is < 0 or > LearningCard.MaxFollowingCues ||
            card.FollowingCues >= dialogues.Count - index)
        {
            return null;
        }

        var sources = GetCues(dialogues, index, card.FollowingCues);
        return card.SourceFingerprint == Fingerprint(sources) ? sources : null;
    }

    internal static Dialogue[] GetCues(IReadOnlyList<Dialogue> dialogues, int index, int followingCues) =>
        Enumerable.Range(index, followingCues + 1).Select(i => dialogues[i]).ToArray();

    /// <summary>Computes a content and timing fingerprint for an ordered source span.</summary>
    public static string Fingerprint(Dialogue[] sources) => Sha256.OfText(JsonSerializer.Serialize(
        sources.Select(d => new { d.Id, d.Start, d.End, d.OriginalText, d.Translation })));
}
