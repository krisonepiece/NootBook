using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using NootBook.Domain.Dialogues;

namespace NootBook.Domain.Subtitles;

/// <summary>
/// Domain service that aligns original and translation cues by time.
/// <list type="number">
/// <item>Estimates a small residual offset between the two tracks and corrects it.</item>
/// <item>Splits each translation cue into segments at line breaks, speaker dashes and CJK spacing, and spreads the
/// cue's time over its segments by text length.</item>
/// <item>Assigns every segment to the original cue it overlaps most, so differing sentence boundaries (one
/// translation cue spanning two originals, or the reverse) resolve without AI.</item>
/// <item>When one indivisible segment spans several originals, splits it at a comma near the time boundary, or
/// otherwise lets those originals share it.</item>
/// </list>
/// This is timeline matching, not semantic verification; only competing or weak matches are flagged for review.
/// </summary>
public static partial class SubtitleAligner
{
    /// <summary>Minimum overlap ratio, relative to the shorter range, for an original to share a segment.</summary>
    public const double MinOverlapRatio = 0.5;

    /// <summary>Maximum distance between cue centres used when matching original cues to each other.</summary>
    public static readonly TimeSpan MaxCenterDistance = TimeSpan.FromMilliseconds(1500);

    /// <summary>Maximum residual offset searched between the two tracks.</summary>
    public static readonly TimeSpan MaxAutoOffset = TimeSpan.FromSeconds(3);

    /// <summary>A segment that touches no original may still attach to one this close.</summary>
    private const long MaxAttachGapMs = 400;

    /// <summary>Translation cues overlapping each other this much are treated as competing versions.</summary>
    private static readonly TimeSpan CompetingOverlap = TimeSpan.FromMilliseconds(300);

    /// <summary>Overlap ratio at which a punctuated segment is split between originals.</summary>
    private const double SplitOverlapRatio = 0.4;

    private const int OffsetStepMs = 20;

    /// <summary>Creates one dialogue per original cue, linking the translation segments that match by time.</summary>
    /// <param name="original">Offset-corrected original cues.</param>
    /// <param name="translations">Offset-corrected translation cues, or null when no translation track was supplied.</param>
    /// <param name="cancellationToken">Cancellation for timeline matching.</param>
    /// <returns>Dialogues ordered by time with deterministic IDs.</returns>
    public static IReadOnlyList<Dialogue> Align(IReadOnlyList<SubtitleCue> original, IReadOnlyList<SubtitleCue>? translations,
        CancellationToken cancellationToken = default)
    {
        var sources = original.OrderBy(c => c.Start).ThenBy(c => c.End).ToArray();
        if (translations is null)
        {
            return sources.Select(cue => new Dialogue(StableId(cue), cue.Start, cue.End, cue.Text, null)
            {
                AlignmentStatus = AlignmentStatus.SourceOnly,
                SourceCueSequences = [cue.Sequence],
            }).ToArray();
        }

        var targets = translations.OrderBy(c => c.Start).ThenBy(c => c.End).ToArray();
        var offset = EstimateOffsetMs(sources, targets, cancellationToken);
        var origins = sources.Select(c => (Start: Ms(c.Start), End: Ms(c.End))).ToArray();
        var segments = new List<Segment>();
        for (var t = 0; t < targets.Length; t++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            segments.AddRange(Segmentize(t, targets[t], Ms(targets[t].Start) + offset, Ms(targets[t].End) + offset));
        }

        segments = SplitSpanningSegments(segments, origins);
        var owned = new List<Segment>[sources.Length];
        var shared = new List<Segment>[sources.Length];
        for (var i = 0; i < sources.Length; i++)
        {
            owned[i] = [];
            shared[i] = [];
        }

        var weak = new HashSet<int>();
        foreach (var segment in segments)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (best, overlap) = BestOriginal(segment, origins);
            if (best < 0)
                continue;
            owned[best].Add(segment);
            var shorter = Math.Min(segment.End - segment.Start, origins[best].End - origins[best].Start);
            if (overlap < 0.3 * shorter)
                weak.Add(best);
        }

