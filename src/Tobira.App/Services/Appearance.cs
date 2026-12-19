using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Tobira.Core;
using Windows.UI;

namespace Tobira.Services;

/// <summary>Overrides the accent color and interface font through application resources.</summary>
internal static class Appearance
{
    private static string _accent = string.Empty;

    // Values the running UI was built with. Changing them live rebuilds theme resources and
    // window materials under open windows, so they only take effect after a restart.
    public static string Theme { get; private set; } = string.Empty;
    public static string Backdrop { get; private set; } = string.Empty;
    public static string Font { get; private set; } = string.Empty;

    public static void Freeze(AppSettings settings) =>
        (Theme, Backdrop, Font) = (settings.Theme, settings.Backdrop, settings.AppFont);

    public static bool RestartPending(AppSettings settings) =>
        settings.Theme != Theme || settings.Backdrop != Backdrop || settings.AppFont != Font || settings.AccentColor != _accent;

    /// <summary>Returns true when the accent changed, so the caller can refresh theme resources.</summary>
    public static bool ApplyAccent(AppSettings settings)
    {
        var hex = settings.AccentColor;
        if (hex == _accent)
        {
            return false;
        }

        _accent = hex;
        var resources = Application.Current.Resources;
        foreach (var (key, white) in new[]
        {
            ("SystemAccentColor", 0.0), ("SystemAccentColorLight1", 0.2), ("SystemAccentColorLight2", 0.4), ("SystemAccentColorLight3", 0.6),
            ("SystemAccentColorDark1", -0.2), ("SystemAccentColorDark2", -0.4), ("SystemAccentColorDark3", -0.6),
        })
        {
            if (hex.Length == 0)
            {
                resources.Remove(key);
                continue;
            }

            var value = Convert.ToUInt32(hex, 16);
            byte Mix(int shift)
            {
                var channel = (value >> shift) & 0xFF;
                return (byte)(white >= 0 ? channel + (255 - channel) * white : channel * (1 + white));
            }

            resources[key] = Color.FromArgb(255, Mix(16), Mix(8), Mix(0));
        }

        return true;
    }

    /// <summary>Applied before the first window; controls read the font only when they are created.</summary>
    public static void ApplyFont(AppSettings settings)
    {
        if (settings.AppFont.Length == 0)
        {
            return;
        }

        var font = new FontFamily(settings.AppFont);
        Application.Current.Resources["ContentControlThemeFontFamily"] = font;
        Application.Current.Resources["XamlAutoFontFamily"] = font;
    }
}
