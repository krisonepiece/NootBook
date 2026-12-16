using NootBook.Application.Analysis;
using NootBook.Domain.Dialogues;
using NootBook.Domain.Notebooks;
using NootBook.Domain.Subtitles;

namespace NootBook.Tests.Application;

public sealed class SubtitleTranslationRepairTests
{
    [Fact]
    public async Task Preview_OffersSupplementationForAnOriginalOnlyNotebook()
    {
        var notebook = CreateNotebook(CreateLine("Good morning.", 0, AlignmentStatus.SourceOnly));
        var provider = new FakeProvider(new SubtitleTranslationFix(1, "supplemented", "早安。", []));

        var withoutSupplement = await SubtitleTranslationRepair.PreviewAsync(notebook, [], provider, false, null, null, CancellationToken.None);
        var withSupplement = await SubtitleTranslationRepair.PreviewAsync(notebook, [], provider, true, null, null, CancellationToken.None);

        Assert.Equal(0, withoutSupplement.Requested);
        Assert.Equal("早安。", Assert.Single(withSupplement.Changes).After.Translation);
    }

    [Fact]
    public async Task Preview_UsesOriginalLinesAndPreservesHumanEditsAndTiming()
    {
        var first = CreateLine("I wanted to call.", 0, AlignmentStatus.NeedsReview) with
        {
            Translation = "我本來想打電話給你，但手機沒電了。",
            TranslationCueSequences = [1],
            Audio = new AudioClip("audio/test.opus", new string('a', 64), 0, 1000, 1000),
        };
        var second = CreateLine("My phone died.", 1, AlignmentStatus.NeedsReview);
        var missing = CreateLine("See you tomorrow.", 3, AlignmentStatus.Unmatched);
        var reviewed = CreateLine("Goodbye.", 4, AlignmentStatus.Reviewed) with { Translation = "Human edit" };
        var notebook = CreateNotebook(first, second, missing, reviewed);
        var cues = new[] { new SubtitleCue(1, TimeSpan.Zero, TimeSpan.FromSeconds(2), "我本來想打電話給你，但手機沒電了。") };
        var provider = new FakeProvider(
            new SubtitleTranslationFix(1, "realigned", "我本來想打電話給你，", [1]),
            new SubtitleTranslationFix(2, "realigned", "但手機沒電了。", [1]),
            new SubtitleTranslationFix(3, "supplemented", "明天見。", []));

        var preview = await SubtitleTranslationRepair.PreviewAsync(notebook, cues, provider, true, null, null, CancellationToken.None);

        Assert.Equal(3, preview.Requested);
        Assert.Equal(new[] { 1, 2, 3 }, Assert.Single(provider.Batches, batch => batch.Verify is null).Lines.Select(line => line.Line));
        Assert.Equal(new[] { AlignmentStatus.AiAligned, AlignmentStatus.AiAligned, AlignmentStatus.AiSupplemented },
            preview.Changes.Select(change => change.After.AlignmentStatus));
        var corrected = preview.Changes[0].After;
        Assert.Equal(first.Id, corrected.Id);
        Assert.Equal(first.OriginalText, corrected.OriginalText);
        Assert.Equal(first.Range, corrected.Range);
        Assert.Same(first.Audio, corrected.Audio);
        Assert.Equal(first.Translation, notebook.Dialogues[0].Translation);
        var updated = notebook with { Dialogues = preview.Changes.Select(change => change.After).Append(reviewed).ToArray() };
        var rebuilt = updated.ApplyEditsTo(notebook.Dialogues);
        Assert.Equal(corrected.Translation, rebuilt[0].Translation);
        Assert.Equal(AlignmentStatus.AiSupplemented, rebuilt[2].AlignmentStatus);
        Assert.Equal("Human edit", rebuilt[3].Translation);
    }

    [Fact]
    public async Task Preview_LeavesRepeatedAllocationOfSameTranslationPending()
    {
        var notebook = CreateNotebook(CreateLine("First", 0, AlignmentStatus.NeedsReview),
            CreateLine("Second", 1, AlignmentStatus.NeedsReview));
        var cues = new[] { new SubtitleCue(1, TimeSpan.Zero, TimeSpan.FromSeconds(2), "她買了麵包也買了牛奶") };
        var provider = new FakeProvider(new SubtitleTranslationFix(1, "realigned", "她買了麵包", [1]),
            new SubtitleTranslationFix(2, "realigned", "麵包也買了牛奶", [1]));

        var preview = await SubtitleTranslationRepair.PreviewAsync(notebook, cues, provider, false, null, null, CancellationToken.None);

        Assert.Empty(preview.Changes);
    }

    [Fact]
    public async Task Preview_LeavesUnsupportedFixesPending()
    {
        var first = CreateLine("First", 0, AlignmentStatus.NeedsReview);
        var second = CreateLine("Second", 1, AlignmentStatus.Unmatched);
        var third = CreateLine("Third", 2, AlignmentStatus.NeedsReview);
        var fourth = CreateLine("Fourth", 3, AlignmentStatus.NeedsReview);
        var cues = new[] { new SubtitleCue(1, TimeSpan.Zero, TimeSpan.FromSeconds(3), "Existing subtitle") };
        var provider = new FakeProvider(
            new SubtitleTranslationFix(1, "realigned", "Invented text", [1]),
            new SubtitleTranslationFix(2, "supplemented", "Missing translation", []),
            new SubtitleTranslationFix(3, "realigned", "Existing subtitle", [999]),
            new SubtitleTranslationFix(4, "uncertain", "Existing subtitle", [1]));

        var preview = await SubtitleTranslationRepair.PreviewAsync(CreateNotebook(first, second, third, fourth), cues,
            provider, false, null, null, CancellationToken.None);

        Assert.Empty(preview.Changes);
        Assert.False(Assert.Single(provider.Batches, batch => batch.Verify is null).AllowSupplement);
        Assert.Equal(4, preview.Requested);
        Assert.Equal(4, Assert.Single(preview.Suggestions).Line);
    }

