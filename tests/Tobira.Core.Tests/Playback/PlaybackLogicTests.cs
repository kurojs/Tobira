using Tobira.Core.Playback;
using Tobira.Core.Tests.Catalog;

namespace Tobira.Core.Tests.Playback;

public class PlaybackQueueTests
{
    private static QueueItem Item(string id) => new()
    {
        EpisodeId = id,
        CollectionId = 1,
        Title = id,
        AudioUrl = $"https://example.com/{id}.mp3",
    };

    [Fact]
    public void SetQueue_SelectsStartIndexAndReportsNext()
    {
        var queue = new PlaybackQueue();

        var current = queue.SetQueue(new[] { Item("a"), Item("b"), Item("c") }, startIndex: 1);

        Assert.Equal("b", current!.EpisodeId);
        Assert.True(queue.HasNext);
        Assert.Equal("c", queue.MoveNext()!.EpisodeId);
        Assert.False(queue.HasNext);
        Assert.Null(queue.MoveNext());
    }

    [Fact]
    public void Enqueue_AppendsAtTheEnd_PlayNextInsertsAfterCurrent()
    {
        var queue = new PlaybackQueue();
        queue.SetQueue(new[] { Item("a"), Item("b") });
        queue.Enqueue(Item("z"));
        queue.PlayNext(Item("x"));

        Assert.Equal(new[] { "a", "x", "b", "z" }, queue.Items.Select(i => i.EpisodeId));
        Assert.Equal("a", queue.Current!.EpisodeId);
    }

    [Fact]
    public void Move_ReordersAndKeepsCurrentItemSelected()
    {
        var queue = new PlaybackQueue();
        queue.SetQueue(new[] { Item("a"), Item("b"), Item("c"), Item("d") }, startIndex: 1);

        Assert.True(queue.Move(1, 3));

        Assert.Equal(new[] { "a", "c", "d", "b" }, queue.Items.Select(i => i.EpisodeId));
        Assert.Equal("b", queue.Current!.EpisodeId);
        Assert.Equal(3, queue.CurrentIndex);
    }

    [Fact]
    public void Move_BeforeCurrent_AdjustsIndex()
    {
        var queue = new PlaybackQueue();
        queue.SetQueue(new[] { Item("a"), Item("b"), Item("c") }, startIndex: 2);

        queue.Move(0, 2);

        Assert.Equal(new[] { "b", "c", "a" }, queue.Items.Select(i => i.EpisodeId));
        Assert.Equal("c", queue.Current!.EpisodeId);
        Assert.Equal(1, queue.CurrentIndex);
    }

    [Fact]
    public void Move_InvalidIndexes_ReturnsFalse()
    {
        var queue = new PlaybackQueue();
        queue.SetQueue(new[] { Item("a") });

        Assert.False(queue.Move(0, 0));
        Assert.False(queue.Move(-1, 0));
        Assert.False(queue.Move(0, 5));
    }

    [Fact]
    public void Remove_UpdatesIndexAndRejectsUnknown()
    {
        var queue = new PlaybackQueue();
        queue.SetQueue(new[] { Item("a"), Item("b"), Item("c") }, startIndex: 1);

        Assert.True(queue.Remove("a"));
        Assert.Equal("b", queue.Current!.EpisodeId);
        Assert.Equal(0, queue.CurrentIndex);

        Assert.True(queue.Remove("b"));
        Assert.Equal("c", queue.Current!.EpisodeId);

        Assert.False(queue.Remove("nope"));
    }

    [Fact]
    public void Remove_LastItem_EmptiesCurrent()
    {
        var queue = new PlaybackQueue();
        queue.SetQueue(new[] { Item("a") });

        Assert.True(queue.Remove("a"));
        Assert.Null(queue.Current);
        Assert.True(queue.IsEmpty);
        Assert.False(queue.HasNext);
    }

    [Fact]
    public void PlayAt_OutOfRange_ReturnsNull()
    {
        var queue = new PlaybackQueue();
        queue.SetQueue(new[] { Item("a") });

        Assert.Null(queue.PlayAt(3));
        Assert.Null(queue.PlayAt(-1));
        Assert.Equal("a", queue.PlayAt(0)!.EpisodeId);
    }

    [Fact]
    public void SetQueue_EmptyClearsCursor()
    {
        var queue = new PlaybackQueue();
        queue.SetQueue(Array.Empty<QueueItem>());

        Assert.Null(queue.Current);
        Assert.True(queue.IsEmpty);
    }
}

public class PlaybackPolicyTests
{
    [Theory]
    [InlineData(0.1, 0.5)]
    [InlineData(0.5, 0.5)]
    [InlineData(1.0, 1.0)]
    [InlineData(2.5, 2.5)]
    [InlineData(3.0, 3.0)]
    [InlineData(9.0, 3.0)]
    [InlineData(double.NaN, 1.0)]
    public void ClampSpeed_KeepsSupportedRange(double input, double expected)
    {
        Assert.Equal(expected, PlaybackPolicy.ClampSpeed(input), 3);
    }

