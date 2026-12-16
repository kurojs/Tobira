using System.Globalization;
using System.Text.RegularExpressions;

namespace Tobira.Core.Feeds;

/// <summary>One piece of a description line: plain text, a web link or a timestamp.</summary>
public sealed record DescriptionPart(string Text, Uri? Link = null, TimeSpan? Time = null);

/// <summary>Finds the links and timestamps inside a plain-text episode description.</summary>
public static partial class DescriptionText
{
    public static IReadOnlyList<DescriptionPart> Split(string line)
    {
        var parts = new List<DescriptionPart>();
        var from = 0;
        foreach (Match match in Tokens().Matches(line))
        {
            var value = match.Value;
            DescriptionPart part;
            if (match.Groups["url"].Success)
            {
                // Punctuation that closes the sentence is not part of the address.
                value = value.TrimEnd('.', ',', ';', ':', '!', '?', ')', ']');
                if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
                {
                    continue;
                }

                part = new DescriptionPart(value, Link: uri);
            }
            else
            {
                var hours = match.Groups["h"].Success ? int.Parse(match.Groups["h"].Value, CultureInfo.InvariantCulture) : 0;
                var minutes = int.Parse(match.Groups["m"].Value, CultureInfo.InvariantCulture);
                var seconds = int.Parse(match.Groups["s"].Value, CultureInfo.InvariantCulture);
                part = new DescriptionPart(value, Time: new TimeSpan(hours, minutes, seconds));
            }

            if (match.Index > from)
            {
                parts.Add(new DescriptionPart(line[from..match.Index]));
            }

            parts.Add(part);
            from = match.Index + value.Length;
        }

        if (from < line.Length)
        {
            parts.Add(new DescriptionPart(line[from..]));
        }

        return parts;
    }

    // URLs stop at spaces and at non-ASCII text, which Japanese notes glue to the address.
    [GeneratedRegex(@"(?<url>https?://[!-~]+)|(?<![\d:/])(?:(?<h>\d{1,2}):)?(?<m>[0-5]?\d):(?<s>[0-5]\d)(?![\d:])")]
    private static partial Regex Tokens();
}