    [Fact]
    public async Task Preview_RejectsNearbyTextThatTheVerifierFindsDoesNotTranslateTheWholeCue()
    {
        var notebook = CreateNotebook(CreateLine("by my robot hand? Sorry.", 0, AlignmentStatus.Unmatched),
            CreateLine("I was young. Where's the ship?", 1, AlignmentStatus.Unmatched));
        SubtitleCue[] cues =
        [
            new(1, TimeSpan.Zero, TimeSpan.FromSeconds(1), "你為什麼不肯承認被我的機械手臂嚇壞了？"),
            new(2, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), "太空船呢？在控制室。"),
        ];
        var provider = new FakeProvider(new SubtitleTranslationFix(1, "realigned", cues[0].Text, [1]),
            new SubtitleTranslationFix(2, "realigned", cues[1].Text, [2])) { Verify = _ => [] };

        var preview = await SubtitleTranslationRepair.PreviewAsync(notebook, cues, provider, true, null, null, CancellationToken.None);

        Assert.Empty(preview.Changes);
        Assert.Equal(2, preview.Requested);
        var verification = Assert.Single(provider.Batches, batch => batch.Verify is not null);
        Assert.Equal(2, verification.Verify!.Count);
        Assert.Contains("Sorry.", verification.Lines[0].Original);
        Assert.Contains("I was young.", verification.Lines[1].Original);
        Assert.All(verification.Lines, line => Assert.Empty(line.Candidates));
    }

    [Fact]
    public async Task Preview_RetranslatesRejectedCueWithoutCopyingTheAdjacentAnswer()
    {
        var notebook = CreateNotebook(CreateLine("I was young. Where's the ship?", 0, AlignmentStatus.Unmatched));
        var cues = new[] { new SubtitleCue(2, TimeSpan.Zero, TimeSpan.FromSeconds(1), "太空船呢？在控制室。") };
        const string translation = "我那時還年輕。太空船在哪裡？";
        var provider = new FakeProvider(new SubtitleTranslationFix(1, "realigned", cues[0].Text, [2]))
        {
            Verify = proposals => proposals.Where(proposal => proposal.Kind == "supplemented").ToArray(),
            WithoutCandidates = [new(1, "supplemented", translation, [])],
        };

        var preview = await SubtitleTranslationRepair.PreviewAsync(notebook, cues, provider, true, null, null, CancellationToken.None);

        var result = Assert.Single(preview.Changes).After;
        Assert.Equal(AlignmentStatus.AiSupplemented, result.AlignmentStatus);
        Assert.Equal(translation, result.Translation);
        Assert.Empty(result.TranslationCueSequences);
        Assert.Equal(4, provider.Batches.Count);
    }

    [Fact]
    public async Task Preview_SelectedLinesKeepNotebookNumberingAndAvoidPreviouslyAppliedFragments()
    {
        var prior = CreateLine("She bought bread.", 0, AlignmentStatus.AiAligned) with
        {
            Translation = "她買了麵包",
            TranslationCueSequences = [1],
        };
        var selected = CreateLine("She also bought milk.", 1, AlignmentStatus.NeedsReview);
        var pending = CreateLine("Goodbye.", 2, AlignmentStatus.Unmatched);
        var notebook = CreateNotebook(prior, selected, pending);
        var cues = new[] { new SubtitleCue(1, TimeSpan.Zero, TimeSpan.FromSeconds(2), "她買了麵包也買了牛奶") };
        var provider = new FakeProvider(new SubtitleTranslationFix(2, "realigned", "麵包也買了牛奶", [1]));

        var preview = await SubtitleTranslationRepair.PreviewAsync(notebook, cues, provider, false, null, null,
            CancellationToken.None, new HashSet<Guid> { selected.Id });

        Assert.Equal(1, preview.Requested);
        Assert.Empty(preview.Changes);
        Assert.All(provider.Batches, batch => Assert.Equal(2, Assert.Single(batch.Lines).Line));
    }

    private static Dialogue CreateLine(string text, int start, AlignmentStatus status) =>
        new(Guid.NewGuid(), TimeSpan.FromSeconds(start), TimeSpan.FromSeconds(start + 1), text, null) { AlignmentStatus = status };

    private static Notebook CreateNotebook(params Dialogue[] dialogues) =>
        new(Guid.NewGuid(), "Synthetic", "en", "zh-Hant", dialogues, DateTimeOffset.UnixEpoch);

    private sealed class FakeProvider(params SubtitleTranslationFix[] fixes) : ISubtitleTranslationProvider
    {
        internal List<SubtitleTranslationBatch> Batches { get; } = [];
        internal Func<IReadOnlyList<SubtitleTranslationFix>, IReadOnlyList<SubtitleTranslationFix>> Verify { get; init; } = fixes => fixes;
        internal IReadOnlyList<SubtitleTranslationFix>? WithoutCandidates { get; init; }

        public Task<IReadOnlyList<SubtitleTranslationFix>> RepairAsync(SubtitleTranslationBatch batch, CancellationToken cancellationToken)
        {
            Batches.Add(batch);
            return Task.FromResult(batch.Verify is { } proposals ? Verify(proposals) :
                batch.Lines.All(line => line.Candidates.Length == 0) && WithoutCandidates is { } fallback ? fallback : fixes);
        }
    }
}
