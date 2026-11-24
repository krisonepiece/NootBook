using NootBook.Application.Learning;

namespace NootBook.Tests.Application;

public sealed class LetterSlotsTests
{
    [Theory]
    [InlineData("speedit", "speed it")]          // A full word moves on without a space.
    [InlineData("speed it up", "speed it up")]
    [InlineData("spe it", "spe it")]             // A space leaves the rest of a word blank.
    [InlineData(" up", "up")]                    // A single leading space does not skip the first word.
    [InlineData("  it", "it")]                   // Two spaces skip it.
    [InlineData("speeditupmore", "speed it up")] // Extra letters are ignored.
    public void Typing_FillsWordsInOrder(string typed, string expected) =>
        Assert.Equal(expected, LetterSlots.Compose(LetterSlots.Fill("speed it up", typed)));

    [Fact]
    public void Space_SkipsAWordTheListenerMissed()
    {
        var layout = LetterSlots.Fill("Please speed it up", "please  it");
        Assert.Equal("please it", LetterSlots.Compose(layout));
        Assert.Null(layout[1][0].Typed);
        Assert.Equal('i', layout[2][0].Typed);
    }

    [Fact]
    public void Punctuation_IsFixed_AndComposedAnswerMatches()
    {
        var layout = LetterSlots.Fill("Why don't you?", "whydontyou");
        Assert.False(layout[1][3].IsSlot);
        Assert.Equal(3 + 4 + 3, layout.Sum(word => word.Count(slot => slot.IsSlot)));
        Assert.True(PracticeAnswerComparison.Matches(LetterSlots.Compose(layout), "Why don't you?"));
        Assert.Null(LetterSlots.Next("Why don't you?", "whydontyou"));
    }

    [Fact]
    public void Cursor_MovesToTheNextWordAfterASpace()
    {
        Assert.Equal((0, 2), LetterSlots.Next("speed it", "sp"));
        Assert.Equal((1, 0), LetterSlots.Next("speed it", "sp "));
        Assert.Equal((1, 0), LetterSlots.Next("speed it", "speed"));
    }

    [Theory]
    [InlineData("speed it up", true)]
    [InlineData("嚇壞了", false)]
    [InlineData("", false)]
    public void Supports_OnlySpacedScripts(string answer, bool expected) =>
        Assert.Equal(expected, LetterSlots.Supports(answer));
}
