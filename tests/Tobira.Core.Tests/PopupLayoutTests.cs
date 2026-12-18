namespace Tobira.Core.Tests;

public class PopupLayoutTests
{
    [Fact]
    public void Hidden_blocks_get_empty_rects_and_lines_take_the_space()
    {
        var blocks = PopupBlocks.Compute(600, 540, "off", "off", "hidden");
        Assert.Equal(default, blocks.Media);
        Assert.Equal(default, blocks.Title);
        Assert.Equal(default, blocks.Controls);
        Assert.True(blocks.Lines.H > 0.5);
        Assert.True(blocks.Lines.Y * 540 >= PopupBlocks.TopStrip);
    }

    [Fact]
    public void Media_left_sits_beside_the_lines_and_media_top_above_them()
    {
        var left = PopupBlocks.Compute(600, 540, "left", "top", "bottom");
        Assert.True(left.Media.X < 0.1);
        Assert.True(left.Lines.X > left.Media.X + left.Media.W - 0.01);
        Assert.True(left.Title.Y < left.Media.Y);

        var right = PopupBlocks.Compute(600, 540, "right", "top", "bottom");
        Assert.True(right.Media.X > 0.5);
        Assert.True(right.Lines.X + right.Lines.W <= right.Media.X + 0.01);

        var top = PopupBlocks.Compute(600, 540, "top", "top", "bottom");
        Assert.True(top.Media.H > 0.2);
        Assert.True(top.Lines.Y >= top.Media.Y + top.Media.H);
    }

    [Fact]
    public void Controls_bottom_and_top_leave_room_and_hover_does_not()
    {
        var bottom = PopupBlocks.Compute(600, 540, "off", "off", "bottom");
        var hover = PopupBlocks.Compute(600, 540, "off", "off", "hover");
        Assert.True(bottom.Controls.Y * 540 > 540 * 0.6);
        Assert.True(hover.Lines.H > bottom.Lines.H);
        Assert.True(bottom.Title == default);

        var top = PopupBlocks.Compute(600, 540, "off", "off", "top");
        Assert.True(top.Controls.Y * 540 < 120);
        Assert.True(top.Lines.Y > top.Controls.Y);
    }

    [Fact]
    public void Title_can_sit_below_or_beside_the_artwork()
    {
        var below = PopupBlocks.Compute(600, 540, "top", "bottom", "hover");
        Assert.True(below.Title.Y >= below.Media.Y + below.Media.H - 0.01);
        Assert.True(below.Lines.Y >= below.Title.Y + below.Title.H - 0.01);

        var beside = PopupBlocks.Compute(600, 540, "left", "side", "hover");
        Assert.True(beside.Media.X + beside.Media.W <= beside.Title.X + 0.01);
        Assert.True(beside.Title.X >= beside.Lines.X - 0.01);
        Assert.True(beside.Title.Y + beside.Title.H <= beside.Lines.Y + 0.01);

        var besideTop = PopupBlocks.Compute(600, 540, "top", "side", "hover");
        Assert.True(besideTop.Title.X >= besideTop.Media.X + besideTop.Media.W - 0.01);
        Assert.True(besideTop.Lines.Y >= Math.Max(besideTop.Media.Y + besideTop.Media.H, besideTop.Title.Y + besideTop.Title.H) - 0.01);
    }

    [Fact]
    public void Title_height_follows_the_title_font_size()
    {
        var normal = PopupBlocks.Compute(600, 540, "off", "top", "bottom", 17);
        var large = PopupBlocks.Compute(600, 540, "off", "top", "bottom", 34);
        Assert.True(large.Title.H > normal.Title.H * 1.5);
        Assert.True(large.Lines.Y > normal.Lines.Y);
    }

    [Fact]
    public void Visualizer_zone_is_an_edge_band_or_a_half_and_unknown_zones_fall_back_to_bottom()
    {
        // Zones removed from Settings ("media", "controls") may still be stored; they read as the bottom band.
        foreach (var stale in new[] { "bottom", "media", "controls", "bogus" })
        {
            var bottom = PopupBlocks.ComputeViz(540, stale);
            Assert.Equal(1.0, bottom.W);
            Assert.Equal(1.0, bottom.Y + bottom.H, 3);
            Assert.True(bottom.H > 0.2);
        }

        var top = PopupBlocks.ComputeViz(540, "top");
        Assert.Equal(0.0, top.Y);
        Assert.Equal(1.0, top.W);

        var left = PopupBlocks.ComputeViz(540, "left");
        Assert.Equal(0.0, left.X);
        Assert.Equal(0.5, left.W);
        Assert.Equal(0.5, PopupBlocks.ComputeViz(540, "right").X);
    }

    [Fact]
    public void Visualizer_rotation_options_start_with_up_and_unknown_values_fall_back()
    {
        Assert.Equal("up", PopupArrangement.VizRotations[0]);
        Assert.Equal("left", PopupArrangement.Pick("left", PopupArrangement.VizRotations, "up"));
        Assert.Equal("up", PopupArrangement.Pick("sideways", PopupArrangement.VizRotations, "up"));
    }

    [Fact]
    public void Pick_keeps_known_values_and_falls_back_otherwise()
    {
        Assert.Equal("left", PopupArrangement.Pick("left", PopupArrangement.MediaOptions, "off"));
        Assert.Equal("off", PopupArrangement.Pick("bogus", PopupArrangement.MediaOptions, "off"));
        Assert.Equal("bottom", PopupArrangement.Pick(null, PopupArrangement.ControlsOptions, "bottom"));
    }

    [Theory]
    [InlineData("top")]
    [InlineData("left")]
    [InlineData("right")]
    public void Without_transcript_the_artwork_takes_the_free_space(string media)
    {
        var blocks = PopupBlocks.Compute(600, 540, media, "top", "bottom", 17, showLines: false);
        Assert.Equal(default, blocks.Lines);
        Assert.True(blocks.Media.W >= 0.9);
        Assert.True(blocks.Media.H > 0.4);
    }

    [Fact]
    public void Without_transcript_and_artwork_only_title_and_controls_remain()
    {
        var blocks = PopupBlocks.Compute(600, 540, "off", "top", "bottom", 17, showLines: false);
        Assert.Equal(default, blocks.Lines);
        Assert.Equal(default, blocks.Media);
    }
    [Fact]
    public void Compact_card_has_square_artwork_and_a_full_width_progress_bar()
    {
        var b = PopupBlocks.Compact(460, 150);
        Assert.Equal(b.Media.W * 460, b.Media.H * 150, 1);
        Assert.Equal(default, b.Lines);
        Assert.True(b.Seek.W > 0.9);
        Assert.True(b.Seek.Y > b.Controls.Y);
        Assert.True(b.Controls.X > b.Media.X + b.Media.W);
        Assert.True(b.Title.Y < b.Controls.Y);
    }}
