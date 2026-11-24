namespace NootBook.Application.Learning;

/// <summary>Exercise types generated from the teaching content.</summary>
public enum PracticeKind
{
    /// <summary>Recall the meaning of the original text.</summary>
    Recall,
    /// <summary>Recall the original text from its meaning.</summary>
    Reverse,
    /// <summary>Recall the missing phrase in an example.</summary>
    Cloze,
    /// <summary>Recall the text from its original audio.</summary>
    Listening,
}

/// <summary>An exercise generated in memory for one card.</summary>
public sealed record PracticeQuestion(PracticeKind Kind, string? Prompt, string? Answer);

/// <summary>Builds exercises from existing card content without modifying it.</summary>
public static class QuestionGenerator
{
    /// <summary>Returns a question when the card has the content required by the chosen mode.</summary>
    public static PracticeQuestion? Create(PracticeKind kind, string text, string? meaning, string? example, bool hasAudio)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        var explanation = string.IsNullOrWhiteSpace(meaning) ? null : meaning;
        return kind switch
        {
            PracticeKind.Recall => new(kind, text, explanation),
            PracticeKind.Reverse when explanation is not null => new(kind, explanation, text),
            PracticeKind.Cloze when example is not null && Mask(example, text) is { } prompt => new(kind, prompt, text),
            PracticeKind.Listening when hasAudio => new(kind, null, explanation is null ? text : text + "\n\n" + explanation),
            _ => null,
        };
    }

    /// <summary>Hides each whole occurrence of <paramref name="phrase"/>, one blank per word; null when it is absent.</summary>
    public static string? Mask(string example, string phrase)
    {
        var result = new System.Text.StringBuilder(example.Length);
        // One blank per word shows the shape of the missing phrase without revealing it.
        var blank = string.Join(' ', Enumerable.Repeat("____",
            Math.Max(1, phrase.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length)));
        var copied = 0;
        for (var index = 0; (index = example.IndexOf(phrase, index, StringComparison.OrdinalIgnoreCase)) >= 0; index += phrase.Length)
        {
            var end = index + phrase.Length;
            if ((index > 0 && char.IsAsciiLetterOrDigit(example[index - 1]) && char.IsAsciiLetterOrDigit(phrase[0])) ||
                (end < example.Length && char.IsAsciiLetterOrDigit(example[end]) && char.IsAsciiLetterOrDigit(phrase[^1])))
                continue;
            result.Append(example, copied, index - copied);
            result.Append(blank);
            copied = end;
        }
        return copied == 0 ? null : result.Append(example, copied, example.Length - copied).ToString();
    }
}
