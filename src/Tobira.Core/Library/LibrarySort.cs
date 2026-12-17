namespace Tobira.Core.Library;

public enum LibraryOrder
{
    /// <summary>Keeps the order of the query (newest first, or last played for history).</summary>
    Default,
    Oldest,
    Title,
}

public static class LibrarySort
{
    /// <summary>Filters by title or secondary text (case-insensitive) and reorders.</summary>
    public static IReadOnlyList<T> Apply<T>(
        IEnumerable<T> items,
        LibraryOrder order,
        string? filter,
        Func<T, string> title,
        Func<T, string?> secondary,
        Func<T, DateTimeOffset?> date)
    {
        var term = filter?.Trim() ?? string.Empty;
        if (term.Length > 0)
        {
            items = items.Where(i => title(i).Contains(term, StringComparison.CurrentCultureIgnoreCase)
                || (secondary(i)?.Contains(term, StringComparison.CurrentCultureIgnoreCase) ?? false));
        }

        return order switch
        {
            LibraryOrder.Oldest => items.OrderBy(i => date(i) ?? DateTimeOffset.MaxValue).ToList(),
            LibraryOrder.Title => items.OrderBy(title, StringComparer.CurrentCultureIgnoreCase).ToList(),
            _ => items.ToList(),
        };
    }
}
