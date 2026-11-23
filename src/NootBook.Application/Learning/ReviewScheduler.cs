namespace NootBook.Application.Learning;

/// <summary>Four familiarity ratings used by daily review.</summary>
public enum ReviewRating
{
    /// <summary>Present the card again today.</summary>
    Again,
    /// <summary>Present the card tomorrow.</summary>
    Hard,
    /// <summary>Advance one interval.</summary>
    Good,
    /// <summary>Advance two intervals.</summary>
    Easy,
}

/// <summary>One immutable rating with the schedule decided at the time it was recorded.</summary>
public sealed record ReviewEvent(Guid Id, Guid NotebookId, Guid CardId, DateTimeOffset ReviewedUtc, ReviewRating Rating,
    int Step, int IntervalDays, int ScheduleVersion);

/// <summary>The last rating and the next local review date derived from it.</summary>
public sealed record ReviewProgress(ReviewEvent LastReview, DateOnly DueOn);

/// <summary>Versioned fixed intervals for offline review.</summary>
public static class ReviewScheduler
{
    private static readonly int[] Intervals = [0, 1, 3, 7, 14, 30, 60];

    /// <summary>Creates a rating using a supplied UTC clock and prior event.</summary>
    public static ReviewEvent Record(Guid id, Guid notebookId, Guid cardId, DateTimeOffset now, ReviewRating rating, ReviewEvent? previous)
    {
        var step = Math.Clamp(previous?.Step ?? 0, 0, Intervals.Length - 1);
        step = rating switch
        {
            ReviewRating.Again => 0,
            ReviewRating.Hard => 1,
            ReviewRating.Good => Math.Min(step + 1, Intervals.Length - 1),
            ReviewRating.Easy => Math.Min(step + 2, Intervals.Length - 1),
            _ => throw new ArgumentOutOfRangeException(nameof(rating)),
        };
        return new(id, notebookId, cardId, now.ToUniversalTime(), rating, step, Intervals[step], 1);
    }

    /// <summary>Projects current schedules from chronological review events.</summary>
    public static IReadOnlyDictionary<(Guid NotebookId, Guid CardId), ReviewProgress> GetProgress(
        IEnumerable<ReviewEvent> history, TimeZoneInfo zone) =>
        history.GroupBy(item => (item.NotebookId, item.CardId))
            .ToDictionary(group => group.Key, group =>
            {
                var last = group.Last();
                return new ReviewProgress(last, DueDay(last, zone));
            });

    /// <summary>Computes the due calendar day in the learner's current local time zone.</summary>
    public static DateOnly DueDay(ReviewEvent review, TimeZoneInfo zone) => LocalDay(review.ReviewedUtc, zone).AddDays(review.IntervalDays);

    /// <summary>Returns the calendar day for a timestamp in the learner's time zone.</summary>
    public static DateOnly LocalDay(DateTimeOffset timestamp, TimeZoneInfo zone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(timestamp, zone).DateTime);
}
