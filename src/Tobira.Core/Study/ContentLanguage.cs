namespace Tobira.Core.Study;

/// <summary>Decides whether the Japanese study tools apply to some content.</summary>
public static class ContentLanguage
{
    /// <summary>
    /// The language declared by the feed wins. Without one, any kana in the sample text counts as Japanese
    /// (kanji alone does not, because Chinese uses it too).
    /// </summary>
    public static bool IsJapanese(string? feedLanguage, string? sampleText = null)
    {
        if (!string.IsNullOrWhiteSpace(feedLanguage))
        {
            var primary = feedLanguage.Trim().Split('-', '_')[0];
            return primary.Equals("ja", StringComparison.OrdinalIgnoreCase);
        }

        // Hiragana and katakana letters; the middle dot (U+30FB) is left out on purpose.
        return sampleText is not null && sampleText.Any(c => c is (>= '\u3041' and <= '\u3096') or (>= '\u30A1' and <= '\u30FA'));
    }
}
