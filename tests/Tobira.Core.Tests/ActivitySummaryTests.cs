using Tobira.Core.Study;

namespace Tobira.Core.Tests;

public class ActivitySummaryTests
{
    private static readonly DateOnly Today = new(2026, 12, 17);

    [Fact]
    public void Summary_adds_up_periods_streaks_and_best_day()
    {
        var days = new Dictionary<DateOnly, double>
        {
            [Today.AddDays(-40)] = 100,
            [Today.AddDays(-39)] = 100,
            [Today.AddDays(-38)] = 100,
            [Today.AddDays(-1)] = 600,
            [Today] = 300,
            [Today.AddDays(-3)] = 0.5,
        };

        var summary = ActivitySummary.From(days, Today);

        Assert.Equal(1200, summary.Total);
        Assert.Equal(300, summary.Today);
        Assert.Equal(900, summary.Last7Days);
        Assert.Equal(900, summary.Last30Days);
        Assert.Equal(1200, summary.Last365Days);
        Assert.Equal(5, summary.ActiveDays);
        Assert.Equal(240, summary.AveragePerActiveDay);
        Assert.Equal(Today.AddDays(-1), summary.BestDay);
        Assert.Equal(2, summary.CurrentStreak);
        Assert.Equal(3, summary.LongestStreak);
    }

    [Fact]
    public void Empty_history_has_no_best_day()
    {
        var summary = ActivitySummary.From(new Dictionary<DateOnly, double>(), Today);

        Assert.Null(summary.BestDay);
        Assert.Equal(0, summary.LongestStreak);
        Assert.Equal(0, summary.AveragePerActiveDay);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(900, 2)]
    [InlineData(1800, 3)]
    [InlineData(3600, 4)]
    public void Level_grows_with_listened_time(double seconds, int level) =>
        Assert.Equal(level, ActivitySummary.Level(seconds));

    [Fact]
    public void Grid_starts_on_the_first_weekday_and_ends_in_the_current_week()
    {
        var start = ActivitySummary.GridStart(Today, 53, DayOfWeek.Monday);

        Assert.Equal(DayOfWeek.Monday, start.DayOfWeek);
        Assert.InRange(Today.DayNumber - start.DayNumber, 52 * 7, (53 * 7) - 1);
    }
}