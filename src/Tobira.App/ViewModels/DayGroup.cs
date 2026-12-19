using System.Collections.ObjectModel;
using System.Globalization;
using Microsoft.UI.Xaml;

namespace Tobira.ViewModels;

/// <summary>One day of the Today feed: a heading plus that day's episodes.</summary>
public sealed class DayGroup
{
    public DayGroup(DateOnly day, DateOnly today, IEnumerable<EpisodeItem> items)
    {
        Label = day == today
            ? L.T("Today")
            : day == today.AddDays(-1)
                ? L.T("Yesterday")
                : Capitalize($"{day.ToString("dddd", CultureInfo.CurrentCulture)}, {day.ToString("m", CultureInfo.CurrentCulture)}");
        foreach (var item in items)
        {
            Items.Add(item);
        }

        IsToday = day == today;
    }

    public string Label { get; }

    public bool IsToday { get; }

    public ObservableCollection<EpisodeItem> Items { get; } = new();

    /// <summary>Only today shows a line when empty; earlier empty days are not listed at all.</summary>
    public Visibility EmptyVisibility => Items.Count == 0 && IsToday ? Visibility.Visible : Visibility.Collapsed;

    public Visibility ListVisibility => Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

    private static string Capitalize(string text) =>
        text.Length == 0 ? text : char.ToUpper(text[0], CultureInfo.CurrentCulture) + text[1..];
}
