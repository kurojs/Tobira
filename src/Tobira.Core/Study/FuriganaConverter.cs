using System.Text;
using Kawazu;

namespace Tobira.Core.Study;

/// <summary>A run of text; <see cref="Reading"/> is set only for kanji runs that need furigana.</summary>
public sealed record FuriganaSegment(string Text, string? Reading)
{
    public bool HasReading => !string.IsNullOrEmpty(Reading);
}

/// <summary>
/// Furigana for Japanese text (D-023). Kawazu (MeCab + IPADIC) runs in "okurigana" mode with
/// control characters as delimiters, and the output is parsed back into segments the UI can
/// draw as ruby text. The parser is pure and tested without the dictionary.
/// </summary>
public sealed class FuriganaConverter
{
    private const char Open = '\u0001';
    private const char Close = '\u0002';

    private readonly Lazy<KawazuConverter> _converter = new(static () => new KawazuConverter(Path.Combine(AppContext.BaseDirectory, "dic")));

    public async Task<IReadOnlyList<FuriganaSegment>> ConvertAsync(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return Array.Empty<FuriganaSegment>();
        }

        // The tokenizer must never see our delimiters inside real text.
        var clean = text.Replace(Open.ToString(), string.Empty).Replace(Close.ToString(), string.Empty);

        try
        {
            var converter = _converter.Value;
            var result = await converter
                .Convert(clean, To.Hiragana, Mode.Okurigana, RomajiSystem.Hepburn, Open.ToString(), Close.ToString())
                .ConfigureAwait(false);
            return Parse(result);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A broken dictionary must not take the subtitle panel down: show plain text.
            return new[] { new FuriganaSegment(clean, null) };
        }
    }

    /// <summary>Parses <c>感\u0001かん\u0002じ</c> into <c>[感|かん][じ]</c>.</summary>
    public static IReadOnlyList<FuriganaSegment> Parse(string annotated)
    {
        ArgumentNullException.ThrowIfNull(annotated);

        var segments = new List<FuriganaSegment>();
        var plain = new StringBuilder();
        var i = 0;

        while (i < annotated.Length)
        {
            var open = annotated.IndexOf(Open, i);
            if (open < 0)
            {
                plain.Append(annotated, i, annotated.Length - i);
                break;
            }

            var close = annotated.IndexOf(Close, open + 1);
            if (close < 0)
            {
                // Unbalanced marker: keep everything as plain text instead of losing it.
                plain.Append(annotated[i..].Replace(Open.ToString(), string.Empty));
                break;
            }

            // The base text is the trailing run of kanji before the marker; the rest is plain.
            var before = annotated.Substring(i, open - i);
            var split = before.Length;
            while (split > 0 && !IsKana(before[split - 1]) && !IsSeparator(before[split - 1]))
            {
                split--;
            }

            plain.Append(before, 0, split);
            Flush(segments, plain);

            var baseText = before[split..];
            var reading = annotated.Substring(open + 1, close - open - 1);
            segments.Add(new FuriganaSegment(baseText, reading.Length == 0 ? null : reading));
            i = close + 1;
        }

        Flush(segments, plain);
        return segments;
    }

    private static void Flush(List<FuriganaSegment> segments, StringBuilder plain)
    {
        if (plain.Length > 0)
        {
            segments.Add(new FuriganaSegment(plain.ToString(), null));
            plain.Clear();
        }
    }

    private static bool IsKana(char c) => c is >= '\u3040' and <= '\u30FF';

    private static bool IsSeparator(char c) =>
        char.IsWhiteSpace(c) || char.IsPunctuation(c) || char.IsAscii(c) || c is >= '\u3000' and <= '\u303F';
}