        // An indivisible segment that also covers most of an otherwise empty original is shared with it.
        foreach (var segment in segments)
        {
            for (var i = FirstCandidate(origins, segment.Start); i < origins.Length && origins[i].Start < segment.End; i++)
            {
                if (owned[i].Count > 0)
                    continue;
                var overlap = Overlap(segment.Start, segment.End, origins[i].Start, origins[i].End);
                var shorter = Math.Min(segment.End - segment.Start, origins[i].End - origins[i].Start);
                if (overlap >= MinOverlapRatio * shorter)
                    shared[i].Add(segment);
            }
        }

        return sources.Select((cue, i) => CreateDialogue(cue, owned[i].Count > 0 ? owned[i] : shared[i], targets,
            owned[i].Count > 0 && weak.Contains(i))).ToArray();
    }

    /// <summary>Finds the residual offset (ms, added to translation times) that maximizes total overlap.</summary>
    /// <returns>Zero unless a shift of at least 100 ms clearly improves the fit.</returns>
    public static int EstimateOffsetMs(IReadOnlyList<SubtitleCue> original, IReadOnlyList<SubtitleCue> translations,
        CancellationToken cancellationToken = default)
    {
        var a = original.Select(c => (Start: Ms(c.Start), End: Ms(c.End))).OrderBy(r => r.Start).ToArray();
        var b = translations.Select(c => (Start: Ms(c.Start), End: Ms(c.End))).OrderBy(r => r.Start).ToArray();
        if (a.Length == 0 || b.Length == 0)
            return 0;

        var limit = (long)MaxAutoOffset.TotalMilliseconds;
        var baseline = Fit(a, b, 0);
        var bestFit = baseline;
        long bestOffset = 0;
        for (var offset = -limit; offset <= limit; offset += OffsetStepMs)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var fit = Fit(a, b, offset);
            if (fit > bestFit + 1e-9)
            {
                bestFit = fit;
                bestOffset = offset;
            }
        }

        // Ignore noise: a real offset must clearly improve the fit.
        return Math.Abs(bestOffset) >= 100 && bestFit > baseline * 1.03 + 0.01 * a.Length ? (int)bestOffset : 0;
    }

    // Sum over originals of the best intersection-over-union with any translation cue. Unlike total overlap,
    // this peaks sharply when cue boundaries line up, even in continuous speech.
    private static double Fit((long Start, long End)[] a, (long Start, long End)[] b, long offset)
    {
        double total = 0;
        var j = 0;
        foreach (var (start, end) in a)
        {
            while (j < b.Length && b[j].Start + offset < start - 60_000)
                j++;
            double best = 0;
            for (var k = j; k < b.Length && b[k].Start + offset < end; k++)
            {
                var overlap = Overlap(start, end, b[k].Start + offset, b[k].End + offset);
                if (overlap == 0)
                    continue;
                var union = Math.Max(end, b[k].End + offset) - Math.Min(start, b[k].Start + offset);
                best = Math.Max(best, (double)overlap / union);
            }

            total += best;
        }

        return total;
    }

    private sealed record Segment(int Target, int Order, string Text, long Start, long End);

    private static IEnumerable<Segment> Segmentize(int target, SubtitleCue cue, long start, long end)
    {
        var raw = PresentationTags().Replace(cue.RawText ?? cue.Text, "");
        var lines = raw.Replace("\r", "").Split('\n').Select(line => Whitespace().Replace(line, " ").Trim())
            .Where(line => line.Length > 0).ToList();
        var pieces = new List<string>();
        foreach (var line in lines)
        {
            // In alphabetic scripts, a line break inside a sentence is only wrapping.
            if (pieces.Count > 0 && !IsCjk(line) && !line.StartsWith('-') && !EndsSentence(pieces[^1]))
            {
                pieces[^1] += " " + line;
                continue;
            }

            pieces.AddRange(SplitInline(line));
        }

        if (pieces.Count == 0)
            pieces.Add(cue.Text);
        var weights = pieces.Select(p => Math.Max(1, p.Count(c => !char.IsWhiteSpace(c) && c != '-'))).ToArray();
        var totalWeight = weights.Sum();
        var cursor = start;
        var used = 0;
        for (var i = 0; i < pieces.Count; i++)
        {
            used += weights[i];
            var next = i == pieces.Count - 1 ? end : start + (end - start) * used / totalWeight;
            yield return new Segment(target, i, pieces[i], cursor, Math.Max(cursor + 1, next));
            cursor = next;
        }
    }

    // "-甲 -乙" speaker dashes and spacing between CJK phrases separate utterances inside one line.
    private static IEnumerable<string> SplitInline(string line)
    {
        foreach (var part in SpeakerDash().Split(line).Select(p => p.Trim()).Where(p => p.Length > 0))
        {
            if (!IsCjk(part))
            {
                yield return part;
                continue;
            }

            foreach (var piece in CjkSpace().Split(part).Select(p => p.Trim()).Where(p => p.Length > 0))
                yield return piece;
        }
    }

    /// <summary>Splits a segment that covers several originals at the commas closest to their time boundaries.</summary>
    private static List<Segment> SplitSpanningSegments(List<Segment> segments, (long Start, long End)[] origins)
    {
        var result = new List<Segment>(segments.Count);
        foreach (var segment in segments)
        {
            var covered = new List<int>();
            for (var i = FirstCandidate(origins, segment.Start); i < origins.Length && origins[i].Start < segment.End; i++)
            {
                var overlap = Overlap(segment.Start, segment.End, origins[i].Start, origins[i].End);
                if (overlap >= SplitOverlapRatio * Math.Min(segment.End - segment.Start, origins[i].End - origins[i].Start))
                    covered.Add(i);
            }

            // A one-character piece ("好，開演") is too short to place by timing alone.
            var commas = Commas().Matches(segment.Text).Select(m => m.Index + m.Length)
                .Where(p => Letters(segment.Text[..p]) >= 2 && Letters(segment.Text[p..]) >= 2).ToList();
            var cuts = new SortedSet<int>();
            // Cut only where the text position roughly agrees with the time boundary.
            const double tolerance = 0.3;
            for (var k = 1; k < covered.Count && commas.Count > 0; k++)
            {
                var boundary = (origins[covered[k - 1]].End + origins[covered[k]].Start) / 2.0;
                var fraction = (boundary - segment.Start) / (segment.End - segment.Start);
                var position = commas.MinBy(c => Math.Abs((double)c / segment.Text.Length - fraction));
                if (Math.Abs((double)position / segment.Text.Length - fraction) <= tolerance)
                    cuts.Add(position);
            }

            if (cuts.Count == 0)
            {
                result.Add(segment);
                continue;
            }

            var previous = 0;
            var startTime = segment.Start;
            var length = segment.End - segment.Start;
            foreach (var cut in cuts.Append(segment.Text.Length))
            {
                var text = segment.Text[previous..cut].Trim().TrimEnd('，', '、', ',');
                var endTime = cut == segment.Text.Length ? segment.End : segment.Start + length * cut / segment.Text.Length;
                if (text.Length > 0)
                    result.Add(segment with { Text = text, Start = startTime, End = Math.Max(startTime + 1, endTime) });
                startTime = endTime;
                previous = cut;
            }
        }

        return result;
    }

    private static (int Index, long Overlap) BestOriginal(Segment segment, (long Start, long End)[] origins)
    {
        var best = -1;
        long bestOverlap = 0;
        var first = FirstCandidate(origins, segment.Start);
        for (var i = first; i < origins.Length && origins[i].Start < segment.End; i++)
        {
            var overlap = Overlap(segment.Start, segment.End, origins[i].Start, origins[i].End);
            if (overlap > bestOverlap)
            {
                best = i;
                bestOverlap = overlap;
            }
        }

        if (best >= 0)
            return (best, bestOverlap);

        // No overlap: attach to a neighbour only when it is very close.
        var bestGap = MaxAttachGapMs + 1;
        for (var i = first; i < origins.Length && origins[i].Start <= segment.End + MaxAttachGapMs; i++)
        {
            var gap = Math.Max(origins[i].Start - segment.End, segment.Start - origins[i].End);
            if (gap >= 0 && gap < bestGap)
            {
                best = i;
                bestGap = gap;
            }
        }

        return (best, 0);
    }

    // Originals are sorted by start; skip those that start long before the segment.
    private static int FirstCandidate((long Start, long End)[] origins, long start)
    {
        int low = 0, high = origins.Length;
        while (low < high)
        {
            var mid = (low + high) / 2;
            if (origins[mid].Start < start - 60_000)
                low = mid + 1;
            else
                high = mid;
        }

        return low;
    }

    private static Dialogue CreateDialogue(SubtitleCue cue, List<Segment> chosen, SubtitleCue[] targets, bool weak)
    {
        var ordered = chosen.OrderBy(s => s.Start).ThenBy(s => s.Target).ThenBy(s => s.Order).ToList();
        // Overlapping translation cues are competing versions; keep the best and ask a person.
        var cues = ordered.Select(s => s.Target).Distinct().ToArray();
        var ambiguous = cues.Any(a => cues.Any(b => a < b && targets[a].Range.OverlapWith(targets[b].Range) >= CompetingOverlap));
        if (ambiguous)
        {
            var start = Ms(cue.Start);
            var end = Ms(cue.End);
            var winner = cues.MaxBy(t => ordered.Where(s => s.Target == t).Sum(s => Overlap(s.Start, s.End, start, end)));
            ordered = ordered.Where(s => s.Target == winner).ToList();
        }

        var status = ordered.Count == 0 ? AlignmentStatus.Unmatched
            : ambiguous || weak ? AlignmentStatus.NeedsReview : AlignmentStatus.Matched;
        string? translation = null;
        if (ordered.Count == 1)
        {
            // A lone utterance does not need its speaker dash.
            var text = ordered[0].Text.TrimStart('-', ' ');
            translation = text.Length > 0 ? text : ordered[0].Text;
        }
        else if (ordered.Count > 1)
        {
            var dashed = ordered.Any(s => HasDash(targets[s.Target]));
            translation = string.Join(' ', ordered.Select(s => dashed ? "-" + s.Text.TrimStart('-', ' ') : s.Text));
        }

        return new Dialogue(StableId(cue), cue.Start, cue.End, cue.Text, translation)
        {
            AlignmentStatus = status,
            SourceCueSequences = [cue.Sequence],
            TranslationCueSequences = ordered.Select(s => targets[s.Target].Sequence).Distinct().ToArray(),
        };
    }

    private static int Letters(string text) => text.Count(char.IsLetterOrDigit);

    private static bool HasDash(SubtitleCue cue) => SpeakerDash().IsMatch(cue.RawText ?? cue.Text);

    private static long Overlap(long aStart, long aEnd, long bStart, long bEnd) =>
        Math.Max(0, Math.Min(aEnd, bEnd) - Math.Max(aStart, bStart));

    private static long Ms(TimeSpan value) => (long)value.TotalMilliseconds;

    private static bool IsCjk(string text) =>
        text.Any(c => c is >= '぀' and <= 'ヿ' or >= '㐀' and <= '鿿' or >= '가' and <= '힯');

    private static bool EndsSentence(string text) => text.Length > 0 && ".?!…\"'”".Contains(text[^1]);

    // Same cue content always yields the same ID, so rebuilds keep learning records attached.
    private static Guid StableId(SubtitleCue cue)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{cue.Sequence}|{cue.Start.Ticks}|{cue.End.Ticks}|{cue.Text}"));
        return new Guid(hash.AsSpan(0, 16));
    }

    [GeneratedRegex(@"</?(?:i|b|u|font)(?:\s[^>]*)?>|\{\\[^}]*\}", RegexOptions.IgnoreCase)]
    private static partial Regex PresentationTags();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    // A dash that starts a new speaker turn: at the start of a line or after a space.
    [GeneratedRegex(@"(?:^|(?<=\s))-(?=\S)", RegexOptions.Multiline)]
    private static partial Regex SpeakerDash();

    // Spaces between CJK characters or full-width punctuation separate phrases in Chinese subtitles.
    [GeneratedRegex(@"(?<=[　-〿㐀-鿿＀-￯…])\s+(?=[㐀-鿿＀-￯「『（])")]
    private static partial Regex CjkSpace();

    [GeneratedRegex(@"[，、；,;。？！?!]")]
    private static partial Regex Commas();
}
