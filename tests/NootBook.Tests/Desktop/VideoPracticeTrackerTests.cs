using NootBook.Desktop.Services;
using NootBook.Package.Sqlite;

namespace NootBook.Tests.Desktop;

public sealed class VideoPracticeTrackerTests
{
    [Fact]
    public void CompletionUsesUnroundedCoverage()
    {
        var progress = new VideoPracticeProgress(Guid.NewGuid(), [new(0, 8990)]);
        var tracker = new VideoPracticeTracker(10000, progress);
        Assert.Equal(89, tracker.Percent);
        Assert.False(tracker.CanComplete);

        tracker.Observe(8.99, TimeSpan.Zero, 1);
        tracker.Observe(9, TimeSpan.FromMilliseconds(60), 1);

        Assert.Equal(90, tracker.Percent);
        Assert.True(tracker.CanComplete);
        Assert.Equal(progress.RoundId, tracker.Snapshot().RoundId);
        Assert.Equal(new VideoPracticeInterval(0, 9000), Assert.Single(tracker.Snapshot().Intervals));
    }

    [Theory]
    [InlineData(0.5, 0.25)]
    [InlineData(1, 0.5)]
    [InlineData(2, 1)]
    public void PlaysAtDifferentSpeedsCreditVideoTime(double speed, double position)
    {
        var tracker = new VideoPracticeTracker(10000, new(Guid.NewGuid(), []));

        tracker.Observe(0, TimeSpan.Zero, speed);
        tracker.Observe(position, TimeSpan.FromMilliseconds(500), speed);

        Assert.Equal((long)(position * 1000), Assert.Single(tracker.Snapshot().Intervals).EndMs);
    }

    [Fact]
    public void SeeksAndMissingSamplesDoNotFillGaps()
    {
        var tracker = new VideoPracticeTracker(10000, new(Guid.NewGuid(), []));
        tracker.Observe(0, TimeSpan.Zero, 1);
        tracker.Observe(0.1, TimeSpan.FromMilliseconds(100), 1);
        tracker.Observe(8, TimeSpan.FromMilliseconds(160), 1);
        tracker.Observe(8.1, TimeSpan.FromMilliseconds(260), 1);
        tracker.Observe(9, TimeSpan.FromMilliseconds(1260), 1);
        tracker.Observe(9.1, TimeSpan.FromMilliseconds(1360), 1);

        Assert.Equal([new(0, 100), new(8000, 8100), new(9000, 9100)], tracker.Snapshot().Intervals);
        Assert.Equal(3, tracker.Percent);
        Assert.False(tracker.CanComplete);
    }

    [Fact]
    public void BreakClearsOnlyTheSamplingBaseline()
    {
        var tracker = new VideoPracticeTracker(10000, new(Guid.NewGuid(), []));
        tracker.Observe(0, TimeSpan.Zero, 1);
        tracker.Observe(0.2, TimeSpan.FromMilliseconds(200), 1);
        tracker.BreakContinuity();
        tracker.Observe(0.3, TimeSpan.FromMilliseconds(300), 1);
        tracker.Observe(0.4, TimeSpan.FromMilliseconds(400), 1);

        Assert.Equal([new(0, 200), new(300, 400)], tracker.Snapshot().Intervals);
        Assert.Equal(3, tracker.Percent);
    }

    [Fact]
    public void ChangingSpeedEstablishesANewSamplingBaseline()
    {
        var tracker = new VideoPracticeTracker(10000, new(Guid.NewGuid(), []));
        tracker.Observe(0, TimeSpan.Zero, 1);
        tracker.Observe(0.1, TimeSpan.FromMilliseconds(100), 1);
        tracker.Observe(0.3, TimeSpan.FromMilliseconds(200), 2);
        tracker.Observe(0.5, TimeSpan.FromMilliseconds(300), 2);

        Assert.Equal([new(0, 100), new(300, 500)], tracker.Snapshot().Intervals);
    }

    [Fact]
    public void OverlappingSamplesCountOnlyNewCoverage()
    {
        var tracker = new VideoPracticeTracker(10000, new(Guid.NewGuid(), [new(0, 300), new(400, 600)]));
        tracker.Observe(0.1, TimeSpan.Zero, 1);
        tracker.Observe(0.2, TimeSpan.FromMilliseconds(100), 1);
        Assert.Equal(0, tracker.Revision);

        tracker.BreakContinuity();
        tracker.Observe(0.25, TimeSpan.FromMilliseconds(200), 1);
        tracker.Observe(0.55, TimeSpan.FromMilliseconds(500), 1);

        Assert.Equal(new VideoPracticeInterval(0, 600), Assert.Single(tracker.Snapshot().Intervals));
        Assert.Equal(6, tracker.Percent);
        Assert.Equal(1, tracker.Revision);
    }

    [Fact]
    public void UnknownDurationCannotAccumulateCoverage()
    {
        var tracker = new VideoPracticeTracker(0, new(Guid.NewGuid(), []));
        tracker.Observe(0, TimeSpan.Zero, 1);
        tracker.Observe(0.5, TimeSpan.FromMilliseconds(500), 1);

        Assert.Empty(tracker.Snapshot().Intervals);
        Assert.Equal(0, tracker.Percent);
        Assert.False(tracker.CanComplete);
    }
}
