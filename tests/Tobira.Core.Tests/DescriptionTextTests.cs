using Tobira.Core.Feeds;

namespace Tobira.Core.Tests;

public class DescriptionTextTests
{
    [Fact]
    public void FindsLinkGluedToJapaneseAndTimestamp()
    {
        var parts = DescriptionText.Split("01:02:03 see https://example.com/a.\u3067\u3059");

        Assert.Equal(new TimeSpan(1, 2, 3), parts[0].Time);
        Assert.Equal("https://example.com/a", parts[2].Link!.OriginalString);
        Assert.Equal(".\u3067\u3059", parts[3].Text);
    }
}