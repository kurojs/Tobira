using System.Globalization;
using Tobira.Core.Playback;
using Tobira.Core.Transcripts;

namespace Tobira.Core;

/// <summary>Typed preferences over <see cref="SettingsFile"/>. Invalid values fall back to the default.</summary>
public sealed class AppSettings
{
    public static readonly IReadOnlyList<int> SkipChoices = new[] { 10, 15, 30, 45 };

    public static readonly IReadOnlyList<string> Themes = new[] { "system", "light", "dark" };

    public static readonly IReadOnlyList<string> Backdrops = new[] { "mica", "acrylic", "solid", "transparent" };

    /// <summary>Interface scale choices, in percent. 100 is the default.</summary>
    public static readonly IReadOnlyList<int> UiScaleChoices = new[] { 75, 90, 100, 110, 125, 150, 175, 200 };

    public const int DefaultBackdropOpacity = 60;

    private readonly string _path;

    public AppSettings(string path) => _path = path;

    /// <summary>A preference changed.</summary>
    public event EventHandler? Changed;

    public double Speed
    {
        get => double.TryParse(Get("speed"), NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
            ? PlaybackPolicy.ClampSpeed(v)
            : 1.0;
        set => Set("speed", PlaybackPolicy.ClampSpeed(value).ToString(CultureInfo.InvariantCulture));
    }

    public int SkipSeconds
    {
        get => int.TryParse(Get("skipSeconds"), out var v) && SkipChoices.Contains(v) ? v : 15;
        set => Set("skipSeconds", value.ToString(CultureInfo.InvariantCulture));
    }

    public string Theme
    {
        get => OneOf(Get("theme"), Themes);
        set => Set("theme", value);
    }

    public string Backdrop
    {
        get => OneOf(Get("backdrop"), Backdrops);
        set => Set("backdrop", value);
    }

    /// <summary>Overall interface scale in percent (one of <see cref="UiScaleChoices"/>).</summary>
    public int UiScale
    {
        get => int.TryParse(Get("uiScale"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) && UiScaleChoices.Contains(v) ? v : 100;
        set => Set("uiScale", value.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>How opaque the window is with the "transparent" backdrop, 0 (see-through) to 100 (solid).</summary>
    public int BackdropOpacity
    {
        get => int.TryParse(Get("backdropOpacity"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)
            ? Math.Clamp(v, 0, 100)
            : DefaultBackdropOpacity;
        set => Set("backdropOpacity", Math.Clamp(value, 0, 100).ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Empty means the default folder inside the app data.</summary>
    public string DownloadFolder
    {
        get => Get("downloadFolder") ?? string.Empty;
        set => Set("downloadFolder", value);
    }

    public bool AutoDownload
    {
        get => Get("autoDownload") == "true";
        set => Set("autoDownload", value ? "true" : "false");
    }

    public bool DeleteAfterPlayed
    {
        get => Get("deleteAfterPlayed") == "true";
        set => Set("deleteAfterPlayed", value ? "true" : "false");
    }

    /// <summary>Transcripts (feed, imported or generated). Off by default: every transcript area stays hidden.</summary>
    public bool TranscriptionEnabled
    {
        get => Get("transcriptionEnabled") == "true";
        set => Set("transcriptionEnabled", value ? "true" : "false");
    }

    /// <summary>Model used to generate subtitles; it also decides which service is asked.</summary>
    public string TranscriptionModel
    {
        get => TranscriptionModels.Find(Get("transcriptionModel")).Id;
        set => Set("transcriptionModel", value);
    }

    /// <summary>Generate subtitles by itself when an episode without them plays. Off by default.</summary>
    public bool AutoTranscribe
    {
        get => Get("autoTranscribe") == "true";
        set => Set("autoTranscribe", value ? "true" : "false");
    }

    /// <summary>Readings above kanji in Japanese transcripts. Off by default.</summary>
    public bool ShowFurigana
    {
        // Readings are computed when the general style or any view with its own style asks for them.
        get => new[] { "", "side.", "np.", "popup.", "video.", "pip." }.Any(view => Get(view + "showFurigana") == "true");
        set => Set("showFurigana", value ? "true" : "false");
    }

    public static readonly IReadOnlyList<string> TranslationLanguages =
        new[] { "", "es", "en", "ja", "pt", "fr", "de", "it", "ko", "zh-CN", "ru" };

    /// <summary>Shows a translation under each transcript line. Off by default: it sends the text to the chosen service.</summary>
    public bool TranslationEnabled
    {
        get => Get("translationEnabled") == "true";
        set => Set("translationEnabled", value ? "true" : "false");
    }

    /// <summary>Service that translates; Google, which needs no key, unless changed.</summary>
    public string TranslationProvider
    {
        get => OneOf(Get("translationProvider"), TranslationService.Providers);
        set => Set("translationProvider", value);
    }

    /// <summary>Target language code; empty follows the app language.</summary>
    public string TranslationLanguage
    {
        get => OneOf(Get("translationLanguage"), TranslationLanguages);
        set => Set("translationLanguage", value);
    }

    /// <summary>The right-hand panel (Queue / Details). On by default.</summary>
    public bool SidePanelEnabled
    {
        get => Get("sidePanelEnabled") != "false";
        set => Set("sidePanelEnabled", value ? "true" : "false");
    }

    /// <summary>Closing the window keeps the app running from the notification area. Off by default.</summary>
    public bool CloseToTray
    {
        get => Get("closeToTray") == "true";
        set => Set("closeToTray", value ? "true" : "false");
    }

    /// <summary>Look for a newer release when the app starts. On by default.</summary>
    public bool AutoUpdateCheck
    {
        get => Get("autoUpdateCheck") != "false";
        set => Set("autoUpdateCheck", value ? "true" : "false");
    }

    /// <summary>When the last update check finished, so GitHub is asked at most twice a day.</summary>
    public DateTimeOffset LastUpdateCheck
    {
        get => DateTimeOffset.TryParse(Get("lastUpdateCheck"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var when) ? when : DateTimeOffset.MinValue;
        set => Set("lastUpdateCheck", value.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>The study tools (dictionary lookup, listening streak). On by default.</summary>
    public bool StudyToolsEnabled
    {
        get => Get("studyToolsEnabled") != "false";
        set => Set("studyToolsEnabled", value ? "true" : "false");
    }

    /// <summary>The Activity section (streak grid and figures) and its sidebar icon. Off by default.</summary>
    public bool ActivitySectionEnabled
    {
        get => Get("activityEnabled") == "true";
        set => Set("activityEnabled", value ? "true" : "false");
    }

    public const string DefaultActivityColor = "39D353";

    /// <summary>Color of the Activity grid as RRGGBB; green unless changed.</summary>
    public string ActivityColor
    {
        get => Get("activityColor") is { Length: 6 } v && uint.TryParse(v, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _) ? v : DefaultActivityColor;
        set => Set("activityColor", value);
    }

    public const int DefaultTranscriptFontSize = 26;

    /// <summary>Accent color as RRGGBB; empty follows Windows.</summary>
    public string AccentColor
    {
        get => Get("accentColor") is { Length: 6 } v && uint.TryParse(v, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _) ? v : string.Empty;
        set => Set("accentColor", value);
    }

    /// <summary>Font family of the interface; empty is the Windows default.</summary>
    public string AppFont
    {
        get => Get("appFont") ?? string.Empty;
        set => Set("appFont", value);
    }

    /// <summary>Font family of transcripts; empty follows the interface.</summary>
    public string TranscriptFont
    {
        get => Get("transcriptFont") ?? string.Empty;
        set => Set("transcriptFont", value);
    }

    /// <summary>Size of a transcript line in the full view, 14 to 48.</summary>
    public int TranscriptFontSize
    {
        get => int.TryParse(Get("transcriptFontSize"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)
            ? Math.Clamp(v, 14, 48)
            : DefaultTranscriptFontSize;
        set => Set("transcriptFontSize", Math.Clamp(value, 14, 48).ToString(CultureInfo.InvariantCulture));
    }

    private static string OneOf(string? value, IReadOnlyList<string> choices) =>
        value is not null && choices.Contains(value) ? value : choices[0];
    public string Text(string key, string fallback = "") => Get(key) ?? fallback;
    public void Put(string key, string value) => Set(key, value);

    /// <summary>All the settings as text for a file, apart from the ones that belong to this PC.</summary>
    public string Export() => SettingsTransfer.Export(_path);

    /// <summary>Replaces the settings with the ones exported earlier; one change is announced for all of them.</summary>
    /// <exception cref="FormatException">The text is not a settings export.</exception>
    public int Import(string json)
    {
        var applied = SettingsTransfer.Import(_path, json);
        Changed?.Invoke(this, EventArgs.Empty);
        return applied;
    }


    private string? Get(string key) => SettingsFile.Read(_path, key);

    private void Set(string key, string value)
    {
        if (SettingsFile.Write(_path, key, value))
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
