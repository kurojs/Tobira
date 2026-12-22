using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Tobira.Core;
using Tobira.Core.Catalog;
using Tobira.Core.Library;
using Tobira.Core.Playback;
using Tobira.Core.Transcripts;
using Tobira.Services;
using Tobira.Views.Lookup;
using Tobira.Views.Settings;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace Tobira.Pages;

/// <summary>
/// Settings: a menu of pages on the left, cards of rows on the right. Every setting of the app lives here;
/// the player, the transcript and the floating window have no settings buttons of their own.
/// </summary>
public sealed partial class SettingsPage : Page
{
    private static readonly (string Key, string Glyph)[] Menus =
    [
        ("SettingsGeneral", "\uE713"),
        ("Appearance", "\uE790"),
        ("SubStyle", "\uE8D2"),
        ("TranscriptionSection", "\uE8F2"),
        ("SettingsStudy", "\uE82D"),
        ("SettingsStorage", "\uE896"),
        ("About", "\uE946"),
    ];

    private static readonly string[] VizStyles = ["bars", "thin", "mirror", "wave"];

    private static readonly string[] SubtitleScopes = ["side", "np", "popup", "video", "pip"];

    private static int _page;
    private static int _subtitleTab;

    private readonly AppSettings _settings = App.Services.GetRequiredService<AppSettings>();
    private readonly AudioDownloadStore _store = App.Services.GetRequiredService<AudioDownloadStore>();
    private readonly PlaybackService _playback = App.Services.GetRequiredService<PlaybackService>();
    private TextBlock? _updateStatus;

    /// <summary>The next Settings page opens on the subtitle style of <paramref name="scope"/>.</summary>
    internal static void SelectSubtitleTab(string scope)
    {
        _page = 2;
        _subtitleTab = Array.IndexOf(SubtitleScopes, scope);
    }

    public SettingsPage()
    {
        InitializeComponent();
        foreach (var (key, _) in Menus)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            row.Children.Add(new TextBlock { Text = L.T(key), VerticalAlignment = VerticalAlignment.Center });
            var entry = new ListViewItem { Content = row };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(entry, L.T(key));
            Menu.Items.Add(entry);
        }

