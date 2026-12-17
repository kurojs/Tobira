namespace Tobira.Core.Study;

public static class ListeningStreak
{
    /// <summary>
    /// Consecutive days with listening that end today. A streak that reached yesterday is still alive,
    /// because today is not over yet.
    /// </summary>
    public static int Count(IEnumerable<DateOnly> listenedDays, DateOnly today)
    {
        var days = listenedDays.ToHashSet();
        var day = days.Contains(today) ? today : today.AddDays(-1);
        var count = 0;
        while (days.Contains(day))
        {
            count++;
            day = day.AddDays(-1);
        }

        return count;
    }
}
