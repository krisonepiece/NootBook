using NootBook.Application.Analysis;
using NootBook.Application.Subtitles;
using NootBook.Domain.Dialogues;
using NootBook.Domain.Media;
using NootBook.Domain.Notebooks;
using NootBook.Domain.Subtitles;

namespace NootBook.Tests.Application;

public sealed class NotebookOriginalSubtitleReplacementTests
{
    [Fact]
    public void PreviewAndApply_RetainsUniqueLinesAndIndependentCardAudio()
    {
        var original = Line("One   line", 0) with
        {
            Translation = "一行",
            Audio = new("audio/old.opus", new string('a', 64), 0, 2000, 2000),
        };
        var removed = Line("Old line", 3);
        var reviewed = Line("Manually added", 7) with { AlignmentStatus = AlignmentStatus.Reviewed, Translation = "手動補上" };
        var card = new PinCard(Guid.NewGuid(), "One line")
        {
            SourceIds = [original.Id], SourceFingerprint = LearningCardSources.Fingerprint([original]),
        };
        var orphan = new PinCard(Guid.NewGuid(), "Old line") { SourceIds = [removed.Id] };
        var notebook = Notebook(original, removed, reviewed) with { PinCards = [card, orphan] };
        SubtitleCue[] incoming = [Cue(1, "One line", .25), Cue(2, "New line", 4)];

        var preview = NotebookOriginalSubtitleReplacement.Preview(notebook, incoming);
        var applied = NotebookOriginalSubtitleReplacement.Apply(notebook, preview);

        Assert.Equal((2, 1, 1, 2), (preview.RetainedCount, preview.AddedCount, preview.RemovedCount, preview.AffectedCardCount));
        var matched = applied.Dialogues[0];
        Assert.Equal(original.Id, matched.Id);
        Assert.Equal(TimeSpan.FromSeconds(.25), matched.Start);
        Assert.Equal(original.Translation, matched.Translation);
        Assert.Null(matched.Audio);
        Assert.Equal(reviewed.Id, applied.Dialogues[^1].Id);
        Assert.True(Assert.Single(preview.Changes, change => change.Before?.Id == reviewed.Id).PreservedManualEdit);
        Assert.Equal(original.Audio, applied.PinCards[0].Audio);
        Assert.Equal(orphan, applied.PinCards[1]);
        Assert.Equal(incoming, applied.ReplacementOriginalCues);
    }

    [Fact]
    public void Selection_UsesOnlyTheSelectedSourceAndKeepsItsIdentityOnRetry()
    {
        var first = Line("Same text", 0);
        var second = Line("Same text", 0);
        var firstSource = Source(first);
        var secondSource = Source(second);
        var notebook = Notebook(first, second) with { Kind = MediaKind.Mixed, Sources = [firstSource, secondSource] };
        SubtitleCue[] cues = [Cue(1, "Same text", 0), Cue(2, "New text", 4)];

        Assert.Throws<ArgumentException>(() => NotebookOriginalSubtitleReplacement.Preview(notebook, cues));
        var preview = NotebookOriginalSubtitleReplacement.Preview(notebook, cues, secondSource.Id);
        var applied = NotebookOriginalSubtitleReplacement.Apply(notebook, preview);

        Assert.Same(first, applied.Dialogues[0]);
        Assert.Equal(firstSource, applied.Sources[0]);
        Assert.Equal(second.Id, applied.Dialogues[1].Id);
        Assert.Equal(secondSource.DialogueOrigins[second.Id], applied.Sources[1].DialogueOrigins[second.Id]);
        Assert.Equal(cues, applied.Sources[1].ReplacementOriginalCues);
        Assert.Equal(applied.Dialogues[2].Id, Assert.Single(applied.Sources[1].DialogueOrigins[applied.Dialogues[2].Id]));
        Assert.Empty(applied.ReplacementOriginalCues);
        var retry = NotebookOriginalSubtitleReplacement.Preview(applied, cues, secondSource.Id);
        Assert.Equal((2, 0, 0), (retry.RetainedCount, retry.AddedCount, retry.RemovedCount));
    }

    [Fact]
    public void AmbiguousOverlaps_DoNotRelinkExistingIdentityAndRejectStalePreviews()
    {
        var first = Line("Yes", 0);
        var second = Line("Yes", .25);
        var notebook = Notebook(first, second);
        var preview = NotebookOriginalSubtitleReplacement.Preview(notebook, [Cue(1, "Yes", 0)]);

        Assert.Equal((0, 1, 2), (preview.RetainedCount, preview.AddedCount, preview.RemovedCount));
        Assert.Throws<IOException>(() => NotebookOriginalSubtitleReplacement.Apply(notebook with { Revision = 1 }, preview));
        Assert.Throws<IOException>(() => NotebookOriginalSubtitleReplacement.Apply(notebook with { NotebookId = Guid.NewGuid() }, preview));
        var applied = NotebookOriginalSubtitleReplacement.Apply(notebook, preview);
        Assert.DoesNotContain(Assert.Single(applied.Dialogues).Id, new[] { first.Id, second.Id });

        var edited = applied with { Dialogues = [..applied.Dialogues, first with { AlignmentStatus = AlignmentStatus.Reviewed }] };
        var retry = NotebookOriginalSubtitleReplacement.Preview(edited, [Cue(1, "Yes", 0)]);
        Assert.Equal(edited.Dialogues.Select(line => line.Id), NotebookOriginalSubtitleReplacement.Apply(edited, retry).Dialogues.Select(line => line.Id));
    }

    private static Notebook Notebook(params Dialogue[] lines) =>
        new(Guid.NewGuid(), "Subtitles", "en", "zh-Hant", lines, DateTimeOffset.UnixEpoch);

    private static NotebookSource Source(Dialogue line) =>
        new(Guid.NewGuid(), Guid.NewGuid(), "Source", null, new Dictionary<Guid, Guid[]> { [line.Id] = [Guid.NewGuid()] });

    private static Dialogue Line(string text, double start) =>
        new(Guid.NewGuid(), TimeSpan.FromSeconds(start), TimeSpan.FromSeconds(start + 2), text, null);

    private static SubtitleCue Cue(int number, string text, double start) =>
        new(number, TimeSpan.FromSeconds(start), TimeSpan.FromSeconds(start + 2), text);
}
