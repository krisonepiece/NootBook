using System.Globalization;
using System.Text.RegularExpressions;

namespace NootBook.Application.Learning;

/// <summary>A partial answer or a meaning cue, never a repetition of the visible prompt.</summary>
public sealed record PracticeHintContent(string Text, bool IsMeaningCue);

/// <summary>How much a hint step reveals, from a nudge to a multiple-choice question.</summary>
public enum PracticeHintKind
{
    /// <summary>Meaning, usage or an example that frames the answer without spelling it.</summary>
    Context,
    /// <summary>The first letter of each word and the number of words.</summary>
    Structure,
    /// <summary>Four choices: the answer and three answers from other cards.</summary>
    Choice,
}

/// <summary>One step of a progressive hint.</summary>
/// <param name="Kind">How much this step reveals.</param>
/// <param name="Text">Cue text; empty for a choice step.</param>
/// <param name="WordCount">Words in the answer for a structure step.</param>
/// <param name="Choices">Shuffled options for a choice step, including the answer.</param>
public sealed record PracticeHintStep(PracticeHintKind Kind, string Text, int WordCount, IReadOnlyList<string> Choices);

/// <summary>Card content that hints may draw on.</summary>
public sealed record PracticeHintSource(string Original, string? Meaning, string? Usage, string? Example);

/// <summary>Builds local hints from the answer required by each exercise type.</summary>
public static partial class PracticeHintGenerator
{
    /// <summary>Answers from other cards needed before a choice step is offered.</summary>
    public const int Distractors = 3;

    /// <summary>
    /// Returns the hint ladder for a question: context, then structure (only when the answer is the original
    /// text), then four choices when enough other answers exist. Steps that would reveal nothing are left out.
    /// </summary>
    /// <param name="question">The exercise.</param>
    /// <param name="card">Card content.</param>
    /// <param name="otherAnswers">Answers of the same kind from other cards, used as distractors.</param>
    /// <param name="seed">Stable seed so a resumed question shows the same choices.</param>
    public static IReadOnlyList<PracticeHintStep> Steps(PracticeQuestion question, PracticeHintSource card,
        IReadOnlyList<string> otherAnswers, int seed)
    {
        var steps = new List<PracticeHintStep>();
        var answer = AnswerOf(question, card);
        if (string.IsNullOrWhiteSpace(answer))
            return steps;

        if (Context(question, card, answer) is { } context)
            steps.Add(new(PracticeHintKind.Context, context, 0, []));
        // A first character says little about a meaning, so structure is offered only for the original text.
        if (question.Kind != PracticeKind.Recall && Structure(question, card.Original) is { } structure)
            steps.Add(new(PracticeHintKind.Structure, structure.Text, Words().Matches(answer).Count, []));

        var distractors = otherAnswers.Select(value => value.Trim())
            .Where(value => value.Length > 0 && !PracticeAnswerComparison.Matches(value, answer))
            .DistinctBy(value => value.ToLower(CultureInfo.InvariantCulture)).ToArray();
        if (distractors.Length >= Distractors)
        {
            var random = new Random(seed);
            var choices = distractors.OrderBy(_ => random.Next()).Take(Distractors).Append(answer.Trim())
                .OrderBy(_ => random.Next()).ToArray();
            steps.Add(new(PracticeHintKind.Choice, "", 0, choices));
        }
        return steps;
    }

    /// <summary>The text a learner must recall: the meaning for recall, otherwise the original.</summary>
    public static string? AnswerOf(PracticeQuestion question, PracticeHintSource card) =>
        question.Kind == PracticeKind.Recall ? question.Answer : card.Original;

    private static string? Context(PracticeQuestion question, PracticeHintSource card, string answer)
    {
        string?[] candidates = question.Kind switch
        {
            // The meaning is the strongest cue for a heard sentence.
            PracticeKind.Listening => [card.Meaning, card.Usage],
            // Cloze already shows the meaning beside the blank.
            PracticeKind.Cloze => [card.Usage],
            _ => [card.Usage, card.Example],
        };
        foreach (var candidate in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidate))
                continue;
            var text = candidate.Trim();
            if (question.Kind != PracticeKind.Recall)
                text = QuestionGenerator.Mask(text, card.Original) ?? text;
            var reveals = question.Kind == PracticeKind.Recall
                ? text.Contains(answer.Trim(), StringComparison.OrdinalIgnoreCase)
                : text.Contains(card.Original, StringComparison.OrdinalIgnoreCase);
            var repeatsPrompt = question.Prompt is { } prompt && PracticeAnswerComparison.Matches(text, prompt);
            if (!reveals && !repeatsPrompt && !PracticeAnswerComparison.Matches(text, card.Original))
                return text;
        }
        return null;
    }

    /// <summary>Returns an answer-specific cue, or no hint if nothing can be revealed usefully.</summary>
    public static PracticeHintContent? Create(PracticeQuestion question, string original, string? meaning)
    {
        if (question.Kind == PracticeKind.Listening && !string.IsNullOrWhiteSpace(meaning) &&
            !PracticeAnswerComparison.Matches(meaning, original))
            return new(meaning.Trim(), true);
        return Structure(question, original);
    }

    private static PracticeHintContent? Structure(PracticeQuestion question, string original)
    {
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
