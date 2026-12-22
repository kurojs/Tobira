using System.Globalization;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Tobira.Core;
using Tobira.Services;

namespace Tobira.Views.Settings;

/// <summary>Subtitle appearance preferences (per view: side panel, now playing, floating window) and the Settings page that edits them.</summary>
internal static class SubtitleStyle
{
    private static string Key(string key, string scope) => scope.Length == 0 ? key : scope + "." + key;

    // Every settings read stats the JSON file, and one transcript row asks for the same values several
    // times. The effective values are cached and dropped whenever a setting changes.
    private static readonly object CacheGate = new();
    private static readonly Dictionary<(string Scope, string Key), string> ValueCache = new();
    private static readonly Dictionary<string, bool> CustomCache = new();
    private static bool _hooked;

    private static void Hook()
    {
        if (_hooked)
        {
            return;
        }

        _hooked = true;
        UiState.Settings.Changed += (_, _) =>
        {
            lock (CacheGate)
            {
                ValueCache.Clear();
                CustomCache.Clear();
            }
        };
    }

    /// <summary>A view's own value when it has custom settings turned on, otherwise the general one.</summary>
    public static string Text(string key, string fallback = "", string scope = "")
    {
        Hook();
        lock (CacheGate)
        {
            if (!ValueCache.TryGetValue((scope, key), out var value))
            {
                var own = scope.Length > 0 && IsCustom(scope) ? UiState.Settings.Text(Key(key, scope)) : string.Empty;
                value = own.Length > 0 ? own : UiState.Settings.Text(key);
                ValueCache[(scope, key)] = value;
            }

            // "-" was written by the old reset; it means "no value".
            return value.Length > 0 && value != "-" ? value : fallback;
        }
    }

    /// <summary>Views styled before this switch existed count as custom, so their look does not change.</summary>
    public static bool IsCustom(string scope)
    {
        Hook();
        lock (CacheGate)
        {
            if (CustomCache.TryGetValue(scope, out var known))
            {
                return known;
            }

            var flag = UiState.Settings.Text(scope + ".custom");
            known = flag == "true"
                || (flag.Length == 0 && Keys.Append("showFurigana").Any(k => UiState.Settings.Text(Key(k, scope)) is { Length: > 0 } v && v != "-"));
            CustomCache[scope] = known;
            return known;
        }
    }

    private static readonly string[] Keys =
        ["transcriptFontSize", "transcriptFont", "subBold", "subColor", "rubySize", "rubyColor", "rubyOpacity", "transFont", "transSize", "transBold",
         "transColor", "transFirst", "subMark", "markColor", "subSpacing", "subPos", "subBox", "boxColor", "boxOpacity"];

    public static int Number(string key, int fallback, string scope = "") =>
        int.TryParse(Text(key, "", scope), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    public static int Size(string scope) =>
        Math.Clamp(Number("transcriptFontSize", AppSettings.DefaultTranscriptFontSize, scope), 14, 48);

    /// <summary>Null means the theme color.</summary>
    public static Brush? Color(string key, string scope = "")
    {
        var text = Text(key, "", scope);
        return uint.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)
            ? new SolidColorBrush(ColorHelper.FromArgb(text.Length > 6 ? (byte)(v >> 24) : (byte)255, (byte)(v >> 16), (byte)(v >> 8), (byte)v))
            : null;
    }

    /// <summary>Where the spoken line rests: 0 is the top of the list, 0.5 the middle.</summary>
    public static double Position(string scope) => Number("subPos", 35, scope) / 100.0;

    /// <summary>The Settings content for one view: groups of rows, and a reset at the end.</summary>
    public static StackPanel Page(string scope)
    {
        var host = new StackPanel { Spacing = 8 };

        void Build()
        {
            host.Children.Clear();
            foreach (var element in Groups(scope, Build))
            {
                host.Children.Add(element);
            }
        }

        Build();
        return host;
    }

