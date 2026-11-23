using NootBook.Application.Analysis;
using NootBook.Infrastructure.Analysis;

namespace NootBook.Tests.Infrastructure;

public sealed class CheckpointedSubtitleTranslationProviderTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "nootbook-translation-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task NewProvider_ReusesCompletedRequestsAndRetriesFailedVerification()
    {
        var original = new SubtitleTranslationBatch("en", "zh-Hant", true, [new(1, "See you tomorrow.", [], [])]);
        var proposal = new SubtitleTranslationFix(1, "supplemented", "明天見。", []);
        var verification = original with { Verify = [proposal] };
        var firstProvider = new FakeProvider(batch => batch.Verify is null ? [proposal] : throw new IOException("Connection interrupted"));
        var firstRun = new CheckpointedSubtitleTranslationProvider(firstProvider, directory, "model-one");
        await firstRun.RepairAsync(original, CancellationToken.None);
        await Assert.ThrowsAsync<IOException>(() => firstRun.RepairAsync(verification, CancellationToken.None));

        var secondProvider = new FakeProvider(_ => [proposal]);
        var secondRun = new CheckpointedSubtitleTranslationProvider(secondProvider, directory, "model-one");
        Assert.Equal(proposal.Translation, Assert.Single(await secondRun.RepairAsync(original, CancellationToken.None)).Translation);
        await secondRun.RepairAsync(verification, CancellationToken.None);

        Assert.Same(verification, Assert.Single(secondProvider.Requests));
    }

    [Fact]
    public async Task ChangingInputModelOrSupplementOption_MissesCheckpoint()
    {
        var original = new SubtitleTranslationBatch("en", "zh-Hant", true, [new(1, "See you tomorrow.", [], [])]);
        var provider = new FakeProvider(_ => []);
        var first = new CheckpointedSubtitleTranslationProvider(provider, directory, "model-one");
        await first.RepairAsync(original, CancellationToken.None);
        await first.RepairAsync(original, CancellationToken.None);
        Assert.Single(provider.Requests);

        var differentModel = new CheckpointedSubtitleTranslationProvider(provider, directory, "model-two");
        await differentModel.RepairAsync(original, CancellationToken.None);
        await first.RepairAsync(original with { AllowSupplement = false }, CancellationToken.None);
        await first.RepairAsync(original with { Lines = [new(1, "See you next week.", [], [])] }, CancellationToken.None);
        Assert.Equal(4, provider.Requests.Count);
    }

    [Fact]
    public async Task DirectTranslation_DoesNotReuseRepairCheckpointOrCacheIncompleteReply()
    {
        var repair = new SubtitleTranslationBatch("en", "zh-Hant", true, [new(1, "See you tomorrow.", [], [])]);
        var direct = repair with { DirectTranslation = true };
        var provider = new FakeProvider(_ => []);
        var checkpoint = new CheckpointedSubtitleTranslationProvider(provider, directory, "model-one");

        await checkpoint.RepairAsync(repair, CancellationToken.None);
        await Assert.ThrowsAsync<InvalidDataException>(() => checkpoint.RepairAsync(direct, CancellationToken.None));
        Assert.Equal(new[] { repair, direct }, provider.Requests);

        var retryProvider = new FakeProvider(_ => [new(1, "supplemented", "明天見。", [])]);
        var retry = new CheckpointedSubtitleTranslationProvider(retryProvider, directory, "model-one");
        await retry.RepairAsync(direct, CancellationToken.None);
        await retry.RepairAsync(direct, CancellationToken.None);
        Assert.Same(direct, Assert.Single(retryProvider.Requests));
    }

    public void Dispose()
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
    }

    private sealed class FakeProvider(Func<SubtitleTranslationBatch, IReadOnlyList<SubtitleTranslationFix>> respond)
        : ISubtitleTranslationProvider
    {
        internal List<SubtitleTranslationBatch> Requests { get; } = [];

        public Task<IReadOnlyList<SubtitleTranslationFix>> RepairAsync(SubtitleTranslationBatch batch, CancellationToken cancellationToken)
        {
            Requests.Add(batch);
            return Task.FromResult(respond(batch));
        }
    }
}
