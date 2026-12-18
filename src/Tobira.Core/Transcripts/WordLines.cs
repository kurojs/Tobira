using System.Text;

namespace Tobira.Core.Transcripts;

public sealed record TimedWord(TimeSpan Start, TimeSpan End, string Text);

/// <summary>Groups word timestamps into readable subtitle lines.</summary>
public static class WordLines
{
    private const double PauseSeconds = 0.9;
    private const double MaxSeconds = 7;

    public static IReadOnlyList<SubtitleCue> Build(IReadOnlyList<TimedWord> words)
    {
        var cues = new List<SubtitleCue>();
        var line = new StringBuilder();
        var start = TimeSpan.Zero;
        var end = TimeSpan.Zero;

        void Flush()
        {
            if (line.Length > 0)
            {
                cues.Add(new SubtitleCue { Start = start, End = end > start ? end : start + TimeSpan.FromSeconds(1), Text = line.ToString() });
                line.Clear();
            }
        }

        foreach (var word in words)
        {
            if (line.Length > 0 && (word.Start - end).TotalSeconds > PauseSeconds)
            {
                Flush();
            }

            // Punctuation can arrive as its own token: keep it with the line it closes.
            if (line.Length == 0)
            {
                start = word.Start;
            }
            else if (!IsWide(line[^1]) && !IsWide(word.Text[0]) && !char.IsPunctuation(word.Text[0]))
            {
                line.Append(' ');
            }

            line.Append(word.Text);
            end = word.End;

            var last = line[^1];
            var limit = IsWide(last) ? 40 : 84;
            var sentence = last is '.' or '?' or '!' or '\u3002' or '\uFF1F' or '\uFF01';
            var clause = last is ',' or '\u3001' or '\uFF0C';
            if (sentence || (clause && line.Length > limit * 0.6) || line.Length >= limit || (end - start).TotalSeconds >= MaxSeconds)
            {
                Flush();
            }
        }

        Flush();
        return cues;
    }

    // Japanese and Chinese are written without spaces between words.
    private static bool IsWide(char c) => c is >= '\u3000' and <= '\u9FFF' or >= '\uF900' and <= '\uFAFF' or >= '\uFF00' and <= '\uFF9F';
}
