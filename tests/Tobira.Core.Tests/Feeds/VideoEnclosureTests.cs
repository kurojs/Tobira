using Tobira.Core.Feeds;

namespace Tobira.Core.Tests.Feeds;

public class VideoEnclosureTests
{
    private static string? Video(string alternates) => FeedParser.Parse(
        $"""
        <rss version="2.0" xmlns:podcast="https://podcastindex.org/namespace/1.0"><channel><title>T</title><item>
        <title>E</title><enclosure url="https://x/a.mp3" type="audio/mpeg"/>{alternates}</item></channel></rss>
        """).Episodes[0].VideoUrl;

    private static string Alternate(string type, string url) =>
        $"""<podcast:alternateEnclosure type="{type}"><podcast:source uri="{url}"/></podcast:alternateEnclosure>""";

    [Fact]
    public void HlsIsPreferredWhenThereIsAlsoAVideoFile() => Assert.Equal(
        "https://x/v.m3u8",
        Video(Alternate("application/vnd.apple.mpegurl", "https://x/v.m3u8") + Alternate("video/mp4", "https://x/v.mp4")));

    [Fact]
    public void AudioOnlyAlternatesAreIgnored() =>
        Assert.Null(Video(Alternate("application/vnd.apple.mpegurl", "https://x/a.m3u8")));
}
