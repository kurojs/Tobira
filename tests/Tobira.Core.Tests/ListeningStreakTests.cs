using Tobira.Core.Study;

namespace Tobira.Core.Tests;

public class ListeningStreakTests
{
    [Fact]
    public void Streak_counts_consecutive_days_and_survives_until_the_day_ends()
    {
        var today = new DateOnly(2026, 3, 2);
        DateOnly[] days = [today.AddDays(-1), today.AddDays(-2), today.AddDays(-2), today.AddDays(-4)];

        Assert.Equal(2, ListeningStreak.Count(days, today));
        Assert.Equal(3, ListeningStreak.Count([.. days, today], today));
        Assert.Equal(0, ListeningStreak.Count(days, today.AddDays(1)));
        Assert.Equal(0, ListeningStreak.Count([], today));
    }
}
