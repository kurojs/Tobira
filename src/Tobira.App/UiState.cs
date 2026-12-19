using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Tobira.Core;
using Windows.UI;

namespace Tobira;

/// <summary>Settings shortcuts and small pieces of shared state that several windows and controls read.</summary>
internal static class UiState
{
    public static AppSettings Settings => App.Services.GetRequiredService<AppSettings>();

    public static bool Hidden(string id) => Settings.Text("hidden").Split(',').Contains(id);

    public static Color Pick(string key)
    {
        var hex = Settings.Text(key);
        return uint.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out var v)
            ? Color.FromArgb(255, (byte)(v >> 16), (byte)(v >> 8), (byte)v)
            : (Color)Application.Current.Resources["SystemAccentColor"];
    }

    /// <summary>Dominant color of the artwork now playing (null until known); the visualizer can follow it.</summary>
    public static Color? CoverColor { get; private set; }

    public static event EventHandler? CoverColorChanged;

    /// <summary>The saved state of an episode changed, so every heart must be drawn again.</summary>
    public static event EventHandler? FavoriteChanged;

    /// <summary>Filled and red when saved, outline in the normal text color when not.</summary>
    public static void PaintHeart(FontIcon icon, bool saved)
    {
        icon.Glyph = saved ? "\uEB52" : "\uEB51";
        if (saved)
        {
            icon.Foreground = (Brush)Application.Current.Resources["LoveBrush"];
        }
        else
        {
            icon.ClearValue(IconElement.ForegroundProperty);
        }
    }

    public static void RaiseFavoriteChanged() => FavoriteChanged?.Invoke(null, EventArgs.Empty);

    public static void SetCoverColor(Color? color)
    {
        if (CoverColor == color)
        {
            return;
        }

        CoverColor = color;
        CoverColorChanged?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>A percentage setting (0 to 100) as 0 to 1.</summary>
    public static double Percent(string key, int fallback) =>
        Math.Clamp(int.TryParse(Settings.Text(key), out var v) ? v : fallback, 0, 100) / 100.0;

    /// <summary>
    /// Color, shape, softness and opacity the visualizer uses. An empty prefix reads the general keys;
    /// "popup" reads the floating window's own keys (popupVizStyle, popupVizColor, ...).
    /// </summary>
    public static (Color Color, string Style, bool Soft, double Opacity) VisualizerLook(string prefix = "")
    {
        string Key(string name) => prefix.Length == 0 ? "viz" + name : prefix + "Viz" + name;
        var mode = Settings.Text(Key("Mode"), "accent");
        var color = mode == "custom" ? Pick(Key("Color"))
            : mode == "cover" && CoverColor is { } cover ? cover
            : Pick(string.Empty);
        return (color, Settings.Text(Key("Style"), "bars"), Settings.Text(Key("Soft")) == "on", Percent(Key("Opacity"), 35));
    }
}
