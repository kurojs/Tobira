using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Tobira.Core.Transcripts;

/// <summary>
/// Reads SRT, WebVTT and LRC subtitle files. Parsing is deliberately tolerant:
/// a malformed block is skipped instead of aborting the whole file, because
/// hand-edited subtitles are common and a broken cue must not hide the rest.
/// </summary>
public static partial class SubtitleParser
{
    /// <summary>LRC carries no end time, so each line lasts this long unless the next line starts sooner.</summary>
    public static readonly TimeSpan LrcLineDuration = TimeSpan.FromSeconds(4);

    public static IReadOnlyList<SubtitleCue> Parse(string content, SubtitleFormat format)
    {
        ArgumentNullException.ThrowIfNull(content);

        return format switch
        {
            SubtitleFormat.Srt => ParseTimedBlocks(content, millisecondsSeparator: ','),
            SubtitleFormat.Vtt => ParseTimedBlocks(content, millisecondsSeparator: '.'),
            SubtitleFormat.Lrc => ParseLrc(content),
            _ => Array.Empty<SubtitleCue>(),
        };
    }

    /// <summary>
    /// Detects the format from the file name extension first and from the
    /// content second, so a renamed file still opens.
    /// </summary>
    public static SubtitleFormat Detect(string? fileName, string? content = null)
    {
        var extension = Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();
        switch (extension)
        {
            case ".srt":
                return SubtitleFormat.Srt;
            case ".vtt":
            case ".webvtt":
                return SubtitleFormat.Vtt;
            case ".lrc":
                return SubtitleFormat.Lrc;
        }

        if (string.IsNullOrWhiteSpace(content))
        {
            return SubtitleFormat.Unknown;
        }

        var trimmed = content.TrimStart('\uFEFF', ' ', '\r', '\n', '\t');
        if (trimmed.StartsWith("WEBVTT", StringComparison.OrdinalIgnoreCase))
        {
            return SubtitleFormat.Vtt;
        }

        return LrcTimestamp().IsMatch(trimmed) && !trimmed.Contains("-->", StringComparison.Ordinal)
            ? SubtitleFormat.Lrc
            : SubtitleFormat.Srt;
    }

    private static IReadOnlyList<SubtitleCue> ParseTimedBlocks(string content, char millisecondsSeparator)
    {
        var cues = new List<SubtitleCue>();

        foreach (var block in SplitBlocks(content))
        {
            var lines = block;
            var timingIndex = Array.FindIndex(lines, line => line.Contains("-->", StringComparison.Ordinal));
            if (timingIndex < 0)
            {
                // WEBVTT header, NOTE, STYLE and REGION blocks land here.
                continue;
            }

            var arrow = lines[timingIndex].IndexOf("-->", StringComparison.Ordinal);
            var startText = lines[timingIndex][..arrow].Trim();
            var endText = lines[timingIndex][(arrow + 3)..].Trim();

            // WebVTT allows cue settings after the end timestamp.
            var endToken = endText.Split(' ', '\t', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (endToken is null)
            {
                continue;
            }

            var start = ParseTimestamp(startText, millisecondsSeparator);
            var end = ParseTimestamp(endToken, millisecondsSeparator);
            if (start is null || end is null || end <= start)
            {
                continue;
            }

            var text = string.Join('\n', lines.Skip(timingIndex + 1));
            text = MarkupTag().Replace(text, string.Empty).Trim();
            if (text.Length == 0)
            {
                continue;
            }

            cues.Add(new SubtitleCue { Start = start.Value, End = end.Value, Text = text });
        }

        cues.Sort(static (left, right) => left.Start.CompareTo(right.Start));
        return cues;
    }

    private static IReadOnlyList<SubtitleCue> ParseLrc(string content)
    {
        var starts = new List<(TimeSpan Start, string Text)>();

        foreach (var rawLine in content.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var matches = LrcTimestamp().Matches(rawLine);
            if (matches.Count == 0)
            {
                // Metadata tags such as [ar:...], [ti:...] and [offset:...] are ignored.
                continue;
            }

            var text = LrcTimestamp().Replace(rawLine, string.Empty).Trim();
            if (text.Length == 0)
            {
                continue;
            }

            foreach (Match match in matches)
            {
                var minutes = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
                var seconds = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
                var fraction = match.Groups[3].Value;

                if (seconds >= 60)
                {
                    continue;
                }

                var start = TimeSpan.FromMinutes(minutes) + TimeSpan.FromSeconds(seconds);
                if (fraction.Length > 0)
                {
                    // One or two digits mean hundredths, three mean milliseconds.
                    var milliseconds = fraction.Length switch
                    {
                        1 => int.Parse(fraction, CultureInfo.InvariantCulture) * 100,
                        2 => int.Parse(fraction, CultureInfo.InvariantCulture) * 10,
                        _ => int.Parse(fraction[..3], CultureInfo.InvariantCulture),
                    };
                    start += TimeSpan.FromMilliseconds(milliseconds);
                }

                starts.Add((start, text));
            }
        }

        starts.Sort(static (left, right) => left.Start.CompareTo(right.Start));

        var cues = new List<SubtitleCue>(starts.Count);
        for (var i = 0; i < starts.Count; i++)
        {
            var (start, text) = starts[i];
            var end = i + 1 < starts.Count ? starts[i + 1].Start : start + LrcLineDuration;
            if (end <= start)
            {
                end = start + LrcLineDuration;
            }

            cues.Add(new SubtitleCue { Start = start, End = end, Text = text });
        }

        return cues;
    }

    /// <summary>
    /// Accepts <c>hh:mm:ss,fff</c>, <c>mm:ss,fff</c> and the WebVTT dot variant.
    /// </summary>
    internal static TimeSpan? ParseTimestamp(string value, char millisecondsSeparator = ',')
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var parts = value.Trim().Split(':');
        if (parts.Length is not (2 or 3))
        {
            return null;
        }

        var hours = 0;
        var index = 0;
        if (parts.Length == 3)
        {
            if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out hours))
            {
                return null;
            }

