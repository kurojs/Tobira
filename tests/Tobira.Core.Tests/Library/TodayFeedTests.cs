using Tobira.Core.Library;

namespace Tobira.Core.Tests.Library;

public class TodayFeedTests
{
    private static readonly TimeSpan Offset = TimeSpan.FromHours(-6);
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 9, 30, 0, Offset);

    private sealed record Item(string Name, DateTimeOffset? At);

    private static DateTimeOffset At(int day, int hour) => new(2026, 12, day, hour, 0, 0, Offset);

    [Fact]
    public void Groups_by_local_day_newest_first_and_always_lists_today()
    {
        var items = new[]
        {
            new Item("old", At(14, 8)),
            new Item("morning", At(15, 6)),
            new Item("earlier", At(15, 1)),
            new Item("none", null),
            new Item("too old", At(1, 8)),
        };

        var days = TodayFeed.Group(items, i => i.At, Now, 3);

        Assert.Equal(3, days.Count);
        Assert.Equal(new DateOnly(2026, 12, 15), days[0].Day);
        Assert.Equal(new[] { "morning", "earlier" }, days[0].Items.Select(i => i.Name));
        Assert.Equal(new[] { "old" }, days[1].Items.Select(i => i.Name));
        Assert.Empty(days[2].Items);
    }

    [Fact]
    public void Day_boundary_uses_the_local_offset_not_utc()
    {
        // 02:00 UTC on the 16th is still 20:00 on the 15th locally.
        var late = new Item("late", new DateTimeOffset(2026, 12, 16, 2, 0, 0, TimeSpan.Zero));
        var days = TodayFeed.Group(new[] { late }, i => i.At, Now, 2);
        Assert.Equal(new[] { "late" }, days[0].Items.Select(i => i.Name));
    }

    [Fact]
    public void Empty_feed_still_has_today()
    {
        var days = TodayFeed.Group(Array.Empty<Item>(), i => i.At, Now);
        Assert.Equal(TodayFeed.DefaultDays, days.Count);
        Assert.All(days, d => Assert.Empty(d.Items));
    }

    [Fact]
    public void Window_starts_at_local_midnight_of_the_first_day()
    {
        var start = TodayFeed.WindowStart(Now, 2);
        Assert.Equal(new DateTimeOffset(2026, 12, 14, 0, 0, 0, Offset), start);
    }
}
