using System.Globalization;
using System.Text.Json;

namespace Tobira.Core.Transcripts;

/// <summary>One entry of a Podcasting 2.0 chapters JSON document.</summary>
public sealed record Chapter
{
    public required TimeSpan Start { get; init; }

    public TimeSpan? End { get; init; }

    public required string Title { get; init; }

    public string? ImageUrl { get; init; }

    public string? Url { get; init; }
}

/// <summary>
/// Reads the Podcasting 2.0 chapters JSON ("chapters" array with startTime and
/// title). Unknown fields are ignored so feeds that add extensions still parse.
/// </summary>
public static class ChaptersJsonParser
{
    public static IReadOnlyList<Chapter> Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        if (string.IsNullOrWhiteSpace(json))
        {
            return Array.Empty<Chapter>();
        }

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("chapters", out var chapters)
            || chapters.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<Chapter>();
        }

        var result = new List<Chapter>();

        foreach (var entry in chapters.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var start = ReadSeconds(entry, "startTime", "start");
            var title = ReadString(entry, "title", "label");
            if (start is null || start < 0 || string.IsNullOrWhiteSpace(title))
            {
                continue;
            }

            var end = ReadSeconds(entry, "endTime", "end");

            result.Add(new Chapter
            {
                Start = TimeSpan.FromSeconds(start.Value),
                End = end is null || end <= start ? null : TimeSpan.FromSeconds(end.Value),
                Title = title.Trim(),
                ImageUrl = ReadString(entry, "img", "image"),
                Url = ReadString(entry, "url", "link"),
            });
        }

        result.Sort(static (left, right) => left.Start.CompareTo(right.Start));
        return result;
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

    private static string? ReadString(JsonElement element, params string[] names)
    {
        foreach (var name in names)
        {
            if (element.TryGetProperty(name, out var value)
                && value.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(value.GetString()))
            {
                return value.GetString();
            }
        }

        return null;
    }
}
