using Tobira.Core.Feeds;

namespace Tobira.Core.Tests;

public class SidePanelSettingsTests
{
    [Fact]
    public void Tab_width_and_open_state_persist_and_width_is_clamped()
    {
        var path = Path.Combine(Path.GetTempPath(), $"panel-{Guid.NewGuid():N}.json");
        try
        {
            Assert.Equal(new SidePanelState(false, 0, SidePanelSettings.DefaultWidth), new SidePanelSettings(path).Load());
            new SidePanelSettings(path).Save(new SidePanelState(true, 2, 5000));
            Assert.Equal(new SidePanelState(true, 2, SidePanelSettings.MaxWidth), new SidePanelSettings(path).Load());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("<p>A &amp; B</p><p>C</p>", "A & B\nC")]
    [InlineData("x<script>bad()</script> <b>y</b>", "x  y")]
    public void Html_becomes_plain_text(string? html, string expected) =>
        Assert.Equal(expected, HtmlText.ToPlain(html));
}
