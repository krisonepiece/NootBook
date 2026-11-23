namespace NootBook.Domain.Common;

/// <summary>
/// Half-open media time interval <c>[Start, End)</c> in whole milliseconds.
/// Enforces <c>0 ≤ Start &lt; End</c> so every timeline value in the domain is valid by construction.
/// </summary>
public readonly record struct TimeRange
{
    /// <summary>Creates a validated time range.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Start is negative, not before End, or not whole milliseconds.</exception>
    public TimeRange(TimeSpan start, TimeSpan end)
    {
        if (start < TimeSpan.Zero || end <= start)
        {
            throw new ArgumentOutOfRangeException(nameof(start), $"Time range must satisfy 0 <= start < end (got {start} -> {end}).");
        }

        if (start.Ticks % TimeSpan.TicksPerMillisecond != 0 || end.Ticks % TimeSpan.TicksPerMillisecond != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(start), "Time range must use whole milliseconds.");
        }

        Start = start;
        End = end;
    }

    /// <summary>Inclusive start.</summary>
    public TimeSpan Start { get; }

    /// <summary>Exclusive end.</summary>
    public TimeSpan End { get; }

    /// <summary>Length of the range.</summary>
    public TimeSpan Duration => End - Start;

    /// <summary>Midpoint of the range.</summary>
    public TimeSpan Center => Start + (Duration / 2);

    /// <summary>Start in milliseconds.</summary>
    public long StartMs => (long)Start.TotalMilliseconds;

    /// <summary>End in milliseconds.</summary>
    public long EndMs => (long)End.TotalMilliseconds;

    /// <summary>Creates a range from millisecond values.</summary>
    public static TimeRange FromMilliseconds(long startMs, long endMs) =>
        new(TimeSpan.FromMilliseconds(startMs), TimeSpan.FromMilliseconds(endMs));

    /// <summary>Returns the overlapping duration with another range, or zero.</summary>
    public TimeSpan OverlapWith(TimeRange other)
    {
        var start = Start > other.Start ? Start : other.Start;
        var end = End < other.End ? End : other.End;
        return end > start ? end - start : TimeSpan.Zero;
    }

    /// <summary>Moves the range by a signed millisecond offset (subtitle offset correction).</summary>
    /// <exception cref="ArgumentOutOfRangeException">The shifted range would start before zero.</exception>
    public TimeRange Shift(int offsetMs)
    {
        var offset = TimeSpan.FromMilliseconds(offsetMs);
        if (Start + offset < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(offsetMs), "Offset creates negative subtitle time.");
        }

        return new TimeRange(Start + offset, End + offset);
    }

    /// <summary>Expands both ends by <paramref name="paddingMs"/>, clamped to <c>[0, limitMs]</c>.</summary>
    public TimeRange Pad(int paddingMs, long limitMs) =>
        FromMilliseconds(Math.Max(0, StartMs - paddingMs), Math.Min(limitMs, EndMs + paddingMs));
}
