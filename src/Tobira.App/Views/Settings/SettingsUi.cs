using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;

namespace Tobira.Views.Settings;

/// <summary>Building blocks for the Settings screen: a group heading, a card of rows, and one control per row.</summary>
internal static class SettingsUi
{
    private static Style App(string key) => (Style)Application.Current.Resources[key];

    private static Brush Brush(string key) => (Brush)Application.Current.Resources[key];

    /// <summary>The small title above a card, with its icon.</summary>
    public static UIElement Heading(string text, string? glyph = null)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(4, 12, 0, 0) };
        if (glyph is not null)
        {
            row.Children.Add(new FontIcon { Glyph = glyph, FontSize = 16 });
        }

        row.Children.Add(new TextBlock { Text = text, Style = App("BodyStrongTextBlockStyle"), VerticalAlignment = VerticalAlignment.Center });
        return row;
    }

    /// <summary>A rounded card; every row carries its own line on top, so a hidden row takes its line with it.</summary>
    public static Border Card(params UIElement?[] rows)
    {
        var stack = new StackPanel();
        foreach (var row in rows.OfType<UIElement>())
        {
            if (stack.Children.Count == 0 && row is Grid first)
            {
                first.BorderThickness = new Thickness(0);
            }

            stack.Children.Add(row);
        }

        return new Border
        {
            Child = stack,
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Background = Brush("CardBackgroundFillColorDefaultBrush"),
            BorderBrush = Brush("CardStrokeColorDefaultBrush"),
        };
    }

    /// <summary>One setting: its name (and a short note, only when needed) on the left, its control on the right.</summary>
    public static Grid Row(string title, UIElement? control, string? note = null)
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        text.Children.Add(new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap });
        if (!string.IsNullOrEmpty(note))
        {
            text.Children.Add(Note(note));
        }

        return RowWith(text, control);
    }

    /// <summary>A secondary line under a row title.</summary>
    public static TextBlock Note(string text) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        Style = App("CaptionTextBlockStyle"),
        Foreground = Brush("TextFillColorSecondaryBrush"),
    };

    /// <summary>A row whose left side is built by the caller.</summary>
    public static Grid RowWith(UIElement left, UIElement? control)
    {
        var grid = new Grid
        {
            Padding = new Thickness(16, 12, 16, 12),
            ColumnSpacing = 16,
            MinHeight = 56,
            BorderThickness = new Thickness(0, 1, 0, 0),
            BorderBrush = Brush("DividerStrokeColorDefaultBrush"),
        };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (left is FrameworkElement leftElement)
        {
            leftElement.VerticalAlignment = VerticalAlignment.Center;
        }

        grid.Children.Add(left);
        if (control is FrameworkElement element)
        {
            element.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(element, 1);
            grid.Children.Add(element);
            StackWhenNarrow(grid, element);
        }

        return grid;
    }

    /// <summary>A wide control goes under its title when the row is too narrow for both.</summary>
    private static void StackWhenNarrow(Grid grid, FrameworkElement control)
    {
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowSpacing = 8;
        var alignment = control.HorizontalAlignment;
        grid.SizeChanged += (_, e) =>
        {
            var stack = control.DesiredSize.Width > (e.NewSize.Width - 48) * 0.55;
            if (stack == (Grid.GetRow(control) == 1))
            {
                return;
            }

            Grid.SetRow(control, stack ? 1 : 0);
            Grid.SetColumn(control, stack ? 0 : 1);
            Grid.SetColumnSpan(control, stack ? 2 : 1);
            Grid.SetColumnSpan((FrameworkElement)grid.Children[0], stack ? 2 : 1);
            control.HorizontalAlignment = stack ? HorizontalAlignment.Left : alignment;
        };
    }

    /// <summary>A row that holds a whole block (a status line, a list) instead of one control.</summary>
    public static Grid Block(UIElement content) => new()
    {
        Padding = new Thickness(16, 12, 16, 12),
        BorderThickness = new Thickness(0, 1, 0, 0),
        BorderBrush = Brush("DividerStrokeColorDefaultBrush"),
        Children = { content },
    };

    public static ToggleSwitch Toggle(bool on, Action<bool> save)
    {
        var toggle = new ToggleSwitch { IsOn = on, OnContent = string.Empty, OffContent = string.Empty, MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Right };
        toggle.Toggled += (_, _) => save(toggle.IsOn);
        return toggle;
    }

    public static ComboBox Combo(IReadOnlyList<string> items, int selected, Action<int> save, double width = 220)
    {
        var box = new ComboBox { Width = width, ItemsSource = items, SelectedIndex = selected };
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedIndex >= 0)
            {
                save(box.SelectedIndex);
            }
        };
        return box;
    }

    /// <summary>A slider. The value is saved once the thumb rests (not on every tick of a drag), so the app does not
    /// reapply its appearance dozens of times per second.</summary>
    public static Slider Slide(double min, double max, double value, Action<int> save, double step = 1, double width = 220)
    {
        var slider = new Slider { Minimum = min, Maximum = max, Value = value, StepFrequency = step, Width = width };
        var settle = slider.DispatcherQueue?.CreateTimer();
        if (settle is null)
        {
            slider.ValueChanged += (_, e) => save((int)e.NewValue);
            return slider;
        }

        settle.Interval = TimeSpan.FromMilliseconds(250);
        settle.IsRepeating = false;
        settle.Tick += (_, _) => save((int)slider.Value);
        slider.ValueChanged += (_, _) => { settle.Stop(); settle.Start(); };
        slider.Unloaded += (_, _) =>
        {
            if (settle.IsRunning)
            {
                settle.Stop();
                save((int)slider.Value);
            }
        };
        return slider;
    }

    /// <summary>A color swatch that opens a picker, with a link to go back to the default. The swatch follows the picker
    /// live; the color is saved (and applied to the app) when the picker closes.</summary>
    public static StackPanel Paint(Color? current, bool alpha, Action<Color> save, Action reset)
    {
        var swatch = new Rectangle
        {
            Width = 28,
            Height = 16,
            RadiusX = 3,
            RadiusY = 3,
            Fill = new SolidColorBrush(current ?? Color.FromArgb(0, 0, 0, 0)),
            Stroke = Brush("ControlStrongStrokeColorDefaultBrush"),
            StrokeThickness = 1,
        };
        var picker = new ColorPicker { IsAlphaEnabled = alpha };
        if (current is { } known)
        {
            picker.Color = known;
        }

        Color? pending = null;
        picker.ColorChanged += (_, e) =>
        {
            swatch.Fill = new SolidColorBrush(e.NewColor);
            pending = e.NewColor;
        };

        var flyout = new Flyout { Content = picker };
        flyout.Closed += (_, _) =>
        {
            if (pending is { } color)
            {
                pending = null;
                save(color);
            }
        };

        var pick = new Button { Content = swatch, Flyout = flyout, Padding = new Thickness(8, 6, 8, 6) };
        var back = new HyperlinkButton { Content = L.T("DefaultChoice") };
        back.Click += (_, _) =>
        {
            pending = null;
            swatch.Fill = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));
            reset();
        };

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Right };
        row.Children.Add(pick);
        row.Children.Add(back);
        return row;
    }

    /// <summary>Buttons side by side.</summary>
    public static StackPanel Buttons(params Button[] buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var button in buttons)
        {
            row.Children.Add(button);
        }

        return row;
    }
}
