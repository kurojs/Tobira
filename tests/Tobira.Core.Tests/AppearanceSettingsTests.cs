using Tobira.Core.Catalog;

namespace Tobira.Core.Tests;

public class AppearanceSettingsTests
{
    [Theory]
    [InlineData("https://is1-ssl.mzstatic.com/image/a/100x100bb.png", "https://is1-ssl.mzstatic.com/image/a/600x600bb.png")]
    [InlineData("https://is1-ssl.mzstatic.com/image/a/600x600bb.jpg", "https://is1-ssl.mzstatic.com/image/a/600x600bb.jpg")]
    [InlineData("https://example.com/100x100.jpg", "https://example.com/100x100.jpg")]
    public void Artwork_urls_are_upgraded_only_on_apple_hosts(string url, string expected) =>
        Assert.Equal(expected, ArtworkUrls.HighRes(url));
}