        Menu.SelectedIndex = Math.Clamp(_page, 0, Menus.Length - 1);
    }


    /// <summary>The content takes all the width there is; one column, no empty strip on the right.</summary>
    private void Scroller_SizeChanged(object sender, SizeChangedEventArgs e) => Host.Width = e.NewSize.Width;

    private void Root_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < 820;
        MenuColumn.Width = new GridLength(narrow ? 176 : 232);
        Host.Padding = narrow ? new Thickness(12, 16, 16, 32) : new Thickness(32, 24, 32, 48);
    }

    private void Menu_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Menu.SelectedIndex < 0)
        {
            return;
        }

        _page = Menu.SelectedIndex;
        Show(true);
    }

    private void Show(bool toTop)
    {
        var offset = Scroller.VerticalOffset;
        PageTitle.Text = L.T(Menus[_page].Key);
        Body.Children.Clear();
        foreach (var element in Build(_page))
        {
            Body.Children.Add(element);
        }

        Scroller.UpdateLayout();
        Scroller.ChangeView(null, toTop ? 0 : offset, null, true);
    }

    /// <summary>Rebuilds the page after a change that adds or removes rows.</summary>
    private void Refresh() => DispatcherQueue.TryEnqueue(() => Show(false));

    private List<UIElement> Build(int page) => page switch
    {
        0 => General(),
        1 => Appearance(),
        2 => Subtitles(),
        3 => Transcripts(),
        4 => Study(),
        5 => Data(),
        _ => About(),
    };

    // ---- General ----

    private List<UIElement> General()
    {
        var region = App.Services.GetRequiredService<RegionSettings>();
        var language = App.Services.GetRequiredService<LanguageSettings>();
        var options = App.Services.GetRequiredService<CatalogOptions>();
        var current = LanguageSettings.Codes.ToList().IndexOf(language.Load());

        var restart = new InfoBar { IsOpen = false, IsClosable = false, Message = L.T("RestartNeeded") };
        var restartButton = new Button { Content = L.T("RestartNow") };
        restartButton.Click += (_, _) => _ = App.RestartAsync();
        restart.ActionButton = restartButton;

        var list = new List<UIElement>
        {
            SettingsUi.Heading(L.T("LanguageAndRegion"), "\uE774"),
            SettingsUi.Card(
                SettingsUi.Row(L.T("AppLanguage"), SettingsUi.Combo(
                    new[] { L.T("SystemLanguage"), "\u65E5\u672C\u8A9E", "Espa\u00F1ol", "English" }, current, i =>
                    {
                        Save(() => language.Save(LanguageSettings.Codes[i]));
                        restart.IsOpen = i != current;
                    })),
                SettingsUi.Row(L.T("RegionHeader"), SettingsUi.Combo(
                    RegionSettings.Codes.Select(code => L.T("Region_" + (code.Length == 0 ? "global" : code))).ToList(),
                    RegionSettings.Codes.ToList().IndexOf(region.Load()),
                    i =>
                    {
                        var code = RegionSettings.Codes[i];
                        options.Country = RegionSettings.ToStorefront(code);
                        Save(() => region.Save(code));
                    }), L.T("RegionHelp"))),
            restart,

            SettingsUi.Heading(L.T("St_Interface"), "\uE7F4"),
            SettingsUi.Card(
                SettingsUi.Row(L.T("UiScale"), SettingsUi.Combo(
                    AppSettings.UiScaleChoices.Select(s => $"{s}%").ToList(),
                    AppSettings.UiScaleChoices.ToList().IndexOf(_settings.UiScale),
                    i => Save(() => _settings.UiScale = AppSettings.UiScaleChoices[i]), 120)),
                SettingsUi.Row(L.T("St_SidePanel"), SettingsUi.Toggle(_settings.SidePanelEnabled, on => Save(() => _settings.SidePanelEnabled = on))),
                SettingsUi.Row(L.T("CloseToTray"), SettingsUi.Toggle(_settings.CloseToTray, on => Save(() => _settings.CloseToTray = on)), L.T("CloseToTrayHelp"))),

            SettingsUi.Heading(L.T("St_Navigation"), "\uE700"),
        };

        var styles = new[] { "icons", "text" };
        var rows = new List<UIElement>
        {
            SettingsUi.Row(L.T("SidebarTitle"), SettingsUi.Combo(
                styles.Select(v => L.T("Opt_" + v)).ToList(),
                Math.Max(0, Array.IndexOf(styles, _settings.Text("navStyle", "icons"))),
                i => Save(() => _settings.Put("navStyle", styles[i])))),
        };
        foreach (var (id, key) in new[] { ("search", "NavSearch"), ("browse:home", "NavHome"), ("browse:new", "NavNew"), ("browse:rankings", "NavRankings"), ("library:shows", "Library") })
        {
            rows.Add(HiddenToggle(id, L.T(key)));
        }

        list.Add(SettingsUi.Card(rows.ToArray()));
        return list;
    }

    /// <summary>A switch that shows or hides one item of the sidebar or the player.</summary>
    private UIElement HiddenToggle(string id, string label) =>
        SettingsUi.Row(label, SettingsUi.Toggle(!UiState.Hidden(id), on =>
        {
            var hidden = _settings.Text("hidden").Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
            if (on)
            {
                hidden.Remove(id);
            }
            else
            {
                hidden.Add(id);
            }

            Save(() => _settings.Put("hidden", string.Join(',', hidden)));
        }));

    // ---- Appearance ----

    private List<UIElement> Appearance()
    {
        var fonts = InstalledFonts.All();
        var restart = new InfoBar { IsClosable = false, Message = L.T("RestartAppearance"), IsOpen = Services.Appearance.RestartPending(_settings) };
        var restartButton = new Button { Content = L.T("RestartNow") };
        restartButton.Click += (_, _) => _ = App.RestartAsync();
        restart.ActionButton = restartButton;
        void SaveForRestart(Action change)
        {
            Save(change);
            restart.IsOpen = Services.Appearance.RestartPending(_settings);
        }

        var transparent = SettingsUi.Card(
            SettingsUi.Row(L.T("BackdropOpacity"), SettingsUi.Slide(15, 100, _settings.BackdropOpacity, v => Save(() => _settings.BackdropOpacity = v), 5)),
            SettingsUi.Row(L.T("BackdropTint"), SettingsUi.Paint(
                _settings.Text("backdropTint").Length == 0 ? Windows.UI.Color.FromArgb(255, 0, 0, 0) : UiState.Pick("backdropTint"),
                false,
                c => Save(() => _settings.Put("backdropTint", $"{c.R:X2}{c.G:X2}{c.B:X2}")),
                () => Save(() => _settings.Put("backdropTint", string.Empty)))));
        transparent.Visibility = _settings.Backdrop == "transparent" ? Visibility.Visible : Visibility.Collapsed;

        var screenBackgrounds = new[] { "cover", "off", "custom" };
        var colorRows = SettingsUi.Card(
            SettingsUi.Row(L.T("BackgroundColor"), SettingsUi.Paint(
                UiState.Pick("npColor"), false,
                c => Save(() => _settings.Put("npColor", $"{c.R:X2}{c.G:X2}{c.B:X2}")),
                () => Save(() => _settings.Put("npColor", string.Empty)))),
            SettingsUi.Row(L.T("ColorOpacity"), SettingsUi.Slide(0, 100, int.TryParse(_settings.Text("npOpacity"), out var np) ? np : 35,
                v => Save(() => _settings.Put("npOpacity", v.ToString())))));
        colorRows.Visibility = _settings.Text("npBg", "off") == "custom" ? Visibility.Visible : Visibility.Collapsed;
        var coverRows = SettingsUi.Card(
            SettingsUi.Row(L.T("ColorOpacity"), SettingsUi.Slide(0, 100, int.TryParse(_settings.Text("npCoverOpacity"), out var nc) ? nc : 22,
                v => Save(() => _settings.Put("npCoverOpacity", v.ToString())))));
        coverRows.Visibility = _settings.Text("npBg", "off") == "cover" ? Visibility.Visible : Visibility.Collapsed;

        var vizColors = new[] { "accent", "cover", "custom" };
        var vizCustom = SettingsUi.Card(
            SettingsUi.Row(L.T("VisualizerColor"), SettingsUi.Paint(
                UiState.Pick("vizColor"), false,
                c => Save(() => _settings.Put("vizColor", $"{c.R:X2}{c.G:X2}{c.B:X2}")),
                () => Save(() => _settings.Put("vizColor", string.Empty)))));
        vizCustom.Visibility = _settings.Text("vizMode", "accent") == "custom" ? Visibility.Visible : Visibility.Collapsed;

        return
        [
            restart,
            SettingsUi.Heading(L.T("St_Colors"), "\uE790"),
            SettingsUi.Card(
                SettingsUi.Row(L.T("Theme"), SettingsUi.Combo(
                    AppSettings.Themes.Select(t => L.T("Theme_" + t)).ToList(),
                    AppSettings.Themes.ToList().IndexOf(_settings.Theme),
                    i => SaveForRestart(() => _settings.Theme = AppSettings.Themes[i]))),
                SettingsUi.Row(L.T("AccentTitle"), SettingsUi.Paint(
                    UiState.Pick("accentColor"), false,
                    c => SaveForRestart(() => _settings.AccentColor = $"{c.R:X2}{c.G:X2}{c.B:X2}"),
                    () => SaveForRestart(() => _settings.AccentColor = string.Empty))),
                SettingsUi.Row(L.T("AppFontLabel"), SettingsUi.Combo(
                    fonts.Select(f => f.Length == 0 ? L.T("DefaultChoice") : f).ToList(),
                    Math.Max(0, Array.IndexOf(fonts, _settings.AppFont)),
                    i => SaveForRestart(() => _settings.AppFont = fonts[i])))),

            SettingsUi.Heading(L.T("St_Window"), "\uE8A7"),
            SettingsUi.Card(
                SettingsUi.Row(L.T("Backdrop"), SettingsUi.Combo(
                    AppSettings.Backdrops.Select(b => L.T("Backdrop_" + b)).ToList(),
                    AppSettings.Backdrops.ToList().IndexOf(_settings.Backdrop),
                    i =>
                    {
                        SaveForRestart(() => _settings.Backdrop = AppSettings.Backdrops[i]);
                        transparent.Visibility = _settings.Backdrop == "transparent" ? Visibility.Visible : Visibility.Collapsed;
                    }))),
            transparent,

            SettingsUi.Heading(L.T("St_NowPlayingScreen"), "\uE8B8"),
            SettingsUi.Card(
                SettingsUi.Row(L.T("NpBackground"), SettingsUi.Combo(
                    screenBackgrounds.Select(v => L.T("Opt_" + v)).ToList(),
                    Math.Max(0, Array.IndexOf(screenBackgrounds, _settings.Text("npBg", "off"))),
                    i =>
                    {
                        Save(() => _settings.Put("npBg", screenBackgrounds[i]));
                        colorRows.Visibility = screenBackgrounds[i] == "custom" ? Visibility.Visible : Visibility.Collapsed;
                        coverRows.Visibility = screenBackgrounds[i] == "cover" ? Visibility.Visible : Visibility.Collapsed;
                    }))),
            coverRows,
            colorRows,
            SettingsUi.Card(
                SettingsUi.Row(L.T("VisualizerTitle"), SettingsUi.Toggle(_settings.Text("viz") == "on", on => Save(() => _settings.Put("viz", on ? "on" : "off")))),
                SettingsUi.Row(L.T("VizStyle"), SettingsUi.Combo(
                    VizStyles.Select(s => L.T("VizStyle_" + s)).ToList(),
                    Math.Max(0, Array.IndexOf(VizStyles, _settings.Text("vizStyle", "bars"))),
                    i => Save(() => _settings.Put("vizStyle", VizStyles[i])), 160)),
                SettingsUi.Row(L.T("VizSoft"), SettingsUi.Toggle(_settings.Text("vizSoft") == "on", on => Save(() => _settings.Put("vizSoft", on ? "on" : "off")))),
                SettingsUi.Row(L.T("VizOpacity"), SettingsUi.Slide(0, 100, int.TryParse(_settings.Text("vizOpacity"), out var vo) ? vo : 35,
                    v => Save(() => _settings.Put("vizOpacity", v.ToString())))),
                SettingsUi.Row(L.T("VisualizerColor"), SettingsUi.Combo(
                    vizColors.Select(v => L.T(v == "accent" ? "AccentTitle" : "Opt_" + v)).ToList(),
                    Math.Max(0, Array.IndexOf(vizColors, _settings.Text("vizMode", "accent"))),
                    i =>
                    {
                        Save(() => _settings.Put("vizMode", vizColors[i]));
                        vizCustom.Visibility = vizColors[i] == "custom" ? Visibility.Visible : Visibility.Collapsed;
                    }, 160))),
            vizCustom,
        ];
    }

    // ---- Subtitle style: one page per place where subtitles appear ----

    private List<UIElement> Subtitles()
    {
        var tabs = new SelectorBar();
        foreach (var key in new[] { "St_ViewPanel", "St_ViewNowPlaying", "St_ViewPopup", "St_ViewVideo", "St_ViewPip" })
        {
            tabs.Items.Add(new SelectorBarItem { Text = L.T(key) });
        }

        var holder = new StackPanel();
        void ShowTab()
        {
            holder.Children.Clear();
            holder.Children.Add(SubtitleStyle.Page(SubtitleScopes[_subtitleTab]));
        }

        tabs.SelectedItem = tabs.Items[Math.Clamp(_subtitleTab, 0, tabs.Items.Count - 1)];
        tabs.SelectionChanged += (_, _) =>
        {
            _subtitleTab = Math.Max(0, tabs.Items.IndexOf(tabs.SelectedItem));
            ShowTab();
        };
        ShowTab();

        var languages = new[]
        {
            L.T("TranslateLanguageAuto"), "Espa\u00F1ol", "English", "\u65E5\u672C\u8A9E", "Portugu\u00EAs", "Fran\u00E7ais", "Deutsch",
            "Italiano", "\uD55C\uAD6D\uC5B4", "\u4E2D\u6587", "\u0420\u0443\u0441\u0441\u043A\u0438\u0439",
        };

        return
        [
            SettingsUi.Heading(L.T("PopupTranslate"), "\uE8C1"),
            TranslationCard(languages),
            SettingsUi.Heading(L.T("Sub_General")),
            SubtitleStyle.Page(string.Empty),
            SettingsUi.Heading(L.T("Sub_PerView")),
            tabs,
            holder,
        ];
    }

    // ---- Transcripts: where they come from ----

    private List<UIElement> Transcripts()
    {
        var list = new List<UIElement>
        {
            SettingsUi.Card(SettingsUi.Row(L.T("TranscriptionToggle"), SettingsUi.Toggle(_settings.TranscriptionEnabled, on =>
            {
                Save(() => _settings.TranscriptionEnabled = on);
                Refresh();
            }), L.T("St_TranscriptsHelp"))),
        };
        if (!_settings.TranscriptionEnabled)
        {
            return list;
        }

        var model = TranscriptionModels.Find(_settings.TranscriptionModel);
        var rows = new List<UIElement>
        {
            SettingsUi.Row(L.T("TranscriptionModelHeader"), SettingsUi.Combo(
                TranscriptionModels.All.Select(ModelName).ToList(),
                TranscriptionModels.All.ToList().IndexOf(model),
                i =>
                {
                    Save(() => _settings.TranscriptionModel = TranscriptionModels.All[i].Id);
                    Refresh();
                }, 400)),
        };
        rows.AddRange(KeyRows(model.Provider));
        rows.Add(SettingsUi.Row(L.T("AutoTranscribeToggle"), SettingsUi.Toggle(_settings.AutoTranscribe, on => Save(() => _settings.AutoTranscribe = on)), L.T("AutoTranscribeHelp")));

        list.Add(SettingsUi.Heading(L.T("TranscriptionService"), "\uE946"));
        list.Add(SettingsUi.Card(rows.ToArray()));
        return list;
    }

    private UIElement TranslationCard(string[] languages)
    {
        var providers = TranslationService.Providers;
        var rows = new List<UIElement>
        {
            SettingsUi.Row(L.T("TranslateToggle"), SettingsUi.Toggle(_settings.TranslationEnabled, on => Save(() => _settings.TranslationEnabled = on)), L.T("TranslateHelp")),
            SettingsUi.Row(L.T("TranslateLanguage"), SettingsUi.Combo(
                languages, AppSettings.TranslationLanguages.ToList().IndexOf(_settings.TranslationLanguage),
                i => Save(() => _settings.TranslationLanguage = AppSettings.TranslationLanguages[i]))),
            SettingsUi.Row(L.T("TranslateService"), SettingsUi.Combo(
                providers.Select(ServiceName).ToList(),
                providers.ToList().IndexOf(_settings.TranslationProvider),
                i =>
                {
                    Save(() => _settings.TranslationProvider = providers[i]);
                    Refresh();
                })),
        };
        if (_settings.TranslationProvider != TranslationService.Google)
        {
            rows.AddRange(KeyRows(_settings.TranslationProvider));
        }

        return SettingsUi.Card(rows.ToArray());
    }

    private static string ServiceName(string provider) => provider switch
    {
        TranslationService.DeepL => "DeepL",
        TranslationService.Gemini => "Gemini",
        TranslationService.Groq => "Groq",
        _ => "Google Translate",
    };

    private static string ModelName(TranscriptionModel model) => ServiceName(model.Provider) + " \u00B7 " + model.Id + " \u00B7 " + L.T(model.Id switch
    {
        "gemini-transcribe-1" => "ModelRecommended",
        "whisper-large-v3-turbo" => "ModelFast",
        "whisper-large-v3" => "ModelAccurate",
        _ when model.Dedicated => "ModelPrevious",
        _ => "ModelGeneral",
    });

    /// <summary>Where the API key of one service is saved or removed.</summary>
    private List<UIElement> KeyRows(string provider)
    {
        var name = L.T("KeyName_" + provider);
        var key = new PasswordBox { Width = 240, PlaceholderText = name };
        var save = new Button { Content = L.T("CloudKeySave") };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = L.T(CloudKey.Get(provider) is null ? "CloudKeyMissing" : "CloudKeySaved") };
        status.Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextFillColorSecondaryBrush"];
        save.Click += async (_, _) => await SaveKeyAsync(provider, key, save, status);
        var remove = new Button { Content = L.T("CloudKeyRemove") };
        remove.Click += (_, _) =>
        {
            CloudKey.Remove(provider);
            status.Text = L.T("CloudKeyMissing");
        };

        var entry = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        entry.Children.Add(key);
        entry.Children.Add(save);

        var keyHelp = new StackPanel { Spacing = 2 };
        keyHelp.Children.Add(new TextBlock { Text = name, TextWrapping = TextWrapping.Wrap });
        keyHelp.Children.Add(SettingsUi.Note(L.T("KeyHelp_" + provider)));
        keyHelp.Children.Add(status);

        var links = SettingsUi.Buttons(remove);
        var page = provider switch
        {
            TranslationService.DeepL => "https://www.deepl.com/your-account/keys",
            TranslationService.Groq => "https://console.groq.com/keys",
            _ => "https://aistudio.google.com/apikey",
        };
        links.Children.Add(new HyperlinkButton { Content = L.T("KeyGet"), NavigateUri = new Uri(page) });

        return [SettingsUi.RowWith(keyHelp, entry), SettingsUi.Row(string.Empty, links)];
    }

    private async Task SaveKeyAsync(string provider, PasswordBox box, Button save, TextBlock status)
    {
        var key = box.Password.Trim();
        if (key.Length == 0)
        {
            return;
        }

        save.IsEnabled = false;
        status.Text = L.T("KeyChecking");
        var verified = false;
        try
        {
            if (!await CloudTranscriber.VerifyKeyAsync(App.Services.GetRequiredService<HttpClient>(), provider, key))
            {
                status.Text = L.T("TranscriptionBadKey");
                return;
            }

            verified = true;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or CloudTranscriptionException)
        {
            // Offline or the service is down: keep the key and say it was not checked.
        }
        finally
        {
            save.IsEnabled = true;
        }

        try
        {
            CloudKey.Set(provider, key);
            box.Password = string.Empty;
        }
        catch (Exception ex)
        {
            status.Text = ex.Message;
            return;
        }

        status.Text = L.T(verified ? "CloudKeySaved" : "KeyUnchecked");
    }
    // ---- Study ----

    private List<UIElement> Study()
    {
        var list = new List<UIElement>
        {
            SettingsUi.Card(SettingsUi.Row(L.T("St_StudyOn"), SettingsUi.Toggle(_settings.StudyToolsEnabled, on =>
            {
                Save(() => _settings.StudyToolsEnabled = on);
                Refresh();
            }), L.T("St_StudyOnHelp"))),
        };
        list.Add(SettingsUi.Card(
            SettingsUi.Row(L.T("Act_Show"), SettingsUi.Toggle(_settings.ActivitySectionEnabled, on => Save(() => _settings.ActivitySectionEnabled = on)), L.T("Act_ShowHelp")),
            SettingsUi.Row(L.T("Act_Color"), SettingsUi.Paint(
                HexColor(_settings.ActivityColor),
                false,
                c => Save(() => _settings.ActivityColor = $"{c.R:X2}{c.G:X2}{c.B:X2}"),
                () =>
                {
                    Save(() => _settings.ActivityColor = AppSettings.DefaultActivityColor);
                    Refresh();
                }))));
        if (!_settings.StudyToolsEnabled)
        {
            return list;
        }

        var installed = Yomitan.IsInstalled;
        var info = new StackPanel { Spacing = 2 };
        info.Children.Add(new TextBlock { Text = "Yomitan", TextWrapping = TextWrapping.Wrap });
        var status = SettingsUi.Note(installed ? L.F("YomitanInstalled", Yomitan.Version) : string.Empty);
        status.Visibility = installed ? Visibility.Visible : Visibility.Collapsed;
        info.Children.Add(status);

        Button[] actions;
        if (installed)
        {
            var open = new Button { Content = L.T("YomitanOpenSettings") };
            open.Click += (_, _) => YomitanWindow.Show();
            actions = [open];
        }
        else
        {
            var install = new Button { Content = L.T("YomitanInstall"), Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
            install.Click += async (_, _) => await InstallYomitanAsync(install, status);
            actions = [install];
        }

        var today = DateOnly.FromDateTime(DateTime.Now);
        var log = _playback.Listening;
        list.Add(SettingsUi.Heading(L.T("DictionarySection"), "\uE82D"));
        list.Add(SettingsUi.Card(SettingsUi.RowWith(info, SettingsUi.Buttons(actions))));
        list.Add(SettingsUi.Heading(L.T("ListeningStats"), "\uE9D9"));
        list.Add(SettingsUi.Card(SettingsUi.Block(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Text = L.F("ListeningSummary", FormatTime(log.SecondsOn(today)), FormatTime(log.SecondsInLastDays(today, 7)), log.Streak(today)),
        })));
        return list;
    }

    private static Windows.UI.Color HexColor(string rgb)
    {
        var value = Convert.ToUInt32(rgb, 16);
        return Windows.UI.Color.FromArgb(255, (byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }

    private async Task InstallYomitanAsync(Button install, TextBlock status)
    {
        install.IsEnabled = false;
        status.Text = L.T("YomitanInstalling");
        status.Visibility = Visibility.Visible;
        try
        {
            await Yomitan.InstallAsync(App.Services.GetRequiredService<HttpClient>());
            Refresh();
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException
            or UnauthorizedAccessException or OperationCanceledException)
        {
            status.Text = L.T("YomitanFailed");
            install.IsEnabled = true;
        }
    }

    private static string FormatTime(double seconds)
    {
        var total = (int)(seconds / 60);
        return total >= 60 ? $"{total / 60} h {total % 60:00} min" : $"{total} min";
    }

    // ---- Downloads and data ----

    private List<UIElement> Data()
    {
        var choose = new Button { Content = L.T("ChooseFolder") };
        choose.Click += async (_, _) =>
        {
            var picker = new FolderPicker();
            picker.FileTypeFilter.Add("*");
            Own(picker);
            if (await picker.PickSingleFolderAsync() is { } folder)
            {
                SetFolder(folder.Path);
            }
        };
        var standard = new Button { Content = L.T("DefaultFolder") };
        standard.Click += (_, _) => SetFolder(string.Empty);

        var path = SettingsUi.Note(_store.Root);
        path.IsTextSelectionEnabled = true;
        var folderInfo = new StackPanel { Spacing = 2 };
        folderInfo.Children.Add(new TextBlock { Text = L.T("St_DownloadFolder") });
        folderInfo.Children.Add(path);

        var clear = new Button { Content = L.T("DeleteAllDownloads") };
        clear.Click += async (_, _) => await ClearDownloadsAsync();

        var history = new Button { Content = L.T("St_Clear") };
        history.Click += async (_, _) => await ClearHistoryAsync();
        var favorites = new Button { Content = L.T("St_Clear") };
        favorites.Click += async (_, _) => await ClearFavoritesAsync();

        var export = new Button { Content = L.T("St_ExportBtn") };
        export.Click += async (_, _) => await ExportSettingsAsync();
        var import = new Button { Content = L.T("St_ImportBtn") };
        import.Click += async (_, _) => await ImportSettingsAsync();

        return
        [
            SettingsUi.Heading(L.T("Downloads"), "\uE896"),
            SettingsUi.Card(
                SettingsUi.Row(L.T("AutoDownload"), SettingsUi.Toggle(_settings.AutoDownload, on => Save(() => _settings.AutoDownload = on))),
                SettingsUi.Row(L.T("DeleteAfterPlayed"), SettingsUi.Toggle(_settings.DeleteAfterPlayed, on => Save(() => _settings.DeleteAfterPlayed = on))),
                SettingsUi.RowWith(folderInfo, SettingsUi.Buttons(choose, standard)),
                SettingsUi.Row(L.F("DiskUsage", (_store.GetUsage() / 1048576.0).ToString("0.0")), clear)),

            SettingsUi.Heading(L.T("ManageDataSection"), "\uE8B7"),
            SettingsUi.Card(
                SettingsUi.Row(L.T("ClearHistory"), history),
                SettingsUi.Row(L.T("ClearFavorites"), favorites)),

            SettingsUi.Heading(L.T("St_Transfer"), "\uE74E"),
            SettingsUi.Card(
                SettingsUi.Row(L.T("St_ExportSettings"), export, L.T("St_ExportSettingsNote")),
                SettingsUi.Row(L.T("St_ImportSettings"), import, L.T("St_ImportSettingsNote"))),
        ];
    }

    private void SetFolder(string path)
    {
        Save(() => _settings.DownloadFolder = path);
        _store.Root = path.Length == 0 ? AppDataPaths.AudioDirectory : path;
        Refresh();
    }

    private async Task ClearDownloadsAsync()
    {
        if (!await ConfirmAsync(L.T("DeleteAllDownloads"), L.T("DeleteAllConfirm")))
        {
            return;
        }

        var library = App.Services.GetRequiredService<ILibraryRepository>();
        var manager = App.Services.GetRequiredService<DownloadManager>();
        var ids = (await library.GetDownloadedAsync()).Select(x => x.EpisodeId)
            .Concat(manager.Jobs.Select(j => j.EpisodeId))
            .Distinct()
            .ToList();
        foreach (var id in ids)
        {
            await manager.RemoveAsync(id);
        }

        Refresh();
    }

    private async Task ClearHistoryAsync()
    {
        if (!await ConfirmAsync(L.T("ClearHistory"), L.T("ClearHistoryConfirm")))
        {
            return;
        }

        var count = await App.Services.GetRequiredService<ILibraryRepository>().ClearHistoryAsync();
        Report(L.F("ClearHistoryDone", count), InfoBarSeverity.Success);
    }

    private async Task ClearFavoritesAsync()
    {
        if (!await ConfirmAsync(L.T("ClearFavorites"), L.T("ClearFavoritesConfirm")))
        {
            return;
        }

        var count = await App.Services.GetRequiredService<ILibraryRepository>().ClearFavoritesAsync();
        Report(L.F("ClearFavoritesDone", count), InfoBarSeverity.Success);
    }

    private async Task ExportSettingsAsync()
    {
        var picker = new FileSavePicker { SuggestedFileName = "tobira-settings", SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        picker.FileTypeChoices.Add(L.T("St_SettingsFileType"), new List<string> { ".json" });
        Own(picker);
        if (await picker.PickSaveFileAsync() is not { } file)
        {
            return;
        }

        try
        {
            await Windows.Storage.FileIO.WriteTextAsync(file, _settings.Export());
            Report(L.T("St_ExportDone"), InfoBarSeverity.Success);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            Report(L.T("St_FileFailed"), InfoBarSeverity.Error);
        }
    }

    private async Task ImportSettingsAsync()
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        picker.FileTypeFilter.Add(".json");
        Own(picker);
        if (await picker.PickSingleFileAsync() is not { } file)
        {
            return;
        }

        string text;
        try
        {
            text = await Windows.Storage.FileIO.ReadTextAsync(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            Report(L.T("St_FileFailed"), InfoBarSeverity.Error);
            return;
        }

        // Check the file before asking: a wrong file should not end in "your settings will be replaced".
        if (!SettingsTransfer.IsExport(text))
        {
            Report(L.T("St_ImportInvalid"), InfoBarSeverity.Error);
            return;
        }

        if (!await ConfirmAsync(L.T("St_ImportSettings"), L.T("St_ImportConfirm"), L.T("St_ImportBtn")))
        {
            return;
        }

        try
        {
            var applied = _settings.Import(text);
            Refresh();
            Report(L.F("St_ImportDone", applied), InfoBarSeverity.Success);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Report(L.T("SettingsSaveFailed"), InfoBarSeverity.Error);
        }
    }

    private async Task<bool> ConfirmAsync(string title, string message, string? primary = null)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = title,
            Content = message,
            PrimaryButtonText = primary ?? L.T("Remove"),
            CloseButtonText = L.T("Cancel"),
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    // ---- About ----

    private List<UIElement> About()
    {
        var version = UpdateService.Current;
        var info = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(new TextBlock { Text = "Tobira", Style = (Style)Application.Current.Resources["TitleLargeTextBlockStyle"] });
        info.Children.Add(new TextBlock { Text = L.T("AboutTagline"), Opacity = 0.7 });
        info.Children.Add(new TextBlock { Text = $"Tobira {version}", Opacity = 0.7 });

        var check = new Button { Content = L.T("CheckUpdates"), Margin = new Thickness(0, 8, 0, 0) };
        check.Click += CheckUpdates_Click;
        _updateStatus = new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = 0.7, Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };
        var updates = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        updates.Children.Add(check);
        updates.Children.Add(_updateStatus);
        info.Children.Add(updates);

        var identity = new Grid { ColumnSpacing = 20 };
        identity.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        identity.ColumnDefinitions.Add(new ColumnDefinition());
        identity.Children.Add(new Image
        {
            Width = 88,
            Height = 88,
            Source = new BitmapImage(new Uri("ms-appx:///Assets/Square150x150Logo.scale-200.png")),
        });
        Grid.SetColumn(info, 1);
        identity.Children.Add(info);

        return
        [
            SettingsUi.Card(SettingsUi.Block(identity)),
            SettingsUi.Card(SettingsUi.Row(L.T("AutoCheckUpdates"), SettingsUi.Toggle(_settings.AutoUpdateCheck, on => Save(() => _settings.AutoUpdateCheck = on)), L.T("AutoCheckUpdatesHelp"))),
        ];
    }

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        var updates = App.Services.GetRequiredService<UpdateService>();
        var result = await updates.CheckAsync();
        if (_updateStatus is null)
        {
            return;
        }

        _updateStatus.Text = result switch
        {
            UpdateCheckResult.UpToDate => L.T("UpdatesNone"),
            UpdateCheckResult.Available when updates.Available is { } found => L.F("UpdateAvailable", found.Version),
            _ => L.T("UpdatesUnknown"),
        };
        _updateStatus.Visibility = Visibility.Visible;
    }

    // ---- Shared ----

    private void Save(Action save)
    {
        try
        {
            save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Report(L.T("SettingsSaveFailed"), InfoBarSeverity.Error);
        }
    }

    private void Report(string message, InfoBarSeverity severity)
    {
        DataBar.Message = message;
        DataBar.Severity = severity;
        DataBar.IsOpen = true;
    }

    private static void Own(object picker)
    {
        if (App.MainWindow is { } window)
        {
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(window));
        }
    }
}
