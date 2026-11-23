using System.Globalization;
using System.Text.RegularExpressions;

namespace NootBook.Application.Learning;

/// <summary>A partial answer or a meaning cue, never a repetition of the visible prompt.</summary>
public sealed record PracticeHintContent(string Text, bool IsMeaningCue);

/// <summary>Builds local hints from the answer required by each exercise type.</summary>
public static partial class PracticeHintGenerator
{
    /// <summary>Returns an answer-specific cue, or no hint if nothing can be revealed usefully.</summary>
    public static PracticeHintContent? Create(PracticeQuestion question, string original, string? meaning)
    {
        if (question.Kind == PracticeKind.Listening && !string.IsNullOrWhiteSpace(meaning) &&
            !PracticeAnswerComparison.Matches(meaning, original))
            return new(meaning.Trim(), true);

        var answer = question.Kind == PracticeKind.Recall ? question.Answer : original;
        if (string.IsNullOrWhiteSpace(answer) ||
            (!string.IsNullOrWhiteSpace(question.Prompt) && PracticeAnswerComparison.Matches(answer, question.Prompt)))
            return null;

        var hidden = false;
        var masked = Words().Replace(answer, match =>
        {
            var elements = StringInfo.ParseCombiningCharacters(match.Value);
            if (elements.Length <= 1) return match.Value;
            hidden = true;
            return match.Value[..elements[1]] + new string('＿', Math.Min(elements.Length - 1, 8));
        });
        return hidden ? new(masked, false) : null;
    }

    [GeneratedRegex(@"[\p{L}\p{M}\p{N}]+")]
    private static partial Regex Words();
}
