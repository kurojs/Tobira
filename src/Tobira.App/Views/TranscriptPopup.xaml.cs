using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Tobira.Core;
using Tobira.Services;
using Tobira.ViewModels;
using Tobira.Views.Settings;
using Tobira.Views.Video;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.UI;

namespace Tobira.Views;

/// <summary>Always-on-top mini player with the synced transcript and its translation.</summary>
public sealed partial class TranscriptPopup : Window
{
    private static TranscriptPopup? _open;

    private readonly PlaybackService _playback = App.Services.GetRequiredService<PlaybackService>();
    private readonly Slider _barVolume;
    private CueFollower? _follower;

    /// <summary>Opens the popup, or closes it if it is already open.</summary>
    public static void Toggle(Slider barVolume)
    {
        if (_open is { } current)
        {
            current.Close();
            return;
        }

        _open = new TranscriptPopup(barVolume);
        _open.Activate();
    }

    private TranscriptPopup(Slider barVolume)
    {
        _barVolume = barVolume;
        ViewModel = App.Services.GetRequiredService<NowPlayingViewModel>();
        Player = App.Services.GetRequiredService<PlayerViewModel>();
        InitializeComponent();
        _titleDefault = TitleText.Foreground;
        _showDefault = ShowText.Foreground;
        TitleClip.SizeChanged += (_, _) =>
        {
            TitleClip.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, TitleClip.ActualWidth, TitleClip.ActualHeight) };
            DispatcherQueue.TryEnqueue(UpdateMarquee);
        };

        Title = "Tobira";
        AppWindow.SetIcon("Assets/AppIcon.ico");
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(DragArea);
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = true;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.SetBorderAndTitleBar(true, false);
        }

        var scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;
        var (width, height) = SavedSize(_sizedCompact);
        _ = height;
        AppWindow.Resize(new SizeInt32((int)(width * scale), (int)(height * scale)));
        AppWindow.Closing += (_, _) => SaveSize();

        Volume.Value = barVolume.Value;
        Volume.ValueChanged += (_, e) =>
        {
            _barVolume.Value = e.NewValue;
            UpdateVolumeIcon(e.NewValue);
        };
        _barVolume.ValueChanged += OnBarVolumeChanged;
        UpdateVolumeIcon(Volume.Value);
        VolumeFlyout.Opened += (_, _) => _menusOpen++;
        VolumeFlyout.Closed += (_, _) => _menusOpen = Math.Max(0, _menusOpen - 1);
        BuildTranslateMenu();

        _follower = new CueFollower(CueList, ViewModel, "popup");
        ViewModel.PropertyChanged += OnViewModelChanged;
        _playback.ModesChanged += OnModesChanged;
        _playback.VideoChanged += OnVideoChanged;
        VideoHost.Changed += OnHostChanged;
        UiState.CoverColorChanged += OnCoverChanged;
        Root.SizeChanged += (_, _) => Arrange();
        if (App.MainWindow is { } main)
        {
            main.Closed += OnMainClosed;
        }

        Closed += OnClosed;
        Watch();
        ApplyTheme();
        Sync();
    }

    public NowPlayingViewModel ViewModel { get; }

    public PlayerViewModel Player { get; }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);

    private void Sync()
    {
        ShuffleToggle.IsChecked = _playback.Shuffle;
        RepeatToggle.IsChecked = _playback.Repeat;
        var hasText = ViewModel.HasSubtitles && ViewModel.TranscriptEnabled;
        CueList.Visibility = hasText ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Visibility = hasText ? Visibility.Collapsed : Visibility.Visible;
        EmptyText.Text = L.T(ViewModel.TranscriptEnabled ? "NoSubtitlesHere" : "TranscriptionOffHelp");
        ErrorText.Text = ViewModel.TranslationError;
        ErrorText.Visibility = ViewModel.HasTranslationError ? Visibility.Visible : Visibility.Collapsed;
        RefreshTranslateMenu();
        ApplyMode();
        ApplyTheme();
        Arrange();
    }

    // ---- Volume: the button mutes, the wheel adjusts, a right click opens the slider ----

    private static double _volumeBeforeMute = 100;

    private static string VolumeGlyph(double volume) =>
        volume <= 0 ? "\uE74F" : volume < 34 ? "\uE993" : volume < 67 ? "\uE994" : "\uE767";

    private void UpdateVolumeIcon(double volume) => VolumeIcon.Glyph = VolumeGlyph(volume);

    private void OnBarVolumeChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        // The bar in the main window also changes the volume; keep the slider and the icon in step.
        DispatcherQueue.TryEnqueue(() =>
        {
            Volume.Value = e.NewValue;
            UpdateVolumeIcon(e.NewValue);
        });
    }

    private void Mute_Click(object sender, RoutedEventArgs e)
    {
        if (Volume.Value > 0)
        {
            _volumeBeforeMute = Volume.Value;
            Volume.Value = 0;
        }
        else
        {
            Volume.Value = _volumeBeforeMute > 0 ? _volumeBeforeMute : 100;
        }
    }

    private void Volume_Wheel(object sender, PointerRoutedEventArgs e)
    {
        var delta = e.GetCurrentPoint((UIElement)sender).Properties.MouseWheelDelta;
        Volume.Value = Math.Clamp(Volume.Value + (delta > 0 ? 5 : -5), 0, 100);
        e.Handled = true;
    }

    // ---- Translation: toggle and target language from the hover buttons ----

    /// <summary>Open menus and flyouts keep the hover buttons visible even when the pointer is over the popup they open.</summary>
    private int _menusOpen;

    private ToggleMenuFlyoutItem? _translateToggle;
    private readonly List<RadioMenuFlyoutItem> _languageItems = new();

    private static string[] LanguageNames() =>
    [
        L.T("TranslateLanguageAuto"), "Espa\u00F1ol", "English", "\u65E5\u672C\u8A9E", "Portugu\u00EAs", "Fran\u00E7ais", "Deutsch",
        "Italiano", "\uD55C\uAD6D\uC5B4", "\u4E2D\u6587", "\u0420\u0443\u0441\u0441\u043A\u0438\u0439",
    ];

    private void BuildTranslateMenu()
    {
        var settings = UiState.Settings;
        _translateToggle = new ToggleMenuFlyoutItem { Text = L.T("PopupTranslate") };
        _translateToggle.Click += (_, _) => settings.TranslationEnabled = _translateToggle.IsChecked;
        TranslateMenu.Items.Add(_translateToggle);
        TranslateMenu.Items.Add(new MenuFlyoutSeparator());

        var names = LanguageNames();
        for (var i = 0; i < AppSettings.TranslationLanguages.Count; i++)
        {
            var code = AppSettings.TranslationLanguages[i];
            var item = new RadioMenuFlyoutItem { Text = names[i], GroupName = "translateTo", Tag = code };
            item.Click += (_, _) =>
            {
                // Picking a language also turns the translation on: that is what the person wants to see.
                settings.TranslationLanguage = code;
                settings.TranslationEnabled = true;
            };
            _languageItems.Add(item);
            TranslateMenu.Items.Add(item);
        }

        TranslateMenu.Opened += (_, _) => _menusOpen++;
        TranslateMenu.Closed += (_, _) => _menusOpen = Math.Max(0, _menusOpen - 1);
        RefreshTranslateMenu();
    }

    private void RefreshTranslateMenu()
    {
        if (_translateToggle is null)
        {
            return;
        }

        var settings = UiState.Settings;
        _translateToggle.IsChecked = settings.TranslationEnabled;
        foreach (var item in _languageItems)
        {
            item.IsChecked = (string?)item.Tag == settings.TranslationLanguage;
        }

        // A dimmed icon says the translation is off without opening the menu.
        TranslateIcon.Opacity = settings.TranslationEnabled ? 1 : 0.5;
    }

    private readonly Image _mediaCover = new() { Stretch = Stretch.Uniform };
    private VideoView? _mediaVideo;
    private Brush? _titleDefault;
    private Brush? _showDefault;
    private bool _hover;

    private static bool Compact => UiState.Settings.Text("popupCompact") == "on";

    /// <summary>The transcript is always shown, except in the compact card, which has none.</summary>
    private static bool LinesOn => !Compact;

    private bool _sizedCompact = Compact;

    private bool _partsCompact;

    /// <summary>Only the transcript is shown: no artwork, title or controls. The hover buttons stay, so it can be turned off.</summary>
    private static bool SubsOnly => !Compact && UiState.Settings.Text("popupSubsOnly") == "on";

    /// <summary>The visualizer depends only on its own setting: the subtitles-only button never hides it.</summary>
    private static bool VizOn => UiState.Settings.Text("popupViz") == "on";

    // What Settings chose for each block, before the subtitles-only button overrides it.
    private static string ChosenMedia => PopupArrangement.Pick(UiState.Settings.Text("popupMedia"), PopupArrangement.MediaOptions, "off");

    private static string ChosenTitle => PopupArrangement.Pick(UiState.Settings.Text("popupTitle"), PopupArrangement.TitleOptions, "top");

    private static string ChosenControls => PopupArrangement.Pick(UiState.Settings.Text("popupControls"), PopupArrangement.ControlsOptions, "bottom");

    /// <summary>Settings already leave no artwork, title or controls, so the window is subtitles-only by itself and the button has nothing to add.</summary>
    private static bool ConfiguredSubsOnly => !Compact && ChosenMedia == "off" && ChosenTitle == "off" && ChosenControls == "hidden";

    private static string VizPosition => PopupArrangement.Pick(UiState.Settings.Text("popupVizPos"), PopupArrangement.VizOptions, "bottom");

    private static string VizRotation => PopupArrangement.Pick(UiState.Settings.Text("popupVizRot"), PopupArrangement.VizRotations, "up");

    private static int TitleSize => int.TryParse(UiState.Settings.Text("popupTitleSize"), out var size) ? Math.Clamp(size, 10, 48) : 17;

    private static string MediaPosition => Compact ? "top" : SubsOnly ? "off" : ChosenMedia;

    private static string TitlePosition => Compact ? "side" : SubsOnly ? "off" : ChosenTitle;

    private static string ControlsPosition => Compact ? "bottom" : SubsOnly ? "hidden" : ChosenControls;

    private PopupBlocks Blocks() =>
        Compact ? PopupBlocks.Compact(Root.ActualWidth, Root.ActualHeight, TitleSize) : PopupBlocks.Compute(Root.ActualWidth, Root.ActualHeight, MediaPosition, TitlePosition, ControlsPosition, TitleSize, LinesOn, FitMedia);

    private static bool FitMedia => UiState.Settings.Text("popupFit") == "on";

    private IEnumerable<(FrameworkElement Element, BlockRect Rect, bool Shown)> Placed()
    {
        var blocks = Blocks();
        yield return (LinesBlock, blocks.Lines, LinesOn);
        yield return (MediaBlock, blocks.Media, MediaPosition != "off");
        yield return (TitleBlock, blocks.Title, TitlePosition != "off");
        yield return (ControlsBlock, blocks.Controls, ControlsPosition != "hidden");
        yield return (SeekBlock, blocks.Seek, Compact);
    }

    private static void Place(FrameworkElement element, BlockRect rect, double width, double height)
    {
        // Margins on a Grid, not Canvas coordinates: the Grid measures its children with the
        // window size, which is what lets the transcript list virtualize its rows.
        element.HorizontalAlignment = HorizontalAlignment.Left;
        element.VerticalAlignment = VerticalAlignment.Top;
        element.Margin = new Thickness(rect.X * width, rect.Y * height, 0, 0);
        element.Width = rect.W * width;
        element.Height = rect.H * height;
    }

    /// <summary>Puts every block where the arrangement chosen in Settings says, and the picture or the artwork inside the media block.</summary>
    private void Arrange()
    {
        var width = Root.ActualWidth;
        var height = Root.ActualHeight;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var top = 48.0;
        foreach (var block in Placed())
        {
            block.Element.Visibility = block.Shown ? Visibility.Visible : Visibility.Collapsed;
            Place(block.Element, block.Rect, width, height);
            if (block.Shown)
            {
                top = Math.Min(top, block.Rect.Y * height);
            }
        }

        // The window drag strip must not cover a block that sits at the very top.
        // With only the subtitles it stays a little taller, since there is no title to grab.
        DragArea.Height = Math.Max(SubsOnly ? 20 : 12, top);
        ApplyMedia();
        ApplyTitle();
        ApplyControls();
        ApplyVisualizer(width, height);
    }

    /// <summary>Font size, color, opacity and the show name line come from Settings > Floating window.</summary>
    private void ApplyTitle()
    {
        var size = TitleSize;
        TitleText.FontSize = size;
        TitleCopy.FontSize = size;
        var family = UiState.Settings.Text("popupTitleFont");
        var font = family.Length > 0 ? new FontFamily(family) : FontFamily.XamlAutoFontFamily;
        var weight = UiState.Settings.Text("popupTitleBold", "on") == "on" ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
        var style = UiState.Settings.Text("popupTitleItalic") == "on" ? Windows.UI.Text.FontStyle.Italic : Windows.UI.Text.FontStyle.Normal;
        foreach (var block in new[] { TitleText, TitleCopy })
        {
            block.FontFamily = font;
            block.FontStyle = style;
        }

        TitleText.FontWeight = weight;
        TitleCopy.FontWeight = weight;
        var custom = SubtitleStyle.Color("popupTitleColor") as SolidColorBrush;
        TitleText.Foreground = custom ?? _titleDefault;
        TitleCopy.Foreground = custom ?? _titleDefault;
        TitleBlock.Opacity = Math.Clamp(SubtitleStyle.Number("popupTitleOpacity", 100), 0, 100) / 100.0;
        ApplyShowName(size);
        StopMarquee();
        DispatcherQueue.TryEnqueue(UpdateMarquee);
    }

    /// <summary>The show name has its own look in Settings; its size follows the title until it is set.</summary>
    private void ApplyShowName(int titleSize)
    {
        var settings = UiState.Settings;
        ShowText.Visibility = settings.Text("popupTitleShow", "on") == "on" ? Visibility.Visible : Visibility.Collapsed;
        var chosen = SubtitleStyle.Number("popupShowSize", 0);
        ShowText.FontSize = chosen > 0 ? Math.Clamp(chosen, 8, 48) : DefaultShowSize(titleSize);
        var family = settings.Text("popupShowFont");
        ShowText.FontFamily = family.Length > 0 ? new FontFamily(family) : FontFamily.XamlAutoFontFamily;
        ShowText.FontWeight = settings.Text("popupShowBold") == "on" ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
        ShowText.FontStyle = settings.Text("popupShowItalic") == "on" ? Windows.UI.Text.FontStyle.Italic : Windows.UI.Text.FontStyle.Normal;
        ShowText.Foreground = SubtitleStyle.Color("popupShowColor") as SolidColorBrush ?? _showDefault;
        ShowText.Opacity = Math.Clamp(SubtitleStyle.Number("popupShowOpacity", 100), 0, 100) / 100.0;
    }

    /// <summary>The size the show name has until the person picks one: three quarters of the title.</summary>
    internal static int DefaultShowSize(int titleSize) => (int)Math.Max(9, Math.Round(titleSize * 0.75));

    private Storyboard? _marquee;

    private void StopMarquee()
    {
        _marquee?.Stop();
        _marquee = null;
        TitleShift.X = 0;
        TitleCopy.Visibility = Visibility.Collapsed;
    }

    /// <summary>
    /// The optional marquee (Settings > Floating window) only moves a title wider than its column: two copies
    /// of the text scroll left by one text width plus a gap, so the loop restarts seamlessly.
    /// </summary>
    private void UpdateMarquee()
    {
        StopMarquee();
        var (textAlign, horizontal) = (Compact ? "left" : UiState.Settings.Text("popupTitleAlign", "center")) switch
        {
            "left" => (TextAlignment.Left, HorizontalAlignment.Left),
            "right" => (TextAlignment.Right, HorizontalAlignment.Right),
            _ => (TextAlignment.Center, HorizontalAlignment.Center),
        };
        ShowText.TextAlignment = textAlign;
        TitleText.MaxWidth = double.PositiveInfinity;
        TitleText.TextAlignment = textAlign;
        TitleTrack.HorizontalAlignment = horizontal;
        TitleClip.UpdateLayout();
        var clip = TitleClip.ActualWidth;
        var text = TitleText.ActualWidth;
        var on = UiState.Settings.Text("popupTitleMarquee") == "on";
        const double gap = 48;
        if (!on || clip <= 0 || text <= clip)
        {
            TitleText.MaxWidth = clip > 0 ? clip : double.PositiveInfinity;
            return;
        }

        TitleText.MaxWidth = double.PositiveInfinity;
        TitleText.TextAlignment = TextAlignment.Left;
        TitleTrack.HorizontalAlignment = HorizontalAlignment.Left;
        TitleCopy.Visibility = Visibility.Visible;
        var span = text + gap;
        var move = new DoubleAnimation
        {
            From = 0,
            To = -span,
            Duration = new Duration(TimeSpan.FromSeconds(Math.Max(4, span / 45))),
            RepeatBehavior = RepeatBehavior.Forever,
        };
        Storyboard.SetTarget(move, TitleShift);
        Storyboard.SetTargetProperty(move, "X");
        _marquee = new Storyboard();
        _marquee.Children.Add(move);
        _marquee.Begin();
    }

    private void ApplyMedia()
    {
        if (MediaPosition == "off")
        {
            MediaHost.Child = null;
            ClaimVideo(false);
            return;
        }

        var video = _playback.VideoRequested && _playback.HasVideo && !VideoHost.Owned;
        var aspect = video ? _playback.VideoAspect : 1.0;
        var box = Blocks().Media;
        var width = Math.Max(1, Math.Min(box.W * Root.ActualWidth, box.H * Root.ActualHeight * aspect));
        MediaHost.Width = width;
        MediaHost.Height = width / aspect;
        _mediaCover.Source = ViewModel.Artwork;
        UIElement child = video ? _mediaVideo ??= new VideoView() : _mediaCover;
        if (!ReferenceEquals(MediaHost.Child, child))
        {
            MediaHost.Child = child;
        }

        ClaimVideo(video);
    }

    private void ApplyControls()
    {
        // The close and copy buttons only appear while the pointer is inside the window and take no room.
        Buttons.Visibility = _hover ? Visibility.Visible : Visibility.Collapsed;
        Buttons.IsHitTestVisible = _hover;
        ButtonsPill.Visibility = Buttons.Visibility;
        // Compact mode has no transcript, so only close and the mode button remain, at the top right.
        CopyButton.Visibility = Compact ? Visibility.Collapsed : Visibility.Visible;
        TranslateButton.Visibility = Compact ? Visibility.Collapsed : Visibility.Visible;
        // Already subtitles-only from Settings: the button would change nothing, so it is not offered.
        var showSubsOnly = !Compact && !ConfiguredSubsOnly;
        SubsOnlyButton.Visibility = showSubsOnly ? Visibility.Visible : Visibility.Collapsed;
        // Lit while only the subtitles are shown, so it is clear that this button brings the rest back.
        if (SubsOnly)
        {
            SubsOnlyButton.Background = (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
        }
        else
        {
            SubsOnlyButton.ClearValue(Control.BackgroundProperty);
        }

        ButtonsPill.Width = (Compact ? 2 : showSubsOnly ? 5 : 4) * 40;
        var side = Compact ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        ButtonsPill.HorizontalAlignment = side;
        Buttons.HorizontalAlignment = side;
        ButtonsPill.Margin = Compact ? new Thickness(0, 6, 6, 0) : new Thickness(6, 6, 0, 0);
        Buttons.Margin = Compact ? new Thickness(0, 10, 10, 0) : new Thickness(10, 10, 0, 0);
        var mode = ControlsPosition;
        var shown = mode != "hover" || _hover;
        ControlsBlock.Opacity = shown ? 1 : 0;
        ControlsBlock.IsHitTestVisible = shown;
        // Controls that appear over other blocks need something behind them: acrylic blurs the text underneath.
        ControlsBlock.Background = mode == "hover" ? (Brush)Root.Resources["GlassBlur"] : null;
    }

    private void ApplyVisualizer(double width, double height)
    {
        var look = UiState.VisualizerLook("popup");
        if (!VizOn)
        {
            // Through Apply, not by hand: the visualizer remembers what it was last given, and would
            // ignore the next "on" as unchanged, staying hidden and silent.
            Viz.Apply(false, look.Color, look.Style, look.Soft, look.Opacity);
            return;
        }

        Viz.Apply(true, look.Color, look.Style, look.Soft, look.Opacity);
        var zone = PopupBlocks.ComputeViz(height, VizPosition);
        var rotation = VizRotation;
        if (rotation is "left" or "right")
        {
            // On its side: laid out with width and height swapped, so the bars still grow along its height,
            // then turned around the middle of the zone so it ends up covering the same area.
            var zoneWidth = zone.W * width;
            var zoneHeight = zone.H * height;
            Viz.HorizontalAlignment = HorizontalAlignment.Left;
            Viz.VerticalAlignment = VerticalAlignment.Top;
            Viz.Width = zoneHeight;
            Viz.Height = zoneWidth;
            Viz.Margin = new Thickness((zone.X * width) + ((zoneWidth - zoneHeight) / 2), (zone.Y * height) + ((zoneHeight - zoneWidth) / 2), 0, 0);
        }
        else
        {
            Place(Viz, zone, width, height);
        }

        Viz.RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5);
        Viz.RenderTransform = rotation switch
        {
            "down" => new ScaleTransform { ScaleY = -1 },
            "right" => new RotateTransform { Angle = 90 },
            "left" => new RotateTransform { Angle = -90 },
            _ => null,
        };
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorPoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out CursorPoint point);

    /// <summary>XAML pointer events miss the drag strip and fire between children, so the cursor is asked directly.</summary>
    private void TrackHover()
    {
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(150);
        timer.Tick += (_, _) =>
        {
            if (!GetCursorPos(out var cursor))
            {
                return;
            }

            var origin = AppWindow.Position;
            var size = AppWindow.Size;
            var inside = cursor.X >= origin.X && cursor.X < origin.X + size.Width && cursor.Y >= origin.Y && cursor.Y < origin.Y + size.Height;
            // A menu or flyout can reach outside the window; its anchor must not vanish while it is open.
            inside |= _menusOpen > 0;
            if (inside != _hover)
            {
                _hover = inside;
                ApplyControls();
            }
        };
        timer.Start();
        Closed += (_, _) => timer.Stop();
    }

    private static void ClaimVideo(bool video)
    {
        if (VideoHost.PopupVideo != video)
        {
            VideoHost.PopupVideo = video;
            VideoHost.Raise();
        }
    }

    private void OnHostChanged() => DispatcherQueue.TryEnqueue(Arrange);

    private void OnCoverChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(Arrange);

    private void OnVideoChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(Arrange);

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is "HasSubtitles" or "TranscriptEnabled" or "TranslationError" or "HasTranslationError" or "AccentBrush" or "ShowFurigana" or "Artwork")
        {
            Sync();
        }
    }

    private void OnModesChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(Sync);

    private void OnMainClosed(object sender, WindowEventArgs args) => Close();

    private void OnClosed(object sender, WindowEventArgs args)
    {
        _open = null;
        _barVolume.ValueChanged -= OnBarVolumeChanged;
        ViewModel.PropertyChanged -= OnViewModelChanged;
        _follower?.Detach();
        _playback.ModesChanged -= OnModesChanged;
        _playback.VideoChanged -= OnVideoChanged;
        VideoHost.Changed -= OnHostChanged;
        UiState.CoverColorChanged -= OnCoverChanged;
        ClaimVideo(false);
        Viz.Stop();
        _marquee?.Stop();
        if (App.MainWindow is { } main)
        {
            main.Closed -= OnMainClosed;
        }

        ViewModel.Dispose();
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        SaveSize();
        Close();
    }

    private void SaveSize()
    {
        try
        {
            var scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;
            UiState.Settings.Put(_sizedCompact ? "popupCompactW" : "popupW", ((int)(AppWindow.Size.Width / scale)).ToString());
            UiState.Settings.Put(_sizedCompact ? "popupCompactH" : "popupH", ((int)(AppWindow.Size.Height / scale)).ToString());
        }
        catch (COMException)
        {
            // The window is already gone; its size cannot be read.
        }
    }

    /// <summary>The popup is configured in Settings; it only listens for changes there.</summary>
    private void Watch()
    {
        TrackHover();
        EventHandler changed = (_, _) => DispatcherQueue.TryEnqueue(Sync);
        UiState.Settings.Changed += changed;
        Closed += (_, _) => UiState.Settings.Changed -= changed;
    }

    private string _theme = string.Empty;
    private Storyboard? _drift;

    /// <summary>cover = artwork color, app = acrylic following the app theme, glow = moving light, minimal = plain.</summary>
    private void ApplyTheme()
    {
        var settings = UiState.Settings;
        var theme = settings.Text("popupTheme", "cover");
        var tone = (ViewModel.AccentBrush as SolidColorBrush)?.Color ?? Colors.SlateBlue;
        var key = string.Join('|', theme, tone, settings.BackdropOpacity,
            settings.Text("backdropTint"), settings.Text("popupColor"), settings.Text("popupOpacity"));
        if (key == _theme)
        {
            return;
        }

        _theme = key;
        _drift?.Stop();
        var kind = theme == "app" ? Services.Appearance.Backdrop : theme;
        var followsApp = theme is "app" or "mica" or "acrylic" or "solid" or "transparent";
        Root.RequestedTheme = !followsApp ? ElementTheme.Dark : Services.Appearance.Theme switch
        {
            "light" => ElementTheme.Light,
            "dark" => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };
        var dark = !followsApp || Services.Appearance.Theme == "dark" || (Services.Appearance.Theme != "light" && Application.Current.RequestedTheme == ApplicationTheme.Dark);
        var surface = dark ? Color.FromArgb(255, 32, 32, 32) : Color.FromArgb(255, 243, 243, 243);
        SystemBackdrop = kind switch
        {
            "mica" => new MicaBackdrop(),
            "acrylic" => new DesktopAcrylicBackdrop(),
            "transparent" or "custom" => new ClearBackdrop(),
            _ => null,
        };
        var custom = SubtitleStyle.Color("popupColor") is SolidColorBrush picked ? picked.Color : surface;
        var glass = theme == "custom" ? custom : settings.Text("backdropTint").Length > 0 ? UiState.Pick("backdropTint") : surface;
        (SystemBackdrop as ClearBackdrop)?.Update(theme == "custom" ? SubtitleStyle.Number("popupOpacity", 70) : settings.BackdropOpacity, glass, dark);
        Root.Background = SystemBackdrop is not null ? null : new SolidColorBrush(kind == "solid" ? surface : Color.FromArgb(255, 14, 17, 24));
        Wash.Opacity = SubtitleStyle.Number("popupOpacity", theme == "glow" ? 75 : 40) / 100.0;
        Wash.Background = theme switch
        {
            "cover" => ViewModel.AccentBrush,
            "glow" => Glow(tone),
            _ => null,
        };
    }

    private Brush Glow(Color tone)
    {
        var brush = new RadialGradientBrush { RadiusX = 0.8, RadiusY = 0.6 };
        brush.GradientStops.Add(new GradientStop { Color = tone, Offset = 0 });
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0, tone.R, tone.G, tone.B), Offset = 1 });
        var shift = new CompositeTransform();
        Wash.RenderTransform = shift;
        Wash.RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5);
        _drift = new Storyboard();
        foreach (var (property, from, to, seconds) in new[] { ("TranslateX", -120d, 120d, 9d), ("TranslateY", -90d, 90d, 13d), ("ScaleX", 1.1, 1.6, 11d) })
        {
            var move = new DoubleAnimation { From = from, To = to, Duration = new Duration(TimeSpan.FromSeconds(seconds)), AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever };
            Storyboard.SetTarget(move, shift);
            Storyboard.SetTargetProperty(move, property);
            _drift.Children.Add(move);
        }

        _drift.Begin();
        return brush;
    }

    private static (int Width, int Height) SavedSize(bool compact)
    {
        var prefix = compact ? "popupCompact" : "popup";
        return (
            int.TryParse(UiState.Settings.Text(prefix + "W"), out var w) ? w : compact ? 460 : 600,
            int.TryParse(UiState.Settings.Text(prefix + "H"), out var h) ? h : compact ? 150 : 540);
    }

    /// <summary>Switching between the full window and the compact card swaps the window size and moves the progress bar.</summary>
    private void ApplyMode()
    {
        var compact = Compact;
        if (compact != _sizedCompact)
        {
            SaveSize();
            _sizedCompact = compact;
            var scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;
            var (width, height) = SavedSize(compact);
            AppWindow.Resize(new SizeInt32((int)(width * scale), (int)(height * scale)));
        }

        ApplyParts();
    }

    /// <summary>In the compact card the slider and the two times form one row across the bottom; otherwise they sit above the buttons.</summary>
    private void ApplyParts()
    {
        if (Compact == _partsCompact)
        {
            return;
        }

        _partsCompact = Compact;
        if (Compact)
        {
            ControlsStack.Children.Remove(SeekSlider);
            ControlsStack.Children.Remove(TimesGrid);
            TimesGrid.Children.Remove(PosText);
            TimesGrid.Children.Remove(DurText);
            Grid.SetColumn(PosText, 0);
            Grid.SetColumn(SeekSlider, 1);
            Grid.SetColumn(DurText, 2);
            PosText.VerticalAlignment = VerticalAlignment.Center;
            DurText.VerticalAlignment = VerticalAlignment.Center;
            SeekRow.Children.Add(PosText);
            SeekRow.Children.Add(SeekSlider);
            SeekRow.Children.Add(DurText);
            ControlsView.HorizontalAlignment = HorizontalAlignment.Left;
            ControlsView.VerticalAlignment = VerticalAlignment.Center;
        }
        else
        {
            SeekRow.Children.Clear();
            Grid.SetColumn(PosText, 0);
            Grid.SetColumn(DurText, 0);
            Grid.SetColumn(SeekSlider, 0);
            PosText.VerticalAlignment = VerticalAlignment.Stretch;
            DurText.VerticalAlignment = VerticalAlignment.Stretch;
            TimesGrid.Children.Add(PosText);
            TimesGrid.Children.Add(DurText);
            ControlsStack.Children.Insert(0, TimesGrid);
            ControlsStack.Children.Insert(0, SeekSlider);
            ControlsView.HorizontalAlignment = HorizontalAlignment.Stretch;
            ControlsView.VerticalAlignment = VerticalAlignment.Stretch;
        }
    }

    private void Mode_Click(object sender, RoutedEventArgs e) => UiState.Settings.Put("popupCompact", Compact ? "off" : "on");

    private void SubsOnly_Click(object sender, RoutedEventArgs e) => UiState.Settings.Put("popupSubsOnly", SubsOnly ? "off" : "on");


    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Cues.FirstOrDefault(c => c.IsActive) is not { } cue)
        {
            return;
        }

        var data = new DataPackage();
        data.SetText(cue.HasTranslation ? cue.Text + Environment.NewLine + cue.Translation : cue.Text);
        try
        {
            Clipboard.SetContent(data);
        }
        catch (COMException)
        {
            // Another app is holding the clipboard; the next click retries.
        }
    }

    private void Cue_Click(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is CueItem cue && _follower is { ClickSuppressed: false })
        {
            _follower.Resume();
            ViewModel.SeekTo(cue.Start);
        }
    }

    private void Seek_Pressed(object sender, PointerRoutedEventArgs e) => Player.IsSeeking = true;

    private void Seek_Released(object sender, PointerRoutedEventArgs e)
    {
        if (sender is Slider slider)
        {
            Player.SeekFromSlider(slider.Value);
        }
    }

    private void Shuffle_Click(object sender, RoutedEventArgs e) => _playback.SetShuffle(ShuffleToggle.IsChecked == true);

    private void Repeat_Click(object sender, RoutedEventArgs e) => _playback.Repeat = RepeatToggle.IsChecked == true;

    private async void PlayPause_Click(object sender, RoutedEventArgs e) => await Player.TogglePlayPauseAsync();

    private async void Next_Click(object sender, RoutedEventArgs e) => await Player.NextAsync();

    private async void Previous_Click(object sender, RoutedEventArgs e) => await Player.PreviousAsync();
}
