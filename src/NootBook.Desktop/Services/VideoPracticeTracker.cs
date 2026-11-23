using NootBook.Package.Sqlite;

namespace NootBook.Desktop.Services;

internal sealed class VideoPracticeTracker
{
    // Sampling normally runs every 60 ms. Allow for frame and IPC timing without crediting long gaps.
    private const double MaximumSampleGapMs = 750;
    private const double PositionToleranceMs = 120;

    private readonly long durationMs;
    private readonly Guid roundId;
    private readonly List<VideoPracticeInterval> intervals;
    private Sample? previous;
    private long coveredMs;

    internal VideoPracticeTracker(long durationMs, VideoPracticeProgress progress)
    {
        this.durationMs = Math.Max(0, durationMs);
        roundId = progress.RoundId;
        intervals = VideoPracticeProgress.MergeIntervals(progress.Intervals).ToList();
        coveredMs = new VideoPracticeProgress(roundId, intervals).GetCoveredMilliseconds(this.durationMs);
    }

    internal int Percent => durationMs > 0 ? (int)(coveredMs * 100m / durationMs) : 0;
    internal bool CanComplete => Percent >= VideoPracticeProgress.CompletionThresholdPercent;
    internal long Revision { get; private set; }

    internal void Observe(double positionSeconds, TimeSpan elapsed, double speed)
    {
        if (durationMs == 0 || !double.IsFinite(positionSeconds) || positionSeconds < 0 ||
            !double.IsFinite(speed) || speed <= 0)
        {
            BreakContinuity();
            return;
        }

        var roundedPosition = Math.Round(positionSeconds * 1000);
        var positionMs = roundedPosition >= durationMs ? durationMs : (long)roundedPosition;
        var sample = new Sample(positionMs, elapsed, speed);
        var last = previous;
        if (last is { } unchanged && unchanged.PositionMs == positionMs && unchanged.Speed == speed)
            return;

        previous = sample;
        if (last is not { } prior || prior.Speed != speed)
            return;

        var gapMs = (elapsed - prior.Elapsed).TotalMilliseconds;
        var advanceMs = positionMs - prior.PositionMs;
        if (gapMs > 0 && gapMs <= MaximumSampleGapMs && advanceMs > 0 &&
            advanceMs <= gapMs * speed + PositionToleranceMs)
            AddInterval(prior.PositionMs, positionMs);
    }

    internal void BreakContinuity() => previous = null;

    internal VideoPracticeProgress Snapshot() => new(roundId, intervals.ToArray());

    private void AddInterval(long startMs, long endMs)
    {
        var first = intervals.Count;
        while (first > 0 && intervals[first - 1].EndMs >= startMs)
            first--;

        var removedCoverage = 0L;
        var next = first;
        while (next < intervals.Count && intervals[next].StartMs <= endMs)
        {
            var interval = intervals[next++];
            removedCoverage += Math.Min(interval.EndMs, durationMs) - interval.StartMs;
            startMs = Math.Min(startMs, interval.StartMs);
            endMs = Math.Max(endMs, interval.EndMs);
        }

        var addedCoverage = Math.Min(endMs, durationMs) - startMs - removedCoverage;
        if (addedCoverage == 0)
            return;

        intervals.RemoveRange(first, next - first);
        intervals.Insert(first, new VideoPracticeInterval(startMs, endMs));
        coveredMs += addedCoverage;
        Revision++;
    }

    private readonly record struct Sample(long PositionMs, TimeSpan Elapsed, double Speed);
}
