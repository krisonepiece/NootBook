using NootBook.Application.Learning;

namespace NootBook.Tests.Application;

public sealed class PracticeHintGeneratorTests
{
    [Fact]
    public void Recall_HintsAtTheMeaningRatherThanRepeatingVisibleOriginal()
    {
        var question = new PracticeQuestion(PracticeKind.Recall, "Let me think about it.", "讓我想一想");
        var hint = PracticeHintGenerator.Create(question, question.Prompt!, question.Answer);
        Assert.NotNull(hint);
        Assert.StartsWith("讓", hint.Text);
        Assert.DoesNotContain("Let", hint.Text);
        Assert.NotEqual(question.Answer, hint.Text);
        Assert.False(hint.IsMeaningCue);
    }

    [Theory]
    [InlineData(PracticeKind.Reverse)]
    [InlineData(PracticeKind.Cloze)]
    public void WrittenRecall_HintsAtHiddenOriginalWithoutGivingFullAnswer(PracticeKind kind)
    {
        var question = new PracticeQuestion(kind, kind == PracticeKind.Cloze ? "I did it ____." : "故意地", "on purpose");
        var hint = PracticeHintGenerator.Create(question, "on purpose", "故意地");
        Assert.NotNull(hint);
        Assert.Contains("o＿", hint.Text);
        Assert.Contains("p", hint.Text);
        Assert.DoesNotContain("on purpose", hint.Text);
        Assert.False(hint.IsMeaningCue);
    }

    [Fact]
    public void Listening_UsesMeaningCue_AndFallsBackToMaskedTranscriptWhenUnavailable()
    {
        var question = new PracticeQuestion(PracticeKind.Listening, null, "on purpose");
        Assert.Equal(new PracticeHintContent("故意地", true), PracticeHintGenerator.Create(question, "on purpose", "故意地"));
        var hint = PracticeHintGenerator.Create(question, "on purpose", null);
        Assert.NotNull(hint);
        Assert.False(hint.IsMeaningCue);
        Assert.DoesNotContain("on purpose", hint.Text);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("hello")]
    [InlineData("好")]
    public void NoUsefulPartialAnswer_DoesNotOfferAPretendHint(string? answer)
    {
        var question = new PracticeQuestion(PracticeKind.Recall, "hello", answer);
        Assert.Null(PracticeHintGenerator.Create(question, "hello", answer));
    }

    [Fact]
    public void Ladder_GoesFromContextToStructureToFourChoices_WithoutRevealingTheAnswerEarly()
    {
        var card = new PracticeHintSource("freaked out", "嚇壞了", null, "She was totally freaked out by the noise.");
        var question = new PracticeQuestion(PracticeKind.Reverse, "嚇壞了", "freaked out");
        var steps = PracticeHintGenerator.Steps(question, card, ["speed it up", "broke my heart", "ad-lib", "Freaked Out"], 7);

        Assert.Equal([PracticeHintKind.Context, PracticeHintKind.Structure, PracticeHintKind.Choice], steps.Select(s => s.Kind));
        Assert.Equal("She was totally ____ ____ by the noise.", steps[0].Text);
        Assert.Equal(2, steps[1].WordCount);
        Assert.DoesNotContain("freaked", steps[1].Text);
        Assert.Equal(4, steps[2].Choices.Count);
        Assert.Single(steps[2].Choices, choice => PracticeAnswerComparison.Matches(choice, "freaked out"));
        Assert.Equal(steps[2].Choices, PracticeHintGenerator.Steps(question, card, ["speed it up", "broke my heart", "ad-lib"], 7)[2].Choices);
    }

    [Fact]
    public void RecallLadder_SkipsFirstCharacterCues_AndChoicesNeedThreeOtherAnswers()
    {
        var card = new PracticeHintSource("freaked out", "嚇壞了", "Describe a sudden fright", null);
        var question = new PracticeQuestion(PracticeKind.Recall, "freaked out", "嚇壞了");
        var steps = PracticeHintGenerator.Steps(question, card, ["加快速度", "心碎"], 1);
        Assert.Equal([PracticeHintKind.Context], steps.Select(s => s.Kind));
        Assert.Equal("Describe a sudden fright", steps[0].Text);
    }

    [Fact]
    public void Masking_PreservesCombinedCharacters()
    {
        var question = new PracticeQuestion(PracticeKind.Reverse, "咖啡館", "cafe\u0301");
        var hint = PracticeHintGenerator.Create(question, "cafe\u0301", "咖啡館");
        Assert.NotNull(hint);
        Assert.DoesNotContain("\u0301", hint.Text);
        Assert.StartsWith("c＿", hint.Text);
    }
}
