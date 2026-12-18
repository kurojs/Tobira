using Tobira.Core.Study;

namespace Tobira.Core.Tests;

public class FuriganaTests
{
    private const string O = "\u0001";
    private const string C = "\u0002";

    [Fact]
    public void Parse_SplitsKanjiRunsFromOkurigana()
    {
        var segments = FuriganaConverter.Parse($"感{O}かん{C}じ取{O}と{C}れ");

        Assert.Equal(
            new[] { ("感", "かん"), ("じ", null), ("取", "と"), ("れ", null) },
            segments.Select(s => (s.Text, s.Reading)).ToArray());
    }

    [Fact]
    public void Parse_KeepsLeadingAndTrailingPlainText()
    {
        var segments = FuriganaConverter.Parse($"は、今日{O}きょう{C}です");

        Assert.Equal(
            new[] { ("は、", null), ("今日", "きょう"), ("です", null) },
            segments.Select(s => (s.Text, s.Reading)).ToArray());
    }

    [Fact]
    public void Parse_UnbalancedMarkerDoesNotLoseText()
    {
        var segments = FuriganaConverter.Parse($"日本{O}にほん");
        Assert.Equal("日本にほん", string.Concat(segments.Select(s => s.Text)));
        Assert.DoesNotContain(segments, static s => s.HasReading);
    }

    [Fact]
    public void Parse_PlainTextHasNoReadings()
    {
        var segments = FuriganaConverter.Parse("ひらがなだけ");
        Assert.Single(segments);
        Assert.False(segments[0].HasReading);
    }

    [Theory]
    [InlineData("今日は勉強します。", "今日", "きょう")]
    [InlineData("日本語を話す。", "日本語", "にほんご")]
    [InlineData("毎日電車で学校に行きます。", "学校", "がっこう")]
    public async Task Convert_GivesTheExpectedReadingForRealSentences(string sentence, string kanji, string reading)
    {
        var converter = new FuriganaConverter();

        var segments = await converter.ConvertAsync(sentence);

        // Whatever the tokenizer does, the original text must survive intact.
        Assert.Equal(sentence, string.Concat(segments.Select(s => s.Text)));
        Assert.Contains(segments, s => s.Text == kanji && s.Reading == reading);
    }

    [Fact]
    public async Task Convert_EmptyTextReturnsNoSegments()
    {
        Assert.Empty(await new FuriganaConverter().ConvertAsync(string.Empty));
    }
}
