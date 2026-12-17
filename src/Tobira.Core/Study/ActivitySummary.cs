namespace Tobira.Core.Study;

/// <summary>Listening figures for the Activity section, computed from seconds per day.</summary>
public sealed record ActivitySummary(
    double Total,
    double Today,
    double Last7Days,
    double Last30Days,
    double Last365Days,
    int ActiveDays,
    double AveragePerActiveDay,
    DateOnly? BestDay,
    double BestDaySeconds,
    int CurrentStreak,
    int LongestStreak)
{
    public static ActivitySummary From(IReadOnlyDictionary<DateOnly, double> days, DateOnly today)
    {
        // Same rule as the streak: a day counts from one second of listening. Future days are ignored.
        var active = days.Where(p => p.Value >= 1 && p.Key <= today).OrderBy(p => p.Key).ToList();
        var total = active.Sum(p => p.Value);
        double Since(int count) => active.Where(p => p.Key >= today.AddDays(-(count - 1))).Sum(p => p.Value);

        var longest = 0;
        var run = 0;
        DateOnly? previous = null;
        foreach (var (day, _) in active)
        {
            run = previous is { } last && day == last.AddDays(1) ? run + 1 : 1;
            longest = Math.Max(longest, run);
            previous = day;
        }

        var best = active.OrderByDescending(p => p.Value).FirstOrDefault();
        return new ActivitySummary(
            total,
            Since(1),
            Since(7),
            Since(30),
            Since(365),
            active.Count,
            active.Count == 0 ? 0 : total / active.Count,
            active.Count == 0 ? null : best.Key,
            active.Count == 0 ? 0 : best.Value,
            ListeningStreak.Count(active.Select(p => p.Key), today),
            longest);
    }

    /// <summary>Shade of a grid cell: 0 none, then under 15, 30 and 60 minutes, and an hour or more.</summary>
    public static int Level(double seconds) => seconds switch
    {
        < 1 => 0,
        < 900 => 1,
        < 1800 => 2,
        < 3600 => 3,
        _ => 4,
    };

    /// <summary>First cell of a grid with <paramref name="weeks"/> columns whose last one holds today.</summary>
    public static DateOnly GridStart(DateOnly today, int weeks, DayOfWeek firstDayOfWeek)
    {
        var intoWeek = ((int)today.DayOfWeek - (int)firstDayOfWeek + 7) % 7;
        return today.AddDays(-intoWeek - ((weeks - 1) * 7));
    }
}
