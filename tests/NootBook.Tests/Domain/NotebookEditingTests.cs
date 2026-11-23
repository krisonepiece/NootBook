using NootBook.Domain.Dialogues;
using NootBook.Domain.Media;
using NootBook.Domain.Notebooks;
using NootBook.Domain.Subtitles;

namespace NootBook.Tests.Domain;

public sealed class NotebookEditingTests
{
    [Theory]
    [InlineData(MediaKind.Series, -1, 1, null)]
    [InlineData(MediaKind.Course, 0, 1, null)]
    [InlineData(MediaKind.Series, 0, 0, null)]
    [InlineData(MediaKind.Movie, null, null, 10000)]
    public void WithMediaDetails_RejectsOutOfRangeNumbers(MediaKind kind, int? section, int? item, int? year)
    {
        var notebook = Sample() with { Kind = kind };
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            notebook.WithMediaDetails(new NotebookMediaDetails(SectionNumber: section, ItemNumber: item, ReleaseYear: year)));
    }

    [Fact]
    public void UpdateMetadata_NormalizesApplicableDetailsAndRetainsNotebookContent()
    {
        var notebook = Sample();
        var groupId = Guid.NewGuid();
        var series = notebook.UpdateMetadata("Special", "en", "zh-Hant", MediaKind.Series,
            new NotebookMediaDetails(groupId, " Series ", 0, 2, "Irrelevant chapter", 2024));
        var renamed = series.UpdateMetadata("Renamed", "en", "zh-Hant", MediaKind.Series);
        var movie = renamed.UpdateMetadata("Movie", "en", "zh-Hant", MediaKind.Movie,
            new NotebookMediaDetails(ReleaseYear: 2024));

        Assert.Equal(new NotebookMediaDetails(groupId, "Series", 0, 2), renamed.MediaDetails);
        Assert.Equal(new NotebookMediaDetails(ReleaseYear: 2024), movie.MediaDetails);
        Assert.Equal(notebook.NotebookId, movie.NotebookId);
        Assert.Same(notebook.Dialogues, movie.Dialogues);
        Assert.Throws<ArgumentException>(() => series.WithMediaDetails(new NotebookMediaDetails(GroupName: "Missing ID")));
    }

    [Fact]
    public void SplitDialogue_ValidSplit_PreservesSourcesAndInvalidatesDerivedData()
    {
        var notebook = Sample();
        var original = notebook.Dialogues[0];

        var split = notebook.SplitDialogue(original.Id, TimeSpan.FromSeconds(1.5), "Hello", "there", "你好", null);

        Assert.Equal(3, split.Dialogues.Count);
        Assert.Contains(original.Id, split.DeletedDialogueIds);
        Assert.Equal(split.Dialogues.Take(2).Select(d => d.Id), split.ManualDialogueIds);
        Assert.Equal(original.Start, split.Dialogues[0].Start);
        Assert.Equal(split.Dialogues[0].End, split.Dialogues[1].Start);
        Assert.Equal(original.End, split.Dialogues[1].End);
        Assert.All(split.Dialogues.Take(2), d =>
        {
            Assert.NotEqual(original.Id, d.Id);
            Assert.Equal(original.SourceCueSequences, d.SourceCueSequences);
            Assert.Empty(d.TranslationCueSequences);
            Assert.Equal(AlignmentStatus.NeedsReview, d.AlignmentStatus);
            Assert.Null(d.Analysis);
            Assert.Null(d.Audio);
        });
        Assert.Equal(2, notebook.Dialogues.Count);
    }

    [Theory]
    [InlineData(1000, "Hello", "there")]
    [InlineData(2000, "Hello", "there")]
    [InlineData(1500, "", "there")]
    [InlineData(1500, "Hello", " ")]
    public void SplitDialogue_InvalidTimeOrText_RejectsEdit(int timeMs, string first, string second)
    {
        var notebook = Sample();

        Assert.Throws<InvalidDataException>(() =>
            notebook.SplitDialogue(notebook.Dialogues[0].Id, TimeSpan.FromMilliseconds(timeMs), first, second, null, null));
        Assert.Empty(notebook.DeletedDialogueIds);
    }

    [Fact]
    public void MergeWithNext_SharedTranslation_DeduplicatesTextAndPreservesLinks()
    {
        var notebook = Sample();

        var merged = notebook.MergeWithNext(notebook.Dialogues[0].Id);

        var line = Assert.Single(merged.Dialogues);
        Assert.Equal("Hello there Good night", line.OriginalText);
        Assert.Equal("你好", line.Translation);
        Assert.Equal([1, 2], line.SourceCueSequences);
        Assert.Equal([7], line.TranslationCueSequences);
        Assert.Equal(TimeSpan.FromSeconds(1), line.Start);
        Assert.Equal(TimeSpan.FromSeconds(4), line.End);
        Assert.Null(line.Audio);
        Assert.Null(line.Analysis);
        Assert.Equal(AlignmentStatus.NeedsReview, line.AlignmentStatus);
        Assert.Equal(2, merged.DeletedDialogueIds.Count);
        Assert.Equal(line.Id, Assert.Single(merged.ManualDialogueIds));
    }

    [Fact]
    public void ApplyEditsTo_DeletedSplitChild_DoesNotResurrectParentOrDeletedChild()
    {
        var notebook = Sample();
        var split = notebook.SplitDialogue(notebook.Dialogues[0].Id, TimeSpan.FromSeconds(1.5), "Hello", "there", null, null);
        var remainingId = split.Dialogues[1].Id;
        var deleted = split.RemoveDialogue(split.Dialogues[0].Id);

        var rebuilt = deleted.ApplyEditsTo(notebook.Dialogues);

        Assert.Equal([remainingId, notebook.Dialogues[1].Id], rebuilt.Select(d => d.Id));
        Assert.Equal(remainingId, Assert.Single(deleted.ManualDialogueIds));
    }

    [Fact]
    public void AlignDialogue_NonoverlappingChosenCues_UsesExplicitLinksAndDropsAnalysis()
    {
        var notebook = Sample();
        SubtitleCue[] cues =
        [
            new(12, TimeSpan.FromSeconds(6), TimeSpan.FromSeconds(7), "晚安"),
            new(11, TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(5), "你好"),
        ];

        var aligned = notebook.AlignDialogue(notebook.Dialogues[0].Id, cues);
        var line = aligned.Dialogues[0];

        Assert.Equal("你好 晚安", line.Translation);
        Assert.Equal([11, 12], line.TranslationCueSequences);
        Assert.Equal(AlignmentStatus.Reviewed, line.AlignmentStatus);
        Assert.Null(line.Analysis);
        Assert.Equal(notebook.Dialogues[0].Audio, line.Audio);
        Assert.Throws<InvalidDataException>(() => notebook.AlignDialogue(line.Id, []));
    }

    private static Notebook Sample()
    {
        var first = new Dialogue(Guid.NewGuid(), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), "Hello there", "你好")
        {
            SourceCueSequences = [1],
            TranslationCueSequences = [7],
            Analysis = new AnalysisDraft("old", []),
            Audio = new AudioClip("audio/old.opus", "old", 1000, 2000, 1000),
        };
        var second = new Dialogue(Guid.NewGuid(), TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(4), "Good night", "你好")
        {
            SourceCueSequences = [2],
            TranslationCueSequences = [7],
        };
        return new Notebook(Guid.NewGuid(), "Editing", "en", "zh-Hant", [first, second], DateTimeOffset.UtcNow);
    }
}
