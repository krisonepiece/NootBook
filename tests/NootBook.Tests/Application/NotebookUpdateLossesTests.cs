using NootBook.Application.Library;
using NootBook.Domain.Dialogues;
using NootBook.Domain.Expressions;
using NootBook.Domain.Notebooks;

namespace NootBook.Tests.Application;

public sealed class NotebookUpdateLossesTests
{
    private static readonly Dialogue Line = new(Guid.NewGuid(), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), "Hold the line.", "守住防線。");
    private static readonly PinCard Card = new(Guid.NewGuid(), "hold the line") { Meaning = "堅守", SourceIds = [Line.Id] };
    private static readonly Notebook Pack = new(Guid.NewGuid(), "Bridge", "en", "zh-Hant", [Line], DateTimeOffset.UnixEpoch) { PinCards = [Card] };

    [Fact]
    public void SameContent_AndAddedTranslations_AreNotLosses()
    {
        Assert.False(NotebookUpdateLosses.Compare(Pack, Pack with { PinCards = [Card with { SourceIds = [Line.Id] }] }).Any);
        Assert.False(NotebookUpdateLosses.Compare(Pack with { Dialogues = [Line with { Translation = null }] }, Pack).Any);
        // Realigned subtitles keep the text under a new ID.
        Assert.False(NotebookUpdateLosses.Compare(Pack, Pack with { Dialogues = [Line with { Id = Guid.NewGuid() }] }).Any);
    }

    [Fact]
    public void EditedOrMissingLines_AreLosses()
    {
        var edited = Line.Edit(Line.Start, Line.End, Line.OriginalText, "別退。");
        Assert.Equal(["別退。"], NotebookUpdateLosses.Compare(Pack with { Dialogues = [edited] }, Pack).Lines);
        Assert.Equal(["Hold the lines."], NotebookUpdateLosses.Compare(
            Pack with { Dialogues = [Line.Edit(Line.Start, Line.End, "Hold the lines.", Line.Translation)] }, Pack).Lines);
        Assert.Equal(["守住防線。"], NotebookUpdateLosses.Compare(Pack, Pack with { Dialogues = [Line with { Translation = null }] }).Lines);
        Assert.Equal(["守住防線。"], NotebookUpdateLosses.Compare(Pack, Pack with { Dialogues = [] }).Lines);
    }

    [Fact]
    public void AutoSavedEdits_AreLosses_AlthoughTheLineKeepsItsStatus()
    {
        Dialogue AutoSaved(TimeSpan end, string original, string translation) =>
            Line.Edit(Line.Start, end, original, translation) with { AlignmentStatus = Line.AlignmentStatus };

        Assert.Equal(["別退。"], NotebookUpdateLosses.Compare(
            Pack with { Dialogues = [AutoSaved(Line.End, Line.OriginalText, "別退。")] }, Pack).Lines);
        Assert.Equal(["Hold the lines."], NotebookUpdateLosses.Compare(
            Pack with { Dialogues = [AutoSaved(Line.End, "Hold the lines.", "守住防線。")] }, Pack).Lines);
        Assert.Equal(["守住防線。"], NotebookUpdateLosses.Compare(
            Pack with { Dialogues = [AutoSaved(Line.End + TimeSpan.FromMilliseconds(200), Line.OriginalText, "守住防線。")] }, Pack).Lines);
    }

    [Fact]
    public void RetimedLinesWithPersonalRecords_AndDifferentAnalyses_AreLosses()
    {
        var retimed = Pack with { PinCards = [], Dialogues = [Line with { Id = Guid.NewGuid() }] };
        var shelf = Pack with { PinCards = [] };
        Assert.False(NotebookUpdateLosses.Compare(shelf, retimed, new HashSet<Guid> { Guid.NewGuid() }).Any);
        Assert.Equal([Line.OriginalText], NotebookUpdateLosses.Compare(shelf, retimed, new HashSet<Guid> { Line.Id }).PersonalRecords);
        Assert.False(NotebookUpdateLosses.Compare(shelf, shelf, new HashSet<Guid> { Line.Id }).Any);

        Notebook Analysed(string text) => shelf with { Dialogues = [Line with { Analysis = new AnalysisDraft(text, ["hold"]) }] };
        Assert.Equal([Line.OriginalText], NotebookUpdateLosses.Compare(Analysed("Mine"), Analysed("Theirs")).Explanations);
        Assert.False(NotebookUpdateLosses.Compare(Analysed("Mine"), Analysed("Mine")).Any);
    }

    [Fact]
    public void CardsExpressionsExplanationsAudioAndDetails_AreCompared()
    {
        var clip = new AudioClip("audio/a.opus", new string('a', 64), 0, 1000, 1000);
        var shelf = Pack with
        {
            Title = "My bridge",
            Dialogues = [Line with { Audio = clip, Analysis = new AnalysisDraft("Idiom", []) }],
            PinCards = [Card with { Meaning = "我的解釋", Audio = clip }],
            Expressions = [new NotebookExpression(Guid.NewGuid(), Line.Id, Line.OriginalText, "Hold", null, null)],
        };

        var losses = NotebookUpdateLosses.Compare(shelf, Pack);

        Assert.Equal(["Hold"], losses.MissingCards);
        Assert.Equal(["hold the line"], losses.ChangedCards);
        Assert.Empty(losses.Lines);
        Assert.Equal([Line.OriginalText], losses.Explanations);
        Assert.Equal(["hold the line", Line.OriginalText], losses.Audio);
        Assert.True(losses.DetailsDiffer);
        Assert.False(NotebookUpdateLosses.Compare(Pack, shelf with { PinCards = [Card], Title = Pack.Title }).Any);

        var approved = Pack with { FinalExplanations = new Dictionary<Guid, string> { [Line.Id] = "Mine" } };
        Assert.Equal([Line.OriginalText], NotebookUpdateLosses.Compare(approved, Pack).Explanations);
        Assert.False(NotebookUpdateLosses.Compare(approved, approved).Any);
    }
}
