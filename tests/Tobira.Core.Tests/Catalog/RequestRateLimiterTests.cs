using Tobira.Core.Catalog;

namespace Tobira.Core.Tests.Catalog;

public class RequestRateLimiterTests
{
    [Fact]
    public async Task Acquire_UnderLimit_DoesNotWait()
    {
        var time = new ManualTimeProvider();
        var limiter = new RequestRateLimiter(20, TimeSpan.FromMinutes(1), time);

        for (var i = 0; i < 20; i++)
        {
            var wait = await limiter.AcquireAsync();
            Assert.Equal(TimeSpan.Zero, wait);
        }

        Assert.Equal(20, limiter.CountInWindow);
    }

    [Fact]
    public async Task Acquire_OverLimit_WaitsForOldestSlotToExpire()
    {
        var time = new ManualTimeProvider();
        var limiter = new RequestRateLimiter(20, TimeSpan.FromMinutes(1), time);

        for (var i = 0; i < 20; i++)
        {
            await limiter.AcquireAsync();
        }

        time.Advance(TimeSpan.FromSeconds(15));
        var wait = await limiter.AcquireAsync();

        Assert.Equal(TimeSpan.FromSeconds(45), wait);
    }

    [Fact]
    public async Task Acquire_AfterWindowRolls_PassesImmediately()
    {
        var time = new ManualTimeProvider();
        var limiter = new RequestRateLimiter(2, TimeSpan.FromMinutes(1), time);

        await limiter.AcquireAsync();
        await limiter.AcquireAsync();
        Assert.Equal(2, limiter.CountInWindow);

        time.Advance(TimeSpan.FromSeconds(61));

        var wait = await limiter.AcquireAsync();
        Assert.Equal(TimeSpan.Zero, wait);
        Assert.Equal(1, limiter.CountInWindow);
    }

    [Fact]
    public async Task Acquire_ManyOverLimit_SchedulesSlotsInOrder()
    {
        var time = new ManualTimeProvider();
        var limiter = new RequestRateLimiter(2, TimeSpan.FromSeconds(10), time);

        var waits = new List<TimeSpan>();
        for (var i = 0; i < 4; i++)
        {
            waits.Add(await limiter.AcquireAsync());
        }

        Assert.Equal(TimeSpan.Zero, waits[0]);
        Assert.Equal(TimeSpan.Zero, waits[1]);
        Assert.Equal(TimeSpan.FromSeconds(10), waits[2]);
        Assert.Equal(TimeSpan.FromSeconds(10), waits[3]);
    }

    [Fact]
    public void Constructor_RejectsNonPositiveValues()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new RequestRateLimiter(0, TimeSpan.FromMinutes(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RequestRateLimiter(5, TimeSpan.Zero));
    }
}
