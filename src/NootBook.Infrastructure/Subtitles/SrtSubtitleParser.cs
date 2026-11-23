using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using NootBook.Application.Subtitles;
using NootBook.Domain.Subtitles;

namespace NootBook.Infrastructure.Subtitles;

/// <summary>
/// SRT parser: BOM, CRLF/LF, multi-line cues, non-consecutive sequences, presentation tags and hours ≥ 24.
/// Accepts unpadded time components and one to three fractional-second digits.
/// Also reads the cue timings and text from WebVTT. Raw text is preserved and normalized text drops presentation tags.
/// </summary>
public sealed partial class SrtSubtitleParser : ISubtitleParser
{
    /// <inheritdoc />
    public IReadOnlyList<SubtitleCue> Parse(string content)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(content);
        var normalized = content.Trim().TrimStart('\uFEFF').Replace("\r\n", "\n").Replace('\r', '\n');
        if (normalized.StartsWith("WEBVTT", StringComparison.Ordinal) &&
            (normalized.Length == 6 || char.IsWhiteSpace(normalized[6])))
            return ParseWebVtt(normalized);
        return BlockSeparator().Split(normalized).Select(ParseBlock).ToArray();
    }

    private static IReadOnlyList<SubtitleCue> ParseWebVtt(string content)
    {
        var cues = new List<SubtitleCue>();
        foreach (var block in BlockSeparator().Split(content).Skip(1))
        {
            var lines = block.Split('\n');
            var first = lines[0].Trim();
            if (first is "STYLE" or "REGION" or "NOTE" || first.StartsWith("NOTE ", StringComparison.Ordinal) ||
                first.StartsWith("NOTE\t", StringComparison.Ordinal))
                continue;
            var timing = lines[first.Contains("-->", StringComparison.Ordinal) ? 0 : Math.Min(1, lines.Length - 1)];
            var match = WebVttTiming().Match(timing.Trim());
            if (!match.Success)
                throw new FormatException($"Invalid WebVTT timestamp: '{timing}'.");
            var raw = string.Join('\n', lines.Skip(first.Contains("-->", StringComparison.Ordinal) ? 1 : 2)).Trim();
            var visible = WebUtility.HtmlDecode(Whitespace().Replace(WebVttTags().Replace(raw, ""), " ")).Trim();
            var start = ParseWebVttTimestamp(match.Groups[1].Value);
            var end = ParseWebVttTimestamp(match.Groups[2].Value);
            if (end <= start)
                throw new FormatException("WebVTT cue end must be later than start.");
            if (visible.Length > 0)
                cues.Add(new SubtitleCue(cues.Count + 1, start, end, visible) { RawText = raw });
        }
        if (cues.Count == 0)
            throw new FormatException("No readable WebVTT cues.");
        return cues;
    }

    private static TimeSpan ParseWebVttTimestamp(string value) =>
        ParseTimestamp(value.Count(c => c == ':') == 1 ? "0:" + value : value);

    private static SubtitleCue ParseBlock(string block)
    {
        var lines = block.Split('\n');
        if (lines.Length < 3 || !int.TryParse(lines[0].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var sequence))
        {
            throw new FormatException($"Invalid SRT block: '{block}'.");
        }

        var match = TimestampLine().Match(lines[1].Trim());
        if (!match.Success)
        {
            throw new FormatException($"Invalid SRT timestamp: '{lines[1]}'.");
        }

        var start = ParseTimestamp(match.Groups[1].Value);
        var end = ParseTimestamp(match.Groups[2].Value);
        if (end <= start)
        {
            throw new FormatException($"Cue {sequence}: end must be later than start.");
        }

        var raw = string.Join('\n', lines[2..]).Trim();
        var text = WebUtility.HtmlDecode(Whitespace().Replace(PresentationTags().Replace(raw, ""), " ")).Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new FormatException($"Cue {sequence}: text is empty.");
        }

        return new SubtitleCue(sequence, start, end, text) { RawText = raw };
    }

    private static TimeSpan ParseTimestamp(string value)
    {
        var parts = value.Split([':', ',', '.']);
        var hours = long.Parse(parts[0], CultureInfo.InvariantCulture);
        var minutes = int.Parse(parts[1], CultureInfo.InvariantCulture);
        var seconds = int.Parse(parts[2], CultureInfo.InvariantCulture);
        var milliseconds = int.Parse(parts[3].PadRight(3, '0'), CultureInfo.InvariantCulture);
        if (minutes > 59 || seconds > 59)
        {
            throw new FormatException("SRT minutes/seconds must be in 0..59.");
        }

        return TimeSpan.FromMilliseconds(checked((hours * 3_600_000) + (minutes * 60_000L) + (seconds * 1000L) + milliseconds));
    }

    [GeneratedRegex(@"\n[\t ]*\n+")]
    private static partial Regex BlockSeparator();

    [GeneratedRegex(@"^(\d+:\d{1,2}:\d{1,2}[,.]\d{1,3})\s*-->\s*(\d+:\d{1,2}:\d{1,2}[,.]\d{1,3})(?:\s+.*)?$")]
    private static partial Regex TimestampLine();

    [GeneratedRegex(@"^((?:\d{2,}:)?\d{2}:\d{2}\.\d{3})\s+-->\s+((?:\d{2,}:)?\d{2}:\d{2}\.\d{3})(?:\s+.*)?$")]
    private static partial Regex WebVttTiming();

    [GeneratedRegex(@"</?(?:[a-z][^<>]*|\d{2}:\d{2}(?::\d{2})?\.\d{3})>", RegexOptions.IgnoreCase)]
    private static partial Regex WebVttTags();

    [GeneratedRegex(@"</?(?:i|b|u|font)(?:\s[^>]*)?>", RegexOptions.IgnoreCase)]
    private static partial Regex PresentationTags();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