            index = 1;
        }

        if (!int.TryParse(parts[index], NumberStyles.Integer, CultureInfo.InvariantCulture, out var minutes))
        {
            return null;
        }

        var secondsPart = parts[index + 1];
        var separatorIndex = secondsPart.IndexOfAny([millisecondsSeparator, '.', ',']);
        var secondsText = separatorIndex < 0 ? secondsPart : secondsPart[..separatorIndex];
        var fractionText = separatorIndex < 0 ? string.Empty : secondsPart[(separatorIndex + 1)..];

        if (!int.TryParse(secondsText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds)
            || seconds >= 60
            || minutes >= 60)
        {
            return null;
        }

        if (fractionText.Length > 3)
        {
            fractionText = fractionText[..3];
        }

        var milliseconds = fractionText.Length == 0
            ? 0
            : int.Parse(fractionText.PadRight(3, '0'), CultureInfo.InvariantCulture);

        return TimeSpan.FromHours(hours)
            + TimeSpan.FromMinutes(minutes)
            + TimeSpan.FromSeconds(seconds)
            + TimeSpan.FromMilliseconds(milliseconds);
    }

    private static IEnumerable<string[]> SplitBlocks(string content)
    {
        var normalized = content.Replace("\r\n", "\n").Replace('\r', '\n');
        var blocks = new List<string[]>();
        var current = new List<string>();

        foreach (var line in normalized.Split('\n'))
        {
            if (line.Trim().Length == 0)
            {
                if (current.Count > 0)
                {
                    blocks.Add(current.ToArray());
                    current.Clear();
                }

                continue;
            }

            current.Add(line);
        }

        if (current.Count > 0)
        {
            blocks.Add(current.ToArray());
        }

        return blocks;
    }

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex MarkupTag();

    [GeneratedRegex(@"\[(\d{1,3}):(\d{2})(?:[.:](\d{1,3}))?\]")]
    private static partial Regex LrcTimestamp();
}

/// <summary>Writes cues back to SRT, used for Whisper output and subtitle export.</summary>
public static class SubtitleWriter
{
    public static string ToSrt(IEnumerable<SubtitleCue> cues)
    {
        ArgumentNullException.ThrowIfNull(cues);

        var builder = new StringBuilder();
        var index = 1;

        foreach (var cue in cues)
        {
            builder.Append(index++).Append('\n');
            builder.Append(Format(cue.Start)).Append(" --> ").Append(Format(cue.End)).Append('\n');
            builder.Append(cue.Text).Append("\n\n");
        }

        return builder.ToString();
    }

    private static string Format(TimeSpan value) => string.Format(
        CultureInfo.InvariantCulture,
        "{0:00}:{1:00}:{2:00},{3:000}",
        (int)value.TotalHours,
        value.Minutes,
        value.Seconds,
        value.Milliseconds);
}
