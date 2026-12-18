using Tobira.Core.Transcripts;

namespace Tobira.Core.Tests;

public class AdFilterTests
{
    private static readonly SubtitleCue[] Cues = Enumerable.Range(1, 6)
        .Select(i => new SubtitleCue { Start = TimeSpan.FromSeconds(i), End = TimeSpan.FromSeconds(i + 1), Text = $"{i}" })
        .ToArray();

    [Fact]
    public void DropsTheGivenLines() =>
        Assert.Equal(["1", "4", "5", "6"], CloudTranscriber.DropLines(Cues, [(2, 3)]).Select(c => c.Text));

    [Fact]
    public void IgnoresAnAnswerThatRemovesMostLines() =>
        Assert.Equal(6, CloudTranscriber.DropLines(Cues, [(1, 5)]).Count);
}