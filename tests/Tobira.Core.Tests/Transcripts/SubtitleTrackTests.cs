using Tobira.Core.Transcripts;

namespace Tobira.Core.Tests.Transcripts;

public sealed class SubtitleTrackTests
{
    private static SubtitleTrack Track() => new(new[]
    {
        new SubtitleCue { Start = TimeSpan.FromSeconds(1), End = TimeSpan.FromSeconds(3), Text = "一" },
        new SubtitleCue { Start = TimeSpan.FromSeconds(5), End = TimeSpan.FromSeconds(7), Text = "二" },
        new SubtitleCue { Start = TimeSpan.FromSeconds(9), End = TimeSpan.FromSeconds(12), Text = "三" },
    });

    [Theory]
    [InlineData(0, -1)]
    [InlineData(0.999, -1)]
    [InlineData(1, 0)]
    [InlineData(2.5, 0)]
    [InlineData(3, -1)]
    [InlineData(4, -1)]
    [InlineData(5, 1)]
    [InlineData(7, -1)]
    [InlineData(9, 2)]
    [InlineData(11.999, 2)]
    [InlineData(12, -1)]
    [InlineData(99, -1)]
    public void IndexAt_uses_half_open_boundaries(double seconds, int expected)
    {
        Assert.Equal(expected, Track().IndexAt(TimeSpan.FromSeconds(seconds)));
    }

    [Fact]
    public void LastStartedIndexAt_keeps_previous_cue_visible_in_gaps()
    {
        var track = Track();

        Assert.Equal(-1, track.LastStartedIndexAt(TimeSpan.FromSeconds(0.5)));
        Assert.Equal(0, track.LastStartedIndexAt(TimeSpan.FromSeconds(1)));
        Assert.Equal(0, track.LastStartedIndexAt(TimeSpan.FromSeconds(4)));
        Assert.Equal(1, track.LastStartedIndexAt(TimeSpan.FromSeconds(8)));
        Assert.Equal(2, track.LastStartedIndexAt(TimeSpan.FromSeconds(50)));
    }

    [Fact]
    public void Positive_offset_delays_lines_and_negative_advances_them()
    {
        var delayed = Track().WithOffset(TimeSpan.FromSeconds(2));
        Assert.Equal(-1, delayed.IndexAt(TimeSpan.FromSeconds(2.5)));
        Assert.Equal(0, delayed.IndexAt(TimeSpan.FromSeconds(3)));

        var early = Track().WithOffset(TimeSpan.FromSeconds(-1));
        Assert.Equal(0, early.IndexAt(TimeSpan.FromSeconds(0.5)));
        Assert.Equal(-1, early.IndexAt(TimeSpan.FromSeconds(2.5)));
    }

    [Fact]
    public void Cues_are_sorted_and_invalid_cues_dropped()
    {
        var track = new SubtitleTrack(new[]
        {
            new SubtitleCue { Start = TimeSpan.FromSeconds(5), End = TimeSpan.FromSeconds(7), Text = "二" },
            new SubtitleCue { Start = TimeSpan.FromSeconds(1), End = TimeSpan.FromSeconds(0.5), Text = "終わりが先" },
            new SubtitleCue { Start = TimeSpan.FromSeconds(1), End = TimeSpan.FromSeconds(3), Text = "" },
            new SubtitleCue { Start = TimeSpan.FromSeconds(2), End = TimeSpan.FromSeconds(4), Text = "一" },
        });

        Assert.Equal(2, track.Cues.Count);
        Assert.Equal("一", track.Cues[0].Text);
        Assert.Equal("二", track.Cues[1].Text);
    }

    [Fact]
    public void Empty_track_never_has_an_active_line()
    {
        Assert.True(SubtitleTrack.Empty.IsEmpty);
        Assert.Equal(-1, SubtitleTrack.Empty.IndexAt(TimeSpan.FromSeconds(5)));
        Assert.Equal(-1, SubtitleTrack.Empty.LastStartedIndexAt(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void Overlapping_cues_prefer_the_latest_start()
    {
        var track = new SubtitleTrack(new[]
        {
            new SubtitleCue { Start = TimeSpan.FromSeconds(1), End = TimeSpan.FromSeconds(10), Text = "largo" },
            new SubtitleCue { Start = TimeSpan.FromSeconds(4), End = TimeSpan.FromSeconds(5), Text = "corto" },
        });

        Assert.Equal(1, track.IndexAt(TimeSpan.FromSeconds(4.5)));
        Assert.Equal(0, track.IndexAt(TimeSpan.FromSeconds(6)));
    }
}
