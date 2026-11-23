using System.Text.RegularExpressions;

namespace NootBook.Application.Subtitles;

/// <summary>What a batch cleanup removes from subtitle text.</summary>
/// <param name="Annotations">Bracketed notes such as [Sighs], (laughs), [Claire], （笑）, 【旁白】.</param>
/// <param name="SpeakerPrefixes">Leading speaker names such as "CLAIRE:" or "Phil:".</param>
/// <param name="MusicSymbols">♪ and ♫ markers.</param>
/// <param name="DialogueDashes">Leading "- " that marks a change of speaker.</param>
/// <param name="FormattingTags">HTML-like and ASS override tags such as &lt;i&gt; or {\an8}.</param>
public sealed record SubtitleCleanupOptions(
    bool Annotations, bool SpeakerPrefixes, bool MusicSymbols, bool DialogueDashes, bool FormattingTags)
{
    /// <summary>Whether any rule is selected.</summary>
    public bool Any => Annotations || SpeakerPrefixes || MusicSymbols || DialogueDashes || FormattingTags;
}

/// <summary>Pure text rules for cleaning subtitle lines; the notebook applies them as one undoable edit.</summary>
public static partial class SubtitleCleanup
{
    /// <summary>Applies the selected rules to one subtitle line and tidies the remaining whitespace.</summary>
    public static string Clean(string text, SubtitleCleanupOptions options)
    {
        var result = text;
        if (options.FormattingTags)
            result = FormattingTag().Replace(result, "");
        if (options.Annotations)
            result = DanglingDash().Replace(Annotation().Replace(result, " "), "");
        if (options.MusicSymbols)
            result = Music().Replace(result, " ");
        if (options.SpeakerPrefixes)
            result = SpeakerPrefix().Replace(result, "$1");
        if (options.DialogueDashes)
            result = DialogueDash().Replace(result, "");
        return Tidy(result);
    }

    /// <summary>Plain, case-insensitive text replacement.</summary>
    public static string Replace(string text, string find, string replacement, bool matchCase) =>
        find.Length == 0 ? text : text.Replace(find, replacement, matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase).Trim();

    private static string Tidy(string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n')
            .Select(line => Spaces().Replace(line, " ").Trim())
            .Where(line => line.Length > 0 && !OnlyPunctuation().IsMatch(line));
        return string.Join("\n", lines);
    }

    [GeneratedRegex(@"<[^>\n]{1,40}>|\{\\[^}\n]{1,40}\}")]
    private static partial Regex FormattingTag();

    [GeneratedRegex(@"\[[^\]\n]{1,60}\]|\([^)\n]{1,60}\)|（[^）\n]{1,60}）|【[^】\n]{1,60}】")]
    private static partial Regex Annotation();

    // A speaker dash left at the end of a line once the annotation after it is gone: "Penalty? - [Whistle]".
    [GeneratedRegex(@"(?m)[ \t]+[-–—][ \t]*$")]
    private static partial Regex DanglingDash();

    [GeneratedRegex(@"[♪♫]+")]
    private static partial Regex Music();

    // A capitalised name of at most three words followed by a colon at the start of a line (after an optional dash).
    [GeneratedRegex(@"(?m)^(\s*-?\s*)\p{Lu}[\p{L}'.]*(?:\s\p{Lu}[\p{L}'.]*){0,2}\s?[:：]\s*")]
    private static partial Regex SpeakerPrefix();

    [GeneratedRegex(@"(?m)^\s*[-–—]\s*")]
    private static partial Regex DialogueDash();

    [GeneratedRegex(@"[ \t]{2,}")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"^[\p{P}\s]+$")]
    private static partial Regex OnlyPunctuation();
}
