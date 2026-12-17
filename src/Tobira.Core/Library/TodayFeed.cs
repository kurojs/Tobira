namespace Tobira.Core.Library;

/// <summary>One calendar day of the Today feed (may be empty, notably for today itself).</summary>
public sealed record FeedDay<T>(DateOnly Day, IReadOnlyList<T> Items);

/// <summary>
/// Groups new episodes by the local day they were published, like a subscriptions feed:
/// today first, then each earlier day. Today is always present, even with nothing in it.
/// </summary>
public static class TodayFeed
{
    public const int DefaultDays = 7;

    /// <summary>Start of the window, in UTC, so the query can ask the database for it.</summary>
    public static DateTimeOffset WindowStart(DateTimeOffset now, int days = DefaultDays)
    {
        var today = new DateTimeOffset(now.Year, now.Month, now.Day, 0, 0, 0, now.Offset);
        return today.AddDays(-(Math.Max(1, days) - 1)).ToUniversalTime();
    }

    /// <summary>Items without a date or outside the window are left out; each day is newest first.</summary>
    public static IReadOnlyList<FeedDay<T>> Group<T>(
        IEnumerable<T> items,
        Func<T, DateTimeOffset?> published,
        DateTimeOffset now,
        int days = DefaultDays)
    {
        days = Math.Max(1, days);
        var today = DateOnly.FromDateTime(now.DateTime);
        var buckets = Enumerable.Range(0, days)
            .ToDictionary(offset => today.AddDays(-offset), _ => new List<(DateTimeOffset At, T Item)>());

        foreach (var item in items)
        {
            if (published(item) is not { } at)
            {
                continue;
            }

            var day = DateOnly.FromDateTime(at.ToOffset(now.Offset).DateTime);
            if (buckets.TryGetValue(day, out var bucket))
            {
                bucket.Add((at, item));
            }
        }

        return Enumerable.Range(0, days)
            .Select(offset => today.AddDays(-offset))
            .Select(day => new FeedDay<T>(day, buckets[day].OrderByDescending(x => x.At).Select(x => x.Item).ToList()))
            .ToList();
    }
}
