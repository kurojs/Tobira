using Tobira.Core.Tests.Catalog;
using Tobira.Core.Transcripts;

namespace Tobira.Core.Tests.Transcripts;

public sealed class SubtitleParserTests
{
    [Fact]
    public void Srt_parses_all_cues_with_multiline_text()
    {
        var cues = SubtitleParser.Parse(Fixtures.Load(Fixtures.Subtitles.Srt), SubtitleFormat.Srt);

        Assert.Equal(3, cues.Count);
        Assert.Equal(TimeSpan.FromSeconds(1), cues[0].Start);
        Assert.Equal(TimeSpan.FromSeconds(3.5), cues[0].End);
        Assert.Equal("こんにちは、Tobiraへようこそ。", cues[0].Text);
        Assert.Equal("今日は日本語のポッドキャストで\n勉強しましょう。", cues[1].Text);
        Assert.Equal(
            "今日は日本語のポッドキャストで 勉強しましょう。",
            cues[1].SingleLineText);
    }

    [Fact]
    public void Vtt_skips_header_note_and_cue_settings_strips_tags()
    {
        var cues = SubtitleParser.Parse(Fixtures.Load(Fixtures.Subtitles.Vtt), SubtitleFormat.Vtt);

        Assert.Equal(3, cues.Count);
        Assert.Equal(TimeSpan.FromSeconds(1), cues[0].Start);
        Assert.Equal(TimeSpan.FromSeconds(3.5), cues[0].End);
        Assert.Equal("こんにちは、Tobiraへようこそ。", cues[0].Text);
        Assert.Equal("今日は日本語のポッドキャストで\n勉強しましょう。", cues[1].Text);
        Assert.Equal("まずはニュースからです。", cues[2].Text);
    }

    [Fact]
    public void Lrc_ignores_metadata_supports_multiple_stamps_and_chains_ends()
    {
        var cues = SubtitleParser.Parse(Fixtures.Load(Fixtures.Subtitles.Lrc), SubtitleFormat.Lrc);

        Assert.Equal(4, cues.Count);
        Assert.Equal(TimeSpan.FromSeconds(1), cues[0].Start);
        Assert.Equal(TimeSpan.FromSeconds(4), cues[0].End);
        Assert.Equal(TimeSpan.FromSeconds(4), cues[1].Start);
        Assert.Equal(TimeSpan.FromSeconds(8), cues[1].End);
        Assert.Equal(TimeSpan.FromSeconds(8), cues[2].Start);
        Assert.Equal(TimeSpan.FromSeconds(12.5), cues[2].End);
        Assert.Equal(TimeSpan.FromSeconds(12.5), cues[3].Start);
        Assert.Equal(
            TimeSpan.FromSeconds(12.5) + SubtitleParser.LrcLineDuration,
            cues[3].End);
        Assert.Equal("こんにちは、Tobiraへようこそ。", cues[0].Text);
        Assert.Equal("今日は日本語のポッドキャストで勉強しましょう。", cues[1].Text);
        Assert.Equal("まずはニュースからです。", cues[2].Text);
        Assert.Equal("今日は日本語のポッドキャストで勉強しましょう。", cues[3].Text);
    }

    [Fact]
    public void TranscriptJson_parses_segments_and_drops_broken_ones()
    {
        var cues = TranscriptJsonParser.Parse(Fixtures.Load(Fixtures.Subtitles.TranscriptJson));

        Assert.Equal(3, cues.Count);
        Assert.Equal(TimeSpan.FromSeconds(1), cues[0].Start);
        Assert.Equal(TimeSpan.FromSeconds(7.25), cues[1].End);
        Assert.Equal(TimeSpan.FromSeconds(8), cues[2].Start);
    }

    [Fact]
    public void Garbage_content_yields_empty_track_instead_of_throwing()
    {
        Assert.Empty(SubtitleParser.Parse("this is not a subtitle file", SubtitleFormat.Srt));
        Assert.Empty(SubtitleParser.Parse(string.Empty, SubtitleFormat.Vtt));
        Assert.Empty(SubtitleParser.Parse("{\"segments\": 4}", SubtitleFormat.Lrc));
        Assert.Empty(TranscriptJsonParser.Parse("{\"foo\": []}"));
    }

    [Fact]
    public void Detect_prefers_extension_then_content()
    {
        Assert.Equal(SubtitleFormat.Srt, SubtitleParser.Detect("a.SRT"));
        Assert.Equal(SubtitleFormat.Vtt, SubtitleParser.Detect("a.webvtt"));
        Assert.Equal(SubtitleFormat.Lrc, SubtitleParser.Detect("a.lrc"));
        Assert.Equal(SubtitleFormat.Vtt, SubtitleParser.Detect("renamed.txt", "WEBVTT\n\n00:01.000 --> 00:02.000\nhi"));
        Assert.Equal(SubtitleFormat.Lrc, SubtitleParser.Detect("renamed.txt", "[00:01.00]hi"));
        Assert.Equal(SubtitleFormat.Srt, SubtitleParser.Detect("renamed.txt", "1\n00:00:01,000 --> 00:00:02,000\nhi"));
    }

    [Fact]
    public void Writer_round_trips_through_parser()
    {
        var cues = new[]
        {
            new SubtitleCue
            {
                Start = TimeSpan.FromSeconds(1.5),
                End = TimeSpan.FromSeconds(3),
                Text = "こんにちは",
            },
            new SubtitleCue
            {
                Start = TimeSpan.FromSeconds(3661),
                End = TimeSpan.FromSeconds(3662.25),
                Text = "一時間後",
            },
        };

        var srt = SubtitleWriter.ToSrt(cues);
        var parsed = SubtitleParser.Parse(srt, SubtitleFormat.Srt);

        Assert.Contains("00:00:01,500 --> 00:00:03,000", srt);
        Assert.Contains("01:01:01,000 --> 01:01:02,250", srt);
        Assert.Equal(2, parsed.Count);
        Assert.Equal(cues[0].Start, parsed[0].Start);
        Assert.Equal(cues[1].End, parsed[1].End);
        Assert.Equal("一時間後", parsed[1].Text);
    }
}
