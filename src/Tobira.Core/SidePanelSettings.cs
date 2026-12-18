using System.Globalization;

namespace Tobira.Core;

public sealed record SidePanelState(bool IsOpen, int Tab, double Width);

/// <summary>Right panel state: open flag, selected tab and width, clamped to sane values.</summary>
public sealed class SidePanelSettings
{
    public const double MinWidth = 280;
    public const double MaxWidth = 640;
    public const double DefaultWidth = 360;
    public const int TabCount = 4;

    private readonly string _path;

    public SidePanelSettings(string path) => _path = path;

    public static double ClampWidth(double width) =>
        double.IsFinite(width) ? Math.Clamp(width, MinWidth, MaxWidth) : DefaultWidth;

    public SidePanelState Load()
    {
        var open = SettingsFile.Read(_path, "panel.open") == "1";
        var tab = int.TryParse(SettingsFile.Read(_path, "panel.tab"), out var t) && t is >= 0 and < TabCount ? t : 0;
        var width = double.TryParse(SettingsFile.Read(_path, "panel.width"), NumberStyles.Float, CultureInfo.InvariantCulture, out var w)
            ? ClampWidth(w)
            : DefaultWidth;
        return new SidePanelState(open, tab, width);
    }

    public void Save(SidePanelState state)
    {
        SettingsFile.Write(_path, "panel.open", state.IsOpen ? "1" : "0");
        SettingsFile.Write(_path, "panel.tab", state.Tab.ToString(CultureInfo.InvariantCulture));
        SettingsFile.Write(_path, "panel.width", ClampWidth(state.Width).ToString(CultureInfo.InvariantCulture));
    }
}
