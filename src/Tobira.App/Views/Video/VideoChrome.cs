using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Tobira.Views.Settings;
using Windows.Foundation;
using Windows.UI;

namespace Tobira.Views.Video;

/// <summary>Opaque colors of the video controls for the chosen theme.</summary>
internal readonly record struct VideoPalette(Color Surface, Color Hover, Color Pressed, Color Edge, Color Strong, ElementTheme Theme);

/// <summary>The video controls take the same themes as the floating window, but always as a solid color.</summary>
internal static class VideoTheme
{
    public static VideoPalette Resolve(string scope = "video")
    {
        var settings = UiState.Settings;
        var theme = settings.Text(scope + "Theme", "neutral");
        var followsApp = theme is "app" or "mica" or "acrylic" or "solid" or "transparent";
        var appDark = Services.Appearance.Theme == "dark" || (Services.Appearance.Theme != "light" && Application.Current.RequestedTheme == ApplicationTheme.Dark);
        var dark = !followsApp || appDark;
        var surface = dark ? Color.FromArgb(255, 30, 30, 34) : Color.FromArgb(255, 243, 243, 243);
        if (theme == "neutral")
        {
            surface = Color.FromArgb(255, 34, 24, 22);
        }
        else if (theme is "cover" or "glow")
        {
            var tone = UiState.CoverColor ?? (Color)Application.Current.Resources["SystemAccentColor"];
            surface = Mix(Color.FromArgb(255, 16, 16, 20), tone, theme == "glow" ? 0.38 : 0.30);
        }
        else if (theme == "custom")
        {
            if (SubtitleStyle.Color(scope + "ThemeColor") is SolidColorBrush picked)
            {
                surface = Color.FromArgb(255, picked.Color.R, picked.Color.G, picked.Color.B);
                dark = ((0.299 * surface.R) + (0.587 * surface.G) + (0.114 * surface.B)) < 140;
            }
            else
            {
                surface = Color.FromArgb(255, 30, 24, 40);
            }
        }

        var lift = dark ? Colors.White : Colors.Black;
        var strong = dark ? Colors.White : Color.FromArgb(255, 24, 24, 24);
        return new VideoPalette(surface, Mix(surface, lift, 0.14), Mix(surface, lift, 0.24), Mix(surface, lift, 0.12), strong,
            dark ? ElementTheme.Dark : ElementTheme.Light);
    }

    public static Color Mix(Color a, Color b, double t) => Color.FromArgb(
        255,
        (byte)Math.Round(a.R + ((b.R - a.R) * t)),
        (byte)Math.Round(a.G + ((b.G - a.G) * t)),
        (byte)Math.Round(a.B + ((b.B - a.B) * t)));
}

/// <summary>Brushes shared by the buttons of one control bar; changing the colors repaints them live.</summary>
internal sealed class VideoSkin(string scope = "video")
{
    /// <summary>The frosted material the picture paints behind a bar: the theme color, as strong as Settings says.</summary>
    public GlassStyle Glass
    {
        get
        {
            var alpha = (byte)Math.Clamp(SubtitleStyle.Number(scope + "Glass", 80) * 255 / 100, 20, 255);
            return new GlassStyle(26, Windows.UI.Color.FromArgb(alpha, Surface.Color.R, Surface.Color.G, Surface.Color.B), null);
        }
    }

    public SolidColorBrush Surface { get; } = new();

    public SolidColorBrush Edge { get; } = new();

    public SolidColorBrush Hover { get; } = new();

    public SolidColorBrush Press { get; } = new();

    public SolidColorBrush Strong { get; } = new();

    public SolidColorBrush StrongHover { get; } = new();

    public SolidColorBrush None { get; } = new(Colors.Transparent);

    public ElementTheme Theme { get; private set; } = ElementTheme.Dark;

    public event Action? Changed;