    [Fact]
    public void CycleSpeed_MovesThroughStepsAndStopsAtBounds()
    {
        Assert.Equal(1.25, PlaybackPolicy.CycleSpeed(1.0, 1), 3);
        Assert.Equal(0.75, PlaybackPolicy.CycleSpeed(1.0, -1), 3);
        Assert.Equal(0.5, PlaybackPolicy.CycleSpeed(0.5, -1), 3);
        Assert.Equal(3.0, PlaybackPolicy.CycleSpeed(3.0, 1), 3);
    }

    [Fact]
    public void ResumePosition_RespectsMinimumAndNearEnd()
    {
        var duration = TimeSpan.FromMinutes(30);

        Assert.Equal(TimeSpan.Zero, PlaybackPolicy.ResumePosition(TimeSpan.FromSeconds(3), duration));
        Assert.Equal(TimeSpan.FromMinutes(5), PlaybackPolicy.ResumePosition(TimeSpan.FromMinutes(5), duration));
        Assert.Equal(
            TimeSpan.Zero,
            PlaybackPolicy.ResumePosition(TimeSpan.FromMinutes(29.5), duration));
        Assert.Equal(
            TimeSpan.FromMinutes(28),
            PlaybackPolicy.ResumePosition(TimeSpan.FromMinutes(28), duration));
    }

    [Fact]
    public void ResumePosition_WithoutDuration_KeepsSavedPosition()
    {
        var saved = TimeSpan.FromMinutes(12);

        Assert.Equal(saved, PlaybackPolicy.ResumePosition(saved, null));
    }

    [Fact]
    public void Skip_ClampsToEpisodeBounds()
    {
        var duration = TimeSpan.FromMinutes(10);

        Assert.Equal(
            TimeSpan.FromSeconds(5),
            PlaybackPolicy.Skip(TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(-15), duration));
        Assert.Equal(
            TimeSpan.Zero,
            PlaybackPolicy.Skip(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(-15), duration));
        Assert.Equal(
            duration,
            PlaybackPolicy.Skip(TimeSpan.FromSeconds(599), TimeSpan.FromSeconds(30), duration));
        Assert.Equal(
            TimeSpan.FromMinutes(1),
            PlaybackPolicy.Skip(TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30), null));
    }

    [Fact]
    public void Fraction_HandlesUnknownDuration()
    {
        Assert.Equal(0, PlaybackPolicy.Fraction(TimeSpan.FromMinutes(5), null));
        Assert.Equal(0.5, PlaybackPolicy.Fraction(TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10)), 3);
        Assert.Equal(1, PlaybackPolicy.Fraction(TimeSpan.FromMinutes(20), TimeSpan.FromMinutes(10)), 3);
    }

    [Fact]
    public void ShouldPersist_WritesOnIntervalOrAtEnd()
    {
        var duration = TimeSpan.FromMinutes(10);

        Assert.False(PlaybackPolicy.ShouldPersist(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(30), duration));
        Assert.True(PlaybackPolicy.ShouldPersist(TimeSpan.FromSeconds(11), TimeSpan.FromSeconds(30), duration));
        Assert.True(PlaybackPolicy.ShouldPersist(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(599.5), duration));
    }
}

public class SleepTimerTests
{
    [Fact]
    public void Tick_ExpiresOnceWhenDeadlinePasses()
    {
        var time = new ManualTimeProvider();
        var timer = new SleepTimer(time);

        timer.Start(TimeSpan.FromMinutes(10));
        Assert.True(timer.IsRunning);
        Assert.Equal(TimeSpan.FromMinutes(10), timer.Remaining);

        time.Advance(TimeSpan.FromMinutes(9));
        Assert.False(timer.Tick());
        Assert.True(timer.IsRunning);

        time.Advance(TimeSpan.FromMinutes(1));
        Assert.True(timer.Tick());
        Assert.False(timer.IsRunning);
        Assert.False(timer.Tick());
    }

    [Fact]
    public void Extend_AddsTimeOrStartsWhenIdle()
    {
        var time = new ManualTimeProvider();
        var timer = new SleepTimer(time);

        timer.Extend(TimeSpan.FromMinutes(5));
        Assert.True(timer.IsRunning);
        Assert.Equal(TimeSpan.FromMinutes(5), timer.Remaining);

        time.Advance(TimeSpan.FromMinutes(2));
        timer.Extend(TimeSpan.FromMinutes(10));
        Assert.Equal(TimeSpan.FromMinutes(13), timer.Remaining);
    }

    [Fact]
    public void Stop_CancelsDeadline()
    {
        var time = new ManualTimeProvider();
        var timer = new SleepTimer(time);

        timer.Start(TimeSpan.FromMinutes(1));
        timer.Stop();

        time.Advance(TimeSpan.FromMinutes(2));
        Assert.False(timer.Tick());
        Assert.False(timer.IsRunning);
    }

    [Fact]
    public void Start_NonPositive_Stops()
    {
        var timer = new SleepTimer(new ManualTimeProvider());

        timer.Start(TimeSpan.Zero);

        Assert.False(timer.IsRunning);
    }

    [Fact]
    public void Remaining_NeverGoesNegative()
    {
        var time = new ManualTimeProvider();
        var timer = new SleepTimer(time);

        timer.Start(TimeSpan.FromMinutes(1));
        time.Advance(TimeSpan.FromMinutes(5));

        Assert.Equal(TimeSpan.Zero, timer.Remaining);
    }
}
