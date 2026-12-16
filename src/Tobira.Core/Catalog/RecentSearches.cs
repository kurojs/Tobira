namespace Tobira.Core.Catalog;

/// <summary>The last searches, newest first, stored as one text value (one term per line).</summary>
public static class RecentSearches
{
    public const int Max = 8;

    public static IReadOnlyList<string> Parse(string? stored) =>
        (stored ?? string.Empty)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Take(Max)
            .ToList();

    /// <summary>Puts <paramref name="term"/> first, drops an older copy (any case) and keeps <see cref="Max"/> terms.</summary>
    public static string Add(string? stored, string term)
    {
        var clean = (term ?? string.Empty).Replace('\n', ' ').Trim();
        if (clean.Length == 0)
        {
            return stored ?? string.Empty;
        }

        var terms = Parse(stored)
            .Where(t => !string.Equals(t, clean, StringComparison.OrdinalIgnoreCase))
            .Prepend(clean)
            .Take(Max);
        return string.Join('\n', terms);
    }

    public static string Remove(string? stored, string term) =>
        string.Join('\n', Parse(stored).Where(t => !string.Equals(t, term, StringComparison.OrdinalIgnoreCase)));
}