    public void Apply()
    {
        var p = VideoTheme.Resolve(scope);
        Surface.Color = p.Surface;
        Edge.Color = p.Edge;
        Hover.Color = p.Hover;
        Press.Color = p.Pressed;
        Strong.Color = p.Strong;
        StrongHover.Color = VideoTheme.Mix(p.Strong, p.Surface, 0.18);
        Theme = p.Theme;
        Changed?.Invoke();
    }

    /// <summary>A round icon button: no fill at rest, a solid lighter fill on hover; the primary one is filled.</summary>
    public Button Icon(string glyph, string? tipKey, double size, Action click, bool primary = false)
    {
        var rest = primary ? Strong : None;
        var button = new Button
        {
            Content = new FontIcon { Glyph = glyph, FontSize = Math.Round(size * 0.42) },
            Width = size,
            Height = size,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(size / 2),
            BorderThickness = new Thickness(0),
            Background = rest,
        };
        button.Resources["ButtonBackground"] = rest;
        button.Resources["ButtonBackgroundPointerOver"] = primary ? StrongHover : Hover;
        button.Resources["ButtonBackgroundPressed"] = primary ? StrongHover : Press;
        foreach (var key in new[] { "ButtonBorderBrush", "ButtonBorderBrushPointerOver", "ButtonBorderBrushPressed" })
        {
            button.Resources[key] = None;
        }

        if (primary)
        {
            foreach (var key in new[] { "ButtonForeground", "ButtonForegroundPointerOver", "ButtonForegroundPressed" })
            {
                button.Resources[key] = Surface;
            }
        }

        if (tipKey is not null)
        {
            SetName(button, L.T(tipKey));
        }

        button.Click += (_, _) => click();
        return button;
    }

    public static void SetName(Button button, string text)
    {
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, text);
        ToolTipService.SetToolTip(button, text);
    }
}

/// <summary>Hides what it controls after the pointer rests for a while; any movement, tap or key brings it back.</summary>
internal sealed class IdleHider
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(2500) };
    private readonly Func<bool> _keep;
    private readonly Action<bool> _apply;
    private Point _last = new(-1, -1);
    private bool _shown = true;

    public IdleHider(UIElement host, Func<bool> keepVisible, Action<bool> apply)
    {
        _keep = keepVisible;
        _apply = apply;
        host.PointerMoved += (_, e) =>
        {
            // A repaint under a resting pointer can raise moves; only a real displacement counts.
            var at = e.GetCurrentPoint(null).Position;
            if (Math.Abs(at.X - _last.X) + Math.Abs(at.Y - _last.Y) < 3)
            {
                return;
            }

            _last = at;
            Wake();
        };
        host.PointerPressed += (_, _) => Wake();
        host.PointerEntered += (_, _) => Wake();
        host.KeyDown += (_, _) => Wake();
        host.PointerExited += (_, _) =>
        {
            _timer.Stop();
            if (!_keep())
            {
                Set(false);
            }
        };
        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            if (_keep())
            {
                _timer.Start();
            }
            else
            {
                Set(false);
            }
        };
    }

    public void Wake()
    {
        Set(true);
        _timer.Stop();
        _timer.Start();
    }

    /// <summary>Stops hiding and leaves the controls visible (the surface is closing or unloading).</summary>
    public void Stop()
    {
        _timer.Stop();
        Set(true);
    }

    private void Set(bool show)
    {
        if (_shown == show)
        {
            return;
        }

        _shown = show;
        _apply(show);
    }
}

/// <summary>Only one place draws the video at a time: the full screen, the picture-in-picture window or the inline views.</summary>
internal static class VideoHost
{
    public static bool ScreenOpen { get; set; }

    public static bool PipOpen { get; set; }

    public static bool Owned => ScreenOpen || PipOpen;

    public static Action? CloseScreen { get; set; }

    public static Action? ClosePip { get; set; }

    /// <summary>The floating transcript is showing the picture as its artwork, so the inline views show the cover.</summary>
    public static bool PopupVideo { get; set; }

    public static event Action? Changed;

    public static void Raise() => Changed?.Invoke();
}
