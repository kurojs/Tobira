using System.Globalization;
using System.Text.Json;

namespace Tobira.Core.Transcripts;

/// <summary>
/// Reads the Podcasting 2.0 transcript JSON ("version", "segments"). Publishers
/// disagree on field names, so both the current <c>startTime/endTime/body</c>
/// shape and the older <c>start/end/text</c> shape are accepted.
/// </summary>
public static class TranscriptJsonParser
{
    public static IReadOnlyList<SubtitleCue> Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        if (string.IsNullOrWhiteSpace(json))
        {
            return Array.Empty<SubtitleCue>();
        }

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("segments", out var segments)
            || segments.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<SubtitleCue>();
        }

        var cues = new List<SubtitleCue>();

        foreach (var segment in segments.EnumerateArray())
        {
            if (segment.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var start = ReadSeconds(segment, "startTime", "start");
            var end = ReadSeconds(segment, "endTime", "end");
            var text = ReadText(segment, "body", "text", "content");

            if (start is null || end is null || text is null || end <= start)
            {
                continue;
            }

            cues.Add(new SubtitleCue
            {
                Start = TimeSpan.FromSeconds(start.Value),
                End = TimeSpan.FromSeconds(end.Value),
                Text = text.Trim(),
            });
        }

        cues.Sort(static (left, right) => left.Start.CompareTo(right.Start));
        return cues;
    }

    private static double? ReadSeconds(JsonElement element, params string[] names)
    {
        foreach (var name in names)
        {
            if (!element.TryGetProperty(name, out var value))
            {
                continue;
            }

            if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number))
            {
                return number;
            }

            if (value.ValueKind == JsonValueKind.String
                && double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out number))
            {
                return number;
            }
        }

        return null;
    }

    private static string? ReadText(JsonElement element, params string[] names)
    {
        foreach (var name in names)
        {
            if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
            {
                continue;
            }

            var text = value.GetString();
            if (!string.IsNullOrWhiteSpace(text))
            {
                return text;
            }
        }

        return null;
    }
}
