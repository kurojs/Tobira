using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Tobira.Core;
using Tobira.Core.Library;
using Tobira.Core.Study;
using Tobira.Services;
using Tobira.Views.Settings;
using Windows.UI;

namespace Tobira.Pages;

/// <summary>Streak grid and figures about listening and the library.</summary>
public sealed partial class ActivityPage : Page
{
    private const int Weeks = 53;
    private const double Cell = 12;
    private const double Gap = 3;

    private readonly AppSettings _settings = App.Services.GetRequiredService<AppSettings>();
    private readonly ILibraryRepository _library = App.Services.GetRequiredService<ILibraryRepository>();
    private readonly PlaybackService _playback = App.Services.GetRequiredService<PlaybackService>();
    private readonly CultureInfo _culture = CultureInfo.GetCultureInfo(L.T("CultureTag") is { Length: 5 } tag ? tag : "en-US");

    public ActivityPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => await BuildAsync();
        ActualThemeChanged += async (_, _) => await BuildAsync();
    }

    private int _build;

    private async Task BuildAsync()
    {
        var build = ++_build;
        var days = _playback.Listening.Snapshot();
        var today = DateOnly.FromDateTime(DateTime.Now);
        var summary = ActivitySummary.From(days, today);

        await _library.InitializeAsync();
        var shows = await _library.GetSubscriptionsAsync();
        var history = await _library.GetHistoryAsync(int.MaxValue);
        var saved = await _library.GetFavoritesAsync();
        var downloads = await _library.GetDownloadedAsync();
        if (build != _build)
        {
            return;
        }

        Body.Children.Clear();
        Body.Children.Add(new TextBlock { Text = L.T("NavActivity"), Style = App_("TitleTextBlockStyle") });
        Body.Children.Add(Tiles(
            (L.T("Act_CurrentStreak"), L.F("Act_Days", summary.CurrentStreak)),
            (L.T("Act_LongestStreak"), L.F("Act_Days", summary.LongestStreak)),
            (L.T("Act_Today"), Time(summary.Today)),
            (L.T("Act_Total"), Time(summary.Total))));
        Body.Children.Add(SettingsUi.Card(SettingsUi.Block(Heatmap(days, today))));
        if (summary.ActiveDays == 0)
        {
            Body.Children.Add(SettingsUi.Note(L.T("Act_Empty")));
        }

        Body.Children.Add(SettingsUi.Heading(L.T("Act_Listening"), "\uE9D9"));
        Body.Children.Add(Tiles(
            (L.T("Act_Week"), Time(summary.Last7Days)),
            (L.T("Act_Month"), Time(summary.Last30Days)),
            (L.T("Act_Year"), Time(summary.Last365Days)),
            (L.T("Act_ActiveDays"), summary.ActiveDays.ToString(_culture)),
            (L.T("Act_Average"), Time(summary.AveragePerActiveDay)),
            (L.T("Act_BestDay"), summary.BestDay is { } best
                ? $"{Time(summary.BestDaySeconds)} ({best.ToString("d", _culture)})"
                : "0")));

        Body.Children.Add(SettingsUi.Heading(L.T("Library"), "\uE8F1"));
        Body.Children.Add(Tiles(
            (L.T("Act_Shows"), shows.Count.ToString(_culture)),
            (L.T("Act_Started"), history.Count.ToString(_culture)),
            (L.T("Act_Finished"), history.Count(e => e.IsPlayed).ToString(_culture)),
            (L.T("Act_Saved"), saved.Count.ToString(_culture)),
            (L.T("Act_Downloads"), downloads.Count.ToString(_culture))));

    }

    private static Style App_(string key) => (Style)Application.Current.Resources[key];

    private static string Time(double seconds)
    {
        var minutes = (int)(seconds / 60);
        return minutes < 60 ? L.F("Act_Minutes", minutes) : L.F("Act_Hours", minutes / 60, minutes % 60);
    }

    /// <summary>Figures in tiles that wrap to the width of the page.</summary>
    private static UIElement Tiles(params (string Label, string Value)[] figures)
    {
        var grid = new GridView { SelectionMode = ListViewSelectionMode.None, IsItemClickEnabled = false };
        ScrollViewer.SetVerticalScrollMode(grid, ScrollMode.Disabled);
        foreach (var (label, value) in figures)
        {
            var text = new StackPanel { Spacing = 2, Width = 176 };
            text.Children.Add(new TextBlock { Text = value, Style = App_("SubtitleTextBlockStyle"), TextWrapping = TextWrapping.Wrap });
            text.Children.Add(SettingsUi.Note(label));
            var tile = new Border
            {
                Child = text,
                Padding = new Thickness(16, 12, 16, 12),
                MinHeight = 84,
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Background = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"],
                BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
            };
            AutomationProperties.SetName(tile, $"{label}: {value}");
            grid.Items.Add(tile);
        }

        return grid;
    }

    /// <summary>One column per week, one cell per day, darker shades for less listening.</summary>
    private UIElement Heatmap(IReadOnlyDictionary<DateOnly, double> days, DateOnly today)
    {
        var rgb = Convert.ToUInt32(_settings.ActivityColor, 16);
        var color = Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        var empty = ActualTheme == ElementTheme.Light ? Color.FromArgb(24, 0, 0, 0) : Color.FromArgb(28, 255, 255, 255);
        var shades = new[] { empty, With(color, 80), With(color, 135), With(color, 195), color }
            .Select(c => new SolidColorBrush(c)).ToArray();

        var first = _culture.DateTimeFormat.FirstDayOfWeek;
        var start = ActivitySummary.GridStart(today, Weeks, first);
        var grid = new Grid { RowSpacing = Gap, ColumnSpacing = Gap, HorizontalAlignment = HorizontalAlignment.Center };
        for (var row = 0; row < 8; row++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = row == 0 ? GridLength.Auto : new GridLength(Cell) });
        }

        for (var week = 0; week < Weeks; week++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Cell) });
        }

        var month = 0;
        var labelled = -3;
        for (var date = start; date <= today; date = date.AddDays(1))
        {
            var index = date.DayNumber - start.DayNumber;
            int week = index / 7, row = (index % 7) + 1;

            // A month name over its first column, unless it would run into the previous one.
            if (row == 1 && date.Month != month)
            {
                month = date.Month;
                if (week - labelled >= 3 && week <= Weeks - 3)
                {
                    labelled = week;
                    var name = SettingsUi.Note(date.ToString("MMM", _culture));
                    name.TextWrapping = TextWrapping.NoWrap;
                    Grid.SetColumn(name, week);
                    Grid.SetColumnSpan(name, 3);
                    grid.Children.Add(name);
                }
            }

            var seconds = days.GetValueOrDefault(date);
            var cell = new Border { CornerRadius = new CornerRadius(2), Background = shades[ActivitySummary.Level(seconds)] };
            var tip = $"{date.ToString("D", _culture)}: {Time(seconds)}";
            ToolTipService.SetToolTip(cell, tip);
            AutomationProperties.SetName(cell, tip);
            Grid.SetColumn(cell, week);
            Grid.SetRow(cell, row);
            grid.Children.Add(cell);
        }

        var scroller = new ScrollViewer
        {
            Content = grid,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollMode = ScrollMode.Disabled,
            Padding = new Thickness(0, 0, 0, 12),
        };
        // In a narrow window the recent weeks are the ones in view.
        scroller.Loaded += (_, _) => scroller.ChangeView(scroller.ScrollableWidth, null, null, true);
        return scroller;
    }

    private static Color With(Color color, byte alpha) => Color.FromArgb(alpha, color.R, color.G, color.B);
}
