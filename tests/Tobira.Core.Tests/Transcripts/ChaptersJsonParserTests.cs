using Tobira.Core.Transcripts;

namespace Tobira.Core.Tests.Transcripts;

public sealed class ChaptersJsonParserTests
{
    private const string Sample = """
        {
          "version": "1.2.0",
          "chapters": [
            { "startTime": 300, "title": "後半", "img": "https://example.com/2.jpg" },
            { "startTime": 0, "title": "導入", "img": "https://example.com/1.jpg" },
            { "startTime": "120.5", "endTime": "180", "title": "本題", "url": "https://example.com/topic" },
            { "startTime": 200 },
            { "startTime": -5, "title": "負の時間" },
            { "startTime": 400, "title": "壊れた終わり", "endTime": 100 }
          ]
        }
        """;

    [Fact]
    public void Parses_chapters_sorted_and_drops_invalid_entries()
    {
        var chapters = ChaptersJsonParser.Parse(Sample);

        Assert.Equal(4, chapters.Count);
        Assert.Equal(TimeSpan.Zero, chapters[0].Start);
        Assert.Equal("導入", chapters[0].Title);
        Assert.Equal("https://example.com/1.jpg", chapters[0].ImageUrl);
        Assert.Equal(TimeSpan.FromSeconds(120.5), chapters[1].Start);
        Assert.Equal(TimeSpan.FromSeconds(180), chapters[1].End);
        Assert.Equal("https://example.com/topic", chapters[1].Url);
        Assert.Equal("後半", chapters[2].Title);
        Assert.Equal("壊れた終わり", chapters[3].Title);
        Assert.Null(chapters[3].End);
    }

    [Fact]
    public void Ignores_documents_without_a_chapters_array()
    {
        Assert.Empty(ChaptersJsonParser.Parse("{}"));
        Assert.Empty(ChaptersJsonParser.Parse("{\"chapters\": 5}"));
        Assert.Empty(ChaptersJsonParser.Parse("   "));
    }

    [Fact]
    public void Throws_on_invalid_json_because_callers_catch_it_at_the_fetch_boundary()
    {
        Assert.ThrowsAny<System.Text.Json.JsonException>(() => ChaptersJsonParser.Parse("not json"));
    }
}
