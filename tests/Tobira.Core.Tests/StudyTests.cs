using Tobira.Core.Study;
using Tobira.Core.Transcripts;

namespace Tobira.Core.Tests;

public class StudyTests
{
    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    private static SubtitleTrack Track(TimeSpan offset = default) => new(
        new[]
        {
            new SubtitleCue { Start = S(1), End = S(3), Text = "一行目" },
            new SubtitleCue { Start = S(4), End = S(6), Text = "二行目" },
        },
        offset);

    // --- A-B loop ---

    [Fact]
    public void AbLoop_IsInactiveUntilBothPointsAreSet()
    {
        var loop = new AbLoop();
        Assert.False(loop.IsActive);
        Assert.Null(loop.WrapTarget(S(10)));

        loop.SetA(S(5));
        Assert.False(loop.IsActive);
        Assert.Null(loop.WrapTarget(S(10)));
    }

    [Fact]
    public void AbLoop_WrapsToAWhenPlayheadReachesB()
    {
        var loop = new AbLoop();
        loop.SetA(S(5));
        Assert.True(loop.SetB(S(9)));

        Assert.Null(loop.WrapTarget(S(8.9)));
        Assert.Equal(S(5), loop.WrapTarget(S(9)));
        Assert.Equal(S(5), loop.WrapTarget(S(12)));
    }

    [Fact]
    public void AbLoop_PullsBackASeekThatEscapesBeforeA()
    {
        var loop = new AbLoop();
        loop.SetRange(S(20), S(25));

        Assert.Equal(S(20), loop.WrapTarget(S(2)));
        Assert.Null(loop.WrapTarget(S(19.5)));
    }

    [Fact]
    public void AbLoop_RejectsBNotAfterAAndKeepsState()
    {
        var loop = new AbLoop();
        loop.SetA(S(5));
        Assert.False(loop.SetB(S(5.1)));
        Assert.False(loop.SetB(S(3)));
        Assert.Null(loop.B);

        loop.SetB(S(8));
        Assert.False(loop.SetB(S(5.2)));
        Assert.Equal(S(8), loop.B);
    }

    [Fact]
    public void AbLoop_MovingAPastBDropsB_AndClearResets()
    {
        var loop = new AbLoop();
        loop.SetRange(S(5), S(9));
        loop.SetA(S(10));
        Assert.Null(loop.B);
        Assert.False(loop.IsActive);

        loop.SetRange(S(1), S(4));
        loop.Clear();
        Assert.Null(loop.A);
        Assert.Null(loop.B);
    }

    // --- Shadowing ---

    [Fact]
    public void Shadowing_ReportsTheCueWhoseEndWasCrossed()
    {
        var track = Track();
        Assert.Equal(0, ShadowingPlanner.CueEndedBetween(track, S(2.9), S(3.1)));
        Assert.Equal(0, ShadowingPlanner.CueEndedBetween(track, S(2.9), S(3)));
        Assert.Null(ShadowingPlanner.CueEndedBetween(track, S(1.5), S(2.5)));
    }

    [Fact]
    public void Shadowing_IgnoresSeeksBackwardsAndGaps()
    {
        var track = Track();
        Assert.Null(ShadowingPlanner.CueEndedBetween(track, S(5), S(2)));
        Assert.Null(ShadowingPlanner.CueEndedBetween(track, S(3.2), S(3.8)));
        Assert.Null(ShadowingPlanner.CueEndedBetween(SubtitleTrack.Empty, S(0), S(10)));
    }

    [Fact]
    public void Shadowing_RespectsTheSubtitleOffset()
    {
        var track = Track(S(2));
        Assert.Null(ShadowingPlanner.CueEndedBetween(track, S(2.9), S(3.1)));
        Assert.Equal(0, ShadowingPlanner.CueEndedBetween(track, S(4.9), S(5.1)));
        Assert.Equal(S(3), ShadowingPlanner.ReplayPosition(track, 0));
    }

}
