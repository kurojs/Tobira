using Tobira.Core.Library;

namespace Tobira.Core.Tests;

public class OpmlTests
{
    [Fact]
    public void Round_trip_keeps_three_feeds_with_special_characters()
    {
        OpmlFeed[] feeds =
        [
            new("ニュース & 解説", "https://example.com/a.xml"),
            new("Café <Radio>", "https://example.com/b?x=1&y=2"),
            new("Third \"show\"", "http://example.com/c.rss"),
        ];

        Assert.Equal(feeds, Opml.Import(Opml.Export(feeds)));
    }

    [Fact]
    public void Import_reads_folders_and_skips_duplicates_and_other_schemes()
    {
        const string xml = """
            <opml version="1.0"><body><outline text="Folder">
              <outline text="One" xmlUrl="https://example.com/1"/>
              <outline text="Again" xmlUrl="https://example.com/1"/>
              <outline text="Local" xmlUrl="file:///c:/x.xml"/>
              <outline xmlUrl="https://example.com/2"/>
            </outline></body></opml>
            """;

        OpmlFeed[] expected = [new("One", "https://example.com/1"), new("https://example.com/2", "https://example.com/2")];
        Assert.Equal(expected, Opml.Import(xml));
    }

    [Fact]
    public void Broken_or_foreign_documents_throw_a_typed_exception()
    {
        Assert.Throws<OpmlException>(() => Opml.Import("<opml><body>"));
        Assert.Throws<OpmlException>(() => Opml.Import("<rss/>"));
    }
}
