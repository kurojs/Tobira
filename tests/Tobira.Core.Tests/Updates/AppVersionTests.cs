using Tobira.Core.Updates;

namespace Tobira.Core.Tests.Updates;

public class AppVersionTests
{
    [Theory]
    [InlineData("0.1.0", 0, 1, 0, "")]
    [InlineData("v0.1.0", 0, 1, 0, "")]
    [InlineData("V2.10.3", 2, 10, 3, "")]
    [InlineData("1.2", 1, 2, 0, "")]
    [InlineData("0.1.0.0", 0, 1, 0, "")]
    [InlineData("0.2.0-beta.2", 0, 2, 0, "beta.2")]
    [InlineData("1.0.0+build.5", 1, 0, 0, "")]
    [InlineData("  v1.0.0  ", 1, 0, 0, "")]
    public void Parses_release_tags(string text, int major, int minor, int patch, string pre)
    {
        Assert.True(AppVersion.TryParse(text, out var version));
        Assert.Equal(new AppVersion(major, minor, patch, pre), version);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("latest")]
    [InlineData("1")]
    [InlineData("1.x.0")]
    [InlineData("1.0.0-")]
    [InlineData("-1.0.0")]
    [InlineData("1.0.0.0.0")]
    [InlineData("1..0")]
    public void Rejects_text_that_is_not_a_version(string text)
    {
        Assert.False(AppVersion.TryParse(text, out _));
        Assert.Throws<FormatException>(() => AppVersion.Parse(text));
    }

    [Fact]
    public void Null_is_not_a_version() => Assert.False(AppVersion.TryParse(null, out _));

    [Fact]
    public void Orders_by_major_minor_then_patch()
    {
        var ordered = new[] { "0.1.0", "0.1.1", "0.2.0", "0.10.0", "1.0.0", "1.0.1" }.Select(AppVersion.Parse).ToArray();
        for (var i = 1; i < ordered.Length; i++)
        {
            Assert.True(ordered[i - 1] < ordered[i], $"{ordered[i - 1]} should be older than {ordered[i]}");
            Assert.True(ordered[i] > ordered[i - 1]);
        }
    }

    [Fact]
    public void A_pre_release_is_older_than_its_release()
    {
        Assert.True(AppVersion.Parse("0.2.0-beta.1") < AppVersion.Parse("0.2.0"));
        Assert.True(AppVersion.Parse("0.2.0") > AppVersion.Parse("0.2.0-rc.9"));
        Assert.True(AppVersion.Parse("0.2.0-beta.1") > AppVersion.Parse("0.1.9"));
    }

    [Fact]
    public void Pre_release_numbers_compare_as_numbers_not_text()
    {
        Assert.True(AppVersion.Parse("1.0.0-beta.2") < AppVersion.Parse("1.0.0-beta.10"));
        Assert.True(AppVersion.Parse("1.0.0-alpha") < AppVersion.Parse("1.0.0-beta"));
        Assert.True(AppVersion.Parse("1.0.0-beta") < AppVersion.Parse("1.0.0-beta.1"));
    }

    [Fact]
    public void The_v_prefix_and_build_metadata_do_not_change_the_value()
    {
        Assert.Equal(AppVersion.Parse("v1.2.3"), AppVersion.Parse("1.2.3+abc"));
        Assert.Equal(0, AppVersion.Parse("1.2.3").CompareTo(AppVersion.Parse("v1.2.3")));
    }

    [Fact]
    public void Prints_without_the_prefix()
    {
        Assert.Equal("0.1.0", AppVersion.Parse("v0.1.0.0").ToString());
        Assert.Equal("0.2.0-beta.1", AppVersion.Parse("0.2.0-beta.1").ToString());
    }
}