    private static List<UIElement> Groups(string scope, Action rebuild)
    {
        var s = UiState.Settings;
        var list = new List<UIElement>();

        void Put(string key, string value) => s.Put(Key(key, scope), value);
        void PutNumber(string key, int value) => Put(key, value.ToString(CultureInfo.InvariantCulture));

        UIElement Toggle(string label, string key, bool fallback, string? note = null) =>
            SettingsUi.Row(L.T(label), SettingsUi.Toggle(Text(key, fallback ? "true" : "false", scope) == "true",
                on => Put(key, on ? "true" : "false")), note);

        UIElement Slide(string label, double min, double max, int value, string key) =>
            SettingsUi.Row(L.T(label), SettingsUi.Slide(min, max, value, v => PutNumber(key, v)));

        UIElement Choice(string label, string key, string fallback, params string[] values) =>
            SettingsUi.Row(L.T(label), SettingsUi.Combo(
                values.Select(v => L.T("Sub_" + v)).ToList(),
                Math.Max(0, Array.IndexOf(values, Text(key, fallback, scope))),
                i => Put(key, values[i])));

        UIElement Font(string label, string key)
        {
            var fonts = InstalledFonts.All();
            var current = Text(key, "", scope);
            return SettingsUi.Row(L.T(label), SettingsUi.Combo(
                fonts.Select(f => f.Length == 0 ? L.T("DefaultChoice") : f).ToList(),
                Math.Max(0, Array.IndexOf(fonts, current)),
                i => Put(key, fonts[i])));
        }

        UIElement Paint(string label, string key) =>
            SettingsUi.Row(L.T(label), SettingsUi.Paint(
                (Color(key, scope) as SolidColorBrush)?.Color,
                true,
                c => Put(key, $"{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}"),
                () => Put(key, string.Empty)));

        if (scope == "popup")
        {
            list.Add(SettingsUi.Heading(L.T("St_Window")));
            list.Add(SettingsUi.Card(PopupRows(s, rebuild).ToArray()));
        }

        if (scope is "video" or "pip")
        {
            list.Add(SettingsUi.Heading(L.T("St_VideoBackground")));
            list.Add(SettingsUi.Card(VideoRows(s, scope).ToArray()));
            list.Add(SettingsUi.Heading(L.T("St_VideoPlayer")));
            list.Add(SettingsUi.Card(PlayerRows(s, scope).ToArray()));
        }

        var custom = scope.Length == 0 || IsCustom(scope);
        if (scope.Length > 0)
        {
            list.Add(SettingsUi.Card(SettingsUi.Row(L.T("Sub_Custom"), SettingsUi.Toggle(custom, on =>
            {
                s.Put(scope + ".custom", on ? "true" : "false");
                rebuild();
            }), L.T("Sub_CustomHelp"))));
        }

        if (!custom)
        {
            return list;
        }

        list.Add(SettingsUi.Heading(L.T("St_GroupText")));
        var text = new List<UIElement>
        {
            Font("TranscriptFontLabel", "transcriptFont"),
            Toggle("SubtitleBold", "subBold", true),
            Paint("SubColor", "subColor"),
            Slide("SubSpacing", 110, 220, Number("subSpacing", 140, scope), "subSpacing"),
        };
        if (scope is not ("video" or "pip"))
        {
            text.Insert(0, Slide("TranscriptSizeLabel", 14, 48, Size(scope), "transcriptFontSize"));
            text.Add(Choice("SubPosition", "subPos", "35", "10", "35", "50"));
        }

        list.Add(SettingsUi.Card(text.ToArray()));

        list.Add(SettingsUi.Heading(L.T("St_GroupReading")));
        list.Add(SettingsUi.Card(
            Toggle("SubFurigana", "showFurigana", false, L.T("St_ReadingHelp")),
            Slide("RubySizeLabel", 35, 75, Number("rubySize", 55, scope), "rubySize"),
            Paint("RubyColor", "rubyColor"),
            Slide("RubyOpacity", 10, 100, Number("rubyOpacity", 100, scope), "rubyOpacity")));

        list.Add(SettingsUi.Heading(L.T("St_GroupTranslated")));
        list.Add(SettingsUi.Card(
            Font("SubTransFont", "transFont"),
            Slide("SubTransSize", 50, 100, Number("transSize", 72, scope), "transSize"),
            Toggle("SubTransBold", "transBold", false),
            Paint("SubTransColor", "transColor"),
            Toggle("SubTransFirst", "transFirst", false)));

        list.Add(SettingsUi.Heading(L.T("St_GroupActive")));
        list.Add(SettingsUi.Card(
            Choice("SubHighlight", "subMark", "none", "none", "marker", "underline", "color"),
            Paint("SubMarkColor", "markColor"),
            Toggle("SubBox", "subBox", scope == "side"),
            Paint("SubBoxColor", "boxColor"),
            Slide("SubBoxOpacity", 5, 100, Number("boxOpacity", 30, scope), "boxOpacity")));

        // Text can be selected and copied in the side panel, Now Playing and the floating window; not over video.
        if (scope is not ("video" or "pip"))
        {
            list.Add(SettingsUi.Heading(L.T("St_GroupSelection")));
            list.Add(SettingsUi.Card(
                SettingsUi.Row(L.T("SelColor"), SettingsUi.Paint(
                    (Color("selColor", scope) as SolidColorBrush)?.Color,
                    false,
                    c => Put("selColor", $"{c.R:X2}{c.G:X2}{c.B:X2}"),
                    () => Put("selColor", string.Empty))),
                Slide("SelOpacity", 5, 100, Number("selOpacity", 45, scope), "selOpacity")));
        }

        var reset = new Button { Content = L.T("SubReset"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
        reset.Click += (_, _) =>
        {
            foreach (var key in Keys)
            {
                Put(key, string.Empty);
            }

            Put("showFurigana", string.Empty);
            if (scope is "video" or "pip")
            {
                foreach (var key in new[] { "Subs", "SubSize", "SubScale", "Bg", "BgColor", "BgOpacity", "SubBottom", "SubWidth", "Glass", "Theme", "ThemeColor", "Controls" })
                {
                    s.Put(scope + key, string.Empty);
                }
            }

            rebuild();
        };
        list.Add(reset);
        return list;
    }

    /// <summary>Sizes of the line over a video; "custom" takes its percentage from SubScale.</summary>
    public static readonly IReadOnlyList<string> VideoSizes = ["small", "medium", "large", "custom"];

    public static int VideoSize(string scope)
    {
        var index = VideoSizes.ToList().IndexOf(Text(scope + "SubSize", "medium"));
        return index < 0 ? 1 : index;
    }

    /// <summary>Factor over the size that follows the width of the picture.</summary>
    public static double VideoScale(string scope) => VideoSizes[VideoSize(scope)] switch
    {
        "small" => 0.75,
        "large" => 1.35,
        "custom" => Math.Clamp(Number(scope + "SubScale", 100), 50, 200) / 100.0,
        _ => 1,
    };

    /// <summary>Video subtitles choose what is drawn behind them and where they sit on the picture.</summary>
    private static IEnumerable<UIElement> VideoRows(AppSettings s, string scope)
    {
        UIElement Slide(string label, double min, double max, int fallback, string key) =>
            SettingsUi.Row(L.T(label), SettingsUi.Slide(min, max, Number(key, fallback),
                v => s.Put(key, v.ToString(CultureInfo.InvariantCulture))));

        yield return SettingsUi.Row(L.T("St_VideoSubs"), SettingsUi.Toggle(Text(scope + "Subs", "true") == "true",
            on => s.Put(scope + "Subs", on ? "true" : "false")));

        yield return SettingsUi.Row(L.T("St_VideoSubSize"), SettingsUi.Combo(
            VideoSizes.Select(v => L.T("St_VideoSubSize_" + v)).ToList(),
            VideoSize(scope),
            i => s.Put(scope + "SubSize", VideoSizes[i])));

        yield return Slide("St_VideoSubScale", 50, 200, 100, scope + "SubScale");

        var backs = new[] { "glass", "dark", "color", "none" };
        yield return SettingsUi.Row(L.T("St_VideoBg"), SettingsUi.Combo(
            backs.Select(b => L.T("St_VideoBg_" + b)).ToList(),
            Math.Max(0, Array.IndexOf(backs, Text(scope + "Bg", "glass"))),
            i => s.Put(scope + "Bg", backs[i])));

        yield return SettingsUi.Row(L.T("SubBackColor"), SettingsUi.Paint(
            Color(scope + "BgColor") is SolidColorBrush b ? b.Color : null,
            false,
            c => s.Put(scope + "BgColor", $"{c.R:X2}{c.G:X2}{c.B:X2}"),
            () => s.Put(scope + "BgColor", string.Empty)));

        yield return Slide("SubBackOpacity", 0, 100, 55, scope + "BgOpacity");
        yield return Slide("St_VideoBottom", 0, 70, 8, scope + "SubBottom");
        yield return Slide("St_VideoWidth", 40, 100, 78, scope + "SubWidth");
    }

    /// <summary>The video player takes the same themes as the floating window.</summary>
    private static IEnumerable<UIElement> PlayerRows(AppSettings s, string scope)
    {
        yield return SettingsUi.Row(L.T("St_VideoControlsInside"), SettingsUi.Toggle(Text(scope + "Controls", "inside") != "outside",
            on => s.Put(scope + "Controls", on ? "inside" : "outside")));

        var themes = new[] { "neutral", "cover", "app", "mica", "acrylic", "solid", "transparent", "glow", "custom" };
        yield return SettingsUi.Row(L.T("St_VideoTheme"), SettingsUi.Combo(
            themes.Select(t => L.T("PopupTheme_" + t)).ToList(),
            Math.Max(0, Array.IndexOf(themes, Text(scope + "Theme", "neutral"))),
            i => s.Put(scope + "Theme", themes[i])));

        yield return SettingsUi.Row(L.T("SubBackColor"), SettingsUi.Paint(
            Color(scope + "ThemeColor") is SolidColorBrush b ? b.Color : null,
            false,
            c => s.Put(scope + "ThemeColor", $"{c.R:X2}{c.G:X2}{c.B:X2}"),
            () => s.Put(scope + "ThemeColor", string.Empty)));

        yield return SettingsUi.Row(L.T("St_VideoGlass"), SettingsUi.Slide(
            10, 100, Number(scope + "Glass", 80),
            v => s.Put(scope + "Glass", v.ToString(CultureInfo.InvariantCulture))));

    }

    /// <summary>The floating window chooses its background and where each block goes; there is no edit mode in the window itself.</summary>
    private static IEnumerable<UIElement> PopupRows(AppSettings s, Action rebuild)
    {
        var themes = new[] { "cover", "app", "mica", "acrylic", "solid", "transparent", "glow", "custom" };
        var current = s.Text("popupTheme", "cover");
        yield return SettingsUi.Row(L.T("PopupThemeTitle"), SettingsUi.Combo(
            themes.Select(t => L.T("PopupTheme_" + t)).ToList(),
            Math.Max(0, Array.IndexOf(themes, current)),
            i => s.Put("popupTheme", themes[i])));

        yield return SettingsUi.Row(L.T("SubBackColor"), SettingsUi.Paint(
            Color("popupColor") is SolidColorBrush b ? b.Color : null,
            false,
            c => s.Put("popupColor", $"{c.R:X2}{c.G:X2}{c.B:X2}"),
            () => s.Put("popupColor", string.Empty)));

        yield return SettingsUi.Row(L.T("SubBackOpacity"), SettingsUi.Slide(
            0, 100, Number("popupOpacity", current == "custom" ? 70 : current == "glow" ? 75 : 40),
            v => s.Put("popupOpacity", v.ToString(CultureInfo.InvariantCulture))));

        static string Label(string option) => option switch
        {
            "off" => L.T("PopupPos_off"),
            "top" => L.T("PopupPos_top"),
            "bottom" => L.T("PopupPos_bottom"),
            "left" => L.T("PopupPos_left"),
            "right" => L.T("PopupPos_right"),
            "side" => L.T("PopupPos_side"),
            "hover" => L.T("PopupControls_hover"),
            "below" => L.T("PopupControls_below"),
            _ => option,
        };

        UIElement Position(string label, string key, string[] options, string fallback) =>
            SettingsUi.Row(L.T(label), SettingsUi.Combo(
                options.Select(Label).ToList(),
                Math.Max(0, Array.IndexOf(options, PopupArrangement.Pick(s.Text(key), options, fallback))),
                i => s.Put(key, options[i]), 170));

        // The compact card is switched from the button in the floating window, not from here.
        // In it the artwork, title and controls are fixed, so their positions are only offered in the full window.
        var compact = s.Text("popupCompact") == "on";
        if (!compact)
        {
            yield return Position("PopupMediaPosition", "popupMedia", PopupArrangement.MediaOptions, "off");
            yield return Position("PopupTitlePosition", "popupTitle", PopupArrangement.TitleOptions, "top");
            yield return Position("PopupControls", "popupControls", PopupArrangement.ControlsOptions, "bottom");
            yield return SettingsUi.Row(L.T("PopupFit"), SettingsUi.Toggle(s.Text("popupFit") == "on",
                on => s.Put("popupFit", on ? "on" : "off")), L.T("PopupFitHelp"));
        }

        // The episode title has its own look in the floating window.
        yield return SettingsUi.Row(L.T("PopupTitleSize"), SettingsUi.Slide(10, 48,
            int.TryParse(s.Text("popupTitleSize"), out var titleSize) ? titleSize : 17,
            v => s.Put("popupTitleSize", v.ToString(CultureInfo.InvariantCulture))));

        var titleFonts = InstalledFonts.All();
        yield return SettingsUi.Row(L.T("PopupTitleFont"), SettingsUi.Combo(
            titleFonts.Select(f => f.Length == 0 ? L.T("DefaultChoice") : f).ToList(),
            Math.Max(0, Array.IndexOf(titleFonts, s.Text("popupTitleFont"))),
            i => s.Put("popupTitleFont", titleFonts[i])));

        yield return SettingsUi.Row(L.T("PopupTitleBold"), SettingsUi.Toggle(s.Text("popupTitleBold", "on") == "on",
            on => s.Put("popupTitleBold", on ? "on" : "off")));

        yield return SettingsUi.Row(L.T("PopupTitleItalic"), SettingsUi.Toggle(s.Text("popupTitleItalic") == "on",
            on => s.Put("popupTitleItalic", on ? "on" : "off")));

        var aligns = new[] { "left", "center", "right" };
        yield return SettingsUi.Row(L.T("PopupTitleAlign"), SettingsUi.Combo(
            aligns.Select(a => L.T("PopupAlign_" + a)).ToList(),
            Math.Max(0, Array.IndexOf(aligns, s.Text("popupTitleAlign", "center"))),
            i => s.Put("popupTitleAlign", aligns[i]), 170));

        yield return SettingsUi.Row(L.T("PopupTitleColor"), SettingsUi.Paint(
            Color("popupTitleColor") is SolidColorBrush titleBrush ? titleBrush.Color : null,
            false,
            c => s.Put("popupTitleColor", $"{c.R:X2}{c.G:X2}{c.B:X2}"),
            () => s.Put("popupTitleColor", string.Empty)));

        yield return SettingsUi.Row(L.T("PopupTitleOpacity"), SettingsUi.Slide(20, 100,
            int.TryParse(s.Text("popupTitleOpacity"), out var titleOpacity) ? titleOpacity : 100,
            v => s.Put("popupTitleOpacity", v.ToString(CultureInfo.InvariantCulture))));

        var showName = s.Text("popupTitleShow", "on") == "on";
        yield return SettingsUi.Row(L.T("PopupShowName"), SettingsUi.Toggle(showName,
            on =>
            {
                s.Put("popupTitleShow", on ? "on" : "off");
                rebuild();
            }));

        if (showName)
        {
            // The show name has its own look, like the episode title. Its size follows the title until it is set.
            var currentTitleSize = int.TryParse(s.Text("popupTitleSize"), out var shownTitleSize) ? Math.Clamp(shownTitleSize, 10, 48) : 17;
            yield return SettingsUi.Row(L.T("PopupShowSize"), SettingsUi.Slide(8, 48,
                int.TryParse(s.Text("popupShowSize"), out var showSize) && showSize > 0 ? showSize : TranscriptPopup.DefaultShowSize(currentTitleSize),
                v => s.Put("popupShowSize", v.ToString(CultureInfo.InvariantCulture))));

            var showFonts = InstalledFonts.All();
            yield return SettingsUi.Row(L.T("PopupShowFont"), SettingsUi.Combo(
                showFonts.Select(f => f.Length == 0 ? L.T("DefaultChoice") : f).ToList(),
                Math.Max(0, Array.IndexOf(showFonts, s.Text("popupShowFont"))),
                i => s.Put("popupShowFont", showFonts[i])));

            yield return SettingsUi.Row(L.T("PopupShowBold"), SettingsUi.Toggle(s.Text("popupShowBold") == "on",
                on => s.Put("popupShowBold", on ? "on" : "off")));

            yield return SettingsUi.Row(L.T("PopupShowItalic"), SettingsUi.Toggle(s.Text("popupShowItalic") == "on",
                on => s.Put("popupShowItalic", on ? "on" : "off")));

            yield return SettingsUi.Row(L.T("PopupShowColor"), SettingsUi.Paint(
                Color("popupShowColor") is SolidColorBrush showBrush ? showBrush.Color : null,
                false,
                c => s.Put("popupShowColor", $"{c.R:X2}{c.G:X2}{c.B:X2}"),
                () => s.Put("popupShowColor", string.Empty)));

            yield return SettingsUi.Row(L.T("PopupShowOpacity"), SettingsUi.Slide(20, 100,
                int.TryParse(s.Text("popupShowOpacity"), out var showOpacity) ? showOpacity : 100,
                v => s.Put("popupShowOpacity", v.ToString(CultureInfo.InvariantCulture))));
        }

        yield return SettingsUi.Row(L.T("PopupTitleScroll"), SettingsUi.Toggle(s.Text("popupTitleMarquee") == "on",
            on => s.Put("popupTitleMarquee", on ? "on" : "off")));

        var vizOn = s.Text("popupViz") == "on";
        yield return SettingsUi.Row(L.T("PopupViz"), SettingsUi.Toggle(vizOn,
            on =>
            {
                s.Put("popupViz", on ? "on" : "off");
                rebuild();
            }), L.T("PopupVizHelp"));

        if (!vizOn)
        {
            yield break;
        }

        // The floating window's visualizer has its own look and zone, so it can differ from the Now Playing one.
        yield return Position("PopupVizPos", "popupVizPos", PopupArrangement.VizOptions, "bottom");

        // Which way the bars point: up from the bottom edge, down from the top edge, or sideways when it sits on a side.
        var rotations = PopupArrangement.VizRotations;
        yield return SettingsUi.Row(L.T("PopupVizRotation"), SettingsUi.Combo(
            rotations.Select(r => L.T("VizRot_" + r)).ToList(),
            Math.Max(0, Array.IndexOf(rotations, PopupArrangement.Pick(s.Text("popupVizRot"), rotations, "up"))),
            i => s.Put("popupVizRot", rotations[i]), 170));

        var styles = new[] { "bars", "thin", "mirror", "wave" };
        yield return SettingsUi.Row(L.T("VizStyle"), SettingsUi.Combo(
            styles.Select(v => L.T("VizStyle_" + v)).ToList(),
            Math.Max(0, Array.IndexOf(styles, s.Text("popupVizStyle", "bars"))),
            i => s.Put("popupVizStyle", styles[i]), 160));

        yield return SettingsUi.Row(L.T("VizSoft"), SettingsUi.Toggle(s.Text("popupVizSoft") == "on",
            on => s.Put("popupVizSoft", on ? "on" : "off")));

        yield return SettingsUi.Row(L.T("VizOpacity"), SettingsUi.Slide(0, 100,
            int.TryParse(s.Text("popupVizOpacity"), out var opacity) ? opacity : 35,
            v => s.Put("popupVizOpacity", v.ToString(CultureInfo.InvariantCulture))));

        var colors = new[] { "accent", "cover", "custom" };
        yield return SettingsUi.Row(L.T("VisualizerColor"), SettingsUi.Combo(
            colors.Select(v => L.T(v == "accent" ? "AccentTitle" : "Opt_" + v)).ToList(),
            Math.Max(0, Array.IndexOf(colors, s.Text("popupVizMode", "accent"))),
            i =>
            {
                s.Put("popupVizMode", colors[i]);
                rebuild();
            }, 160));

        if (s.Text("popupVizMode", "accent") == "custom")
        {
            yield return SettingsUi.Row(L.T("VisualizerColor"), SettingsUi.Paint(
                Color("popupVizColor") is SolidColorBrush picked ? picked.Color : null,
                false,
                c => s.Put("popupVizColor", $"{c.R:X2}{c.G:X2}{c.B:X2}"),
                () => s.Put("popupVizColor", string.Empty)));
        }
    }
}
