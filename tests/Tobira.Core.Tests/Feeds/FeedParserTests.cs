using System.Xml;
using Tobira.Core.Feeds;
using Tobira.Core.Tests.Catalog;

namespace Tobira.Core.Tests.Feeds;

public class FeedParserTests
{
    private const string NhkRadioNews = "feeds/nhk-radio-news.xml";

    private const string Kikuhanasu = "feeds/kikuhanasu.xml";

    private const string JlptAnchor = "feeds/jlpt-n1-anchor.xml";

    private const string Podcasting2 = "feeds/podcasting2-sample.xml";

    [Fact]
    public void Parse_NhkRadioNews_ReadsChannelAndEpisodes()
    {
        var feed = FeedParser.Parse(Fixtures.Load(NhkRadioNews));

        Assert.Contains("NHK", feed.Title, StringComparison.Ordinal);
        Assert.True(feed.Episodes.Count > 50, $"expected many episodes, got {feed.Episodes.Count}");
        Assert.All(feed.Episodes, episode =>
        {
            Assert.False(string.IsNullOrWhiteSpace(episode.EpisodeId));
            Assert.False(string.IsNullOrWhiteSpace(episode.Title));
        });
        Assert.Contains(feed.Episodes, episode => episode.AudioUrl is not null);
        Assert.Contains(feed.Episodes, episode => episode.Duration is not null);
        Assert.Contains(feed.Episodes, episode => episode.PublishedAt is not null);
        Assert.False(string.IsNullOrWhiteSpace(feed.Language));
    }

    [Fact]
    public void Parse_JlptAnchor_ReadsSeasonsNumbersAndHtmlDescription()
    {
        var feed = FeedParser.Parse(Fixtures.Load(JlptAnchor));

        Assert.NotEmpty(feed.Episodes);
        Assert.Contains(feed.Episodes, episode => episode.SeasonNumber is not null);
        Assert.Contains(feed.Episodes, episode => episode.EpisodeNumber is not null);
        Assert.Contains(feed.Episodes, episode => !string.IsNullOrWhiteSpace(episode.DescriptionHtml));
        Assert.Contains(feed.Episodes, episode => episode.AudioType is not null);
        Assert.Contains(feed.Episodes, episode => episode.Duration is not null);
        Assert.All(feed.Episodes, episode => Assert.False(string.IsNullOrWhiteSpace(episode.ImageUrl)));
    }

    [Fact]
    public void Parse_Kikuhanasu_ReadsAllGuids()
    {
        var feed = FeedParser.Parse(Fixtures.Load(Kikuhanasu));

        Assert.True(feed.Episodes.Count > 50);
        Assert.All(feed.Episodes, episode => Assert.False(string.IsNullOrWhiteSpace(episode.EpisodeId)));
        Assert.All(feed.Episodes, episode => Assert.True(episode.AudioUrl is not null || episode.Title.Length > 0));
    }

    [Fact]
    public void Parse_Podcasting2_ReadsChaptersTranscriptsAndFormatting()
    {
        var feed = FeedParser.Parse(Fixtures.Load(Podcasting2));

        Assert.Equal("Tobira Podcasting 2.0 Sample", feed.Title);
        Assert.Equal("Tobira Test", feed.Author);
        Assert.Equal("ja", feed.Language);
        Assert.Equal("https://example.com/cover-1400.jpg", feed.ImageUrl);
        Assert.Equal(3, feed.Episodes.Count);

        var first = feed.Episodes[0];
        Assert.Equal("tobira-ep-001", first.EpisodeId);
        Assert.Equal(TimeSpan.FromSeconds((31 * 60) + 7), first.Duration);
        Assert.Equal(1, first.SeasonNumber);
        Assert.Equal(1, first.EpisodeNumber);
        Assert.Equal("full", first.EpisodeType);
        Assert.Equal("https://example.com/chapters/001.json", first.ChaptersUrl);
        Assert.Equal(2, first.Transcripts.Count);
        Assert.Contains(first.Transcripts, t => t.ContentType == "text/vtt" && t.Language == "ja");
        Assert.Equal(12345678L, first.AudioLength);
        Assert.Equal("audio/mpeg", first.AudioType);
        Assert.Contains("最初のエピソード", first.DescriptionHtml!, StringComparison.Ordinal);

        var second = feed.Episodes[1];
        Assert.True(second.Explicit);
        Assert.Equal(TimeSpan.FromSeconds(1800), second.Duration);
        Assert.Contains("語彙の話", second.DescriptionHtml!, StringComparison.Ordinal);

        var trailer = feed.Episodes[2];
        Assert.Equal("trailer", trailer.EpisodeType);
        Assert.Null(trailer.Duration);
        Assert.Null(trailer.AudioUrl);
    }

    [Fact]
    public void Parse_MalformedXml_ThrowsTypedFeedException()
    {
        var exception = Assert.Throws<FeedException>(() => FeedParser.Parse("<rss><channel><title>oops</channel>"));

        Assert.IsType<XmlException>(exception.InnerException);
    }

    [Fact]
    public void Parse_EmptyPayload_ThrowsTypedFeedException()
    {
        Assert.Throws<FeedException>(() => FeedParser.Parse("   "));
    }

    [Fact]
    public void Parse_ValidXmlWithoutChannel_ThrowsTypedFeedException()
    {
        Assert.Throws<FeedException>(() => FeedParser.Parse("<html><body>moved</body></html>"));
    }

    [Theory]
    [InlineData("00:19:30", 1170)]
    [InlineData("08:34", 514)]
    [InlineData("31:07", 1867)]
    [InlineData("1800", 1800)]
    [InlineData("1:02:03", 3723)]
    public void ParseDuration_ValidShapes_ReturnsTimeSpan(string raw, int totalSeconds)
    {
        Assert.Equal(TimeSpan.FromSeconds(totalSeconds), FeedParser.ParseDuration(raw));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("bad-duration")]
    [InlineData("1:2:3:4")]
    [InlineData("-30")]
    [InlineData("0:00")]
    public void ParseDuration_InvalidShapes_ReturnsNull(string? raw)
    {
        Assert.Null(FeedParser.ParseDuration(raw));
    }

    [Fact]
    public void Parse_InvalidPubDate_DoesNotThrow()
    {
        const string xml = """
            <?xml version="1.0"?>
            <rss version="2.0"><channel><title>T</title>
              <item><title>E</title><enclosure url="https://example.com/a.mp3" />
                <pubDate>not a date</pubDate></item>
            </channel></rss>
            """;

        var feed = FeedParser.Parse(xml);

        var episode = Assert.Single(feed.Episodes);
        Assert.Null(episode.PublishedAt);
        Assert.Equal("https://example.com/a.mp3", episode.EpisodeId);
    }

    [Fact]
    public void Parse_DoctypeWithoutEntities_IsAccepted()
    {
        const string xml = """
            <?xml version="1.0"?>
            <!DOCTYPE rss>
            <rss version="2.0"><channel><title>T</title>
              <item><title>E</title><enclosure url="https://example.com/a.mp3" /></item>
            </channel></rss>
            """;

        var feed = FeedParser.Parse(xml);

        Assert.Single(feed.Episodes);
    }

    [Fact]
    public void Titles_with_html_entities_are_decoded()
    {
        var doc = Tobira.Core.Feeds.FeedParser.Parse(
            "<rss><channel><title>Bee&amp;#039;s Tea</title><item><title><![CDATA[i&#039;m 21]]></title><guid>1</guid></item></channel></rss>");

        Assert.Equal("Bee's Tea", doc.Title);
        Assert.Equal("i'm 21", Assert.Single(doc.Episodes).Title);
    }
}
