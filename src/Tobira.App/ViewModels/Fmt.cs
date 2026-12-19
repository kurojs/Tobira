using System.Globalization;

namespace Tobira.ViewModels;

/// <summary>Short, localized text for dates and lengths shown in lists.</summary>
internal static class Fmt
{
    public static string Length(TimeSpan? length)
    {
        if (length is not { } d || d <= TimeSpan.Zero)
        {
            return string.Empty;
        }

        return d.TotalHours >= 1
            ? L.F("HoursMinutes", (int)d.TotalHours, d.Minutes)
            : L.F("MinutesShort", Math.Max(1, (int)Math.Round(d.TotalMinutes)));
    }

    public static string Date(DateTimeOffset? date) =>
        date is null
            ? string.Empty
            : date.Value.ToLocalTime().ToString(L.T("DateFormat"), new CultureInfo(L.T("CultureName")));

    public static string ShortDate(DateTimeOffset? date) =>
        date is null
            ? string.Empty
            : date.Value.ToLocalTime().ToString(L.T("ShortDateFormat"), new CultureInfo(L.T("CultureName")));

    /// <summary>Joins the parts that exist: "Dec 14, 2026 · 26 min".</summary>
    public static string Join(params string?[] parts) =>
        string.Join(" \u00B7 ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));
}
