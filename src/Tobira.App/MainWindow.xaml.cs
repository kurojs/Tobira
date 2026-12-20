using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Tobira.Core;
using Tobira.Core.Library;
using Tobira.Pages;
using Tobira.Services;
using Tobira.ViewModels;
using Windows.System;
using Windows.UI;

namespace Tobira;

public sealed partial class MainWindow : Window
{
    private readonly PlaybackService _playback;
    private readonly AppSettings _settings;
    private string? _backdrop;
    private bool _panelOpen;
    private readonly PlayerViewModel _playerViewModel;

    public MainWindow()
    {
        _playback = App.Services.GetRequiredService<PlaybackService>();
        _playerViewModel = App.Services.GetRequiredService<PlayerViewModel>();

        InitializeComponent();
        _thumbnails = new Services.ThumbnailControls(WinRT.Interop.WindowNative.GetWindowHandle(this), App.Services.GetRequiredService<Services.PlaybackService>());
        NavFrame.Navigated += Frame_Navigated;

        _tray = new Services.TrayIcon(this, WinRT.Interop.WindowNative.GetWindowHandle(this), _playback, App.Services.GetRequiredService<AppSettings>());
        AppWindow.Closing += (_, e) =>
        {
            if (_tray.HideOnClose)
            {
                // Keep playing from the tray instead of closing.
                e.Cancel = true;
                AppWindow.Hide();
            }
        };
        Closed += OnClosed;
        _panelOpen = Side.WasOpen;
        DispatcherQueue.TryEnqueue(async () =>
        {
            ShowSidePanel();
            await _playback.RestoreAsync();
        });
        Side.SizeChanged += (_, _) => ReservePanelColumn();
        Player.OpenNowPlayingRequested += OnOpenNowPlayingRequested;
        Side.CloseRequested += (_, _) => SetPanelOpen(false);
        Side.ShowRequested += (_, id) => NavFrame.Navigate(typeof(ShowDetailPage), new LibraryShow { CollectionId = id, Title = string.Empty });

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        AppWindow.SetIcon("Assets/AppIcon.ico");
        AppWindow.Title = "Tobira";

        _settings = App.Services.GetRequiredService<AppSettings>();
        // Several keys can change in a burst (a slider drag, a color picker); apply once when it settles.
        var settle = DispatcherQueue.CreateTimer();
        settle.Interval = TimeSpan.FromMilliseconds(120);
        settle.IsRepeating = false;
        settle.Tick += (_, _) =>
        {
            ApplyAppearance();
            ApplyScale();
            ApplyZones();
        };
        _settings.Changed += (_, _) => DispatcherQueue.TryEnqueue(() => { settle.Stop(); settle.Start(); });
        ApplyAppearance();
        ApplyScale();
        AddShortcuts();
        InitShellSettings();
        InitUpdates();
        AddVideoScreen();
        ApplyZones();

        // No back button in the title bar: Alt+Left and the mouse back button go back instead.
        ((UIElement)Content).AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) =>
        {
            if (e.GetCurrentPoint(null).Properties.IsXButton1Pressed)
            {
                e.Handled = true;
                GoBack();
            }
        }), true);

        _ = App.Services.GetRequiredService<FeedUpdater>().RefreshAsync();

        // Selecting the item navigates to Home.
        NavView.SelectedItem = NavView.MenuItems[1];
    }

    /// <summary>Applies theme and window material; a solid color replaces materials the system lacks.</summary>
    private void ApplyAppearance()
    {
        if (Content is not Grid root)
        {
            return;
        }

        root.RequestedTheme = Appearance.Theme switch
        {
            "light" => ElementTheme.Light,
            "dark" => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };
        var dark = root.ActualTheme == ElementTheme.Dark;
        AppWindow.TitleBar.PreferredTheme = Appearance.Theme switch
        {
            "light" => TitleBarTheme.Light,
            "dark" => TitleBarTheme.Dark,
            _ => TitleBarTheme.UseDefaultAppMode,
        };

        var backdrop = Appearance.Backdrop switch
        {
            "transparent" => "transparent",
            "mica" when MicaController.IsSupported() => "mica",
            "acrylic" when DesktopAcrylicController.IsSupported() => "acrylic",
            _ => "solid",
        };
        if (backdrop != _backdrop)
        {
            _backdrop = backdrop;
            SystemBackdrop = backdrop switch
            {
                "mica" => new MicaBackdrop(),
                "acrylic" => new DesktopAcrylicBackdrop(),
                "transparent" => new ClearBackdrop(),
                _ => null,
            };
        }

        var tint = dark ? Color.FromArgb(255, 32, 32, 32) : Color.FromArgb(255, 243, 243, 243);
        var glass = _settings.Text("backdropTint").Length > 0
            ? UiState.Pick("backdropTint")
            : dark ? Color.FromArgb(255, 0, 0, 0) : tint;
        (SystemBackdrop as ClearBackdrop)?.Update(_settings.BackdropOpacity, glass, dark);
        root.Background = backdrop == "solid" ? new SolidColorBrush(tint) : null;
    }

    private void AddShortcuts()
    {
        void Add(VirtualKey key, Action action)
        {
            var accelerator = new KeyboardAccelerator { Key = key, Modifiers = VirtualKeyModifiers.Control };
            accelerator.Invoked += (_, e) =>
            {
                e.Handled = true;
                action();
            };
            Content.KeyboardAccelerators.Add(accelerator);
        }

        Add(VirtualKey.P, () => _ = _playback.TogglePlayPauseAsync());
        Add(VirtualKey.J, () => _playback.Skip(-_playback.SkipSeconds));
        Add(VirtualKey.L, () => _playback.Skip(_playback.SkipSeconds));
        Add(VirtualKey.F, () => NavView.SelectedItem = NavView.MenuItems[0]);
        var escape = new KeyboardAccelerator { Key = VirtualKey.Escape };
        escape.Invoked += (_, e) =>
        {
            if (_videoScreen.IsOpen)
            {
                e.Handled = true;
                _videoScreen.Close();
            }
            else if (NowPlayingOverlay.Visibility == Visibility.Visible)
            {
                e.Handled = true;
                HideNowPlaying();
            }
        };
        Content.KeyboardAccelerators.Add(escape);
        var back = new KeyboardAccelerator { Key = VirtualKey.Left, Modifiers = VirtualKeyModifiers.Menu };
        back.Invoked += (_, e) =>
        {
            e.Handled = true;
            GoBack();
        };
        Content.KeyboardAccelerators.Add(back);
        var forwardKey = new KeyboardAccelerator { Key = VirtualKey.Right, Modifiers = VirtualKeyModifiers.Menu };
        forwardKey.Invoked += (_, e) =>
        {
            e.Handled = true;
            GoForward();
        };
        Content.KeyboardAccelerators.Add(forwardKey);
        var reloadKey = new KeyboardAccelerator { Key = VirtualKey.F5 };
        reloadKey.Invoked += (_, e) =>
        {
            e.Handled = true;
            Reload();
        };
        Content.KeyboardAccelerators.Add(reloadKey);
        Content.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
    }
    private readonly Views.Video.VideoScreen _videoScreen = new();

    /// <summary>The player bar's volume, which it also remembers; video controls share it.</summary>
    internal double PlayerVolume { get => Player.Volume; set => Player.Volume = value; }

    private void AddVideoScreen()
    {
        Grid.SetRowSpan(_videoScreen, 2);
        ((Grid)Content).Children.Add(_videoScreen);
        _videoScreen.ReadVolume = () => PlayerVolume;
        _videoScreen.WriteVolume = value => PlayerVolume = value;
        _videoScreen.Closed += (_, _) =>
        {
            AppTitleBar.Visibility = Visibility.Visible;
            SetTitleBar(AppTitleBar);
            ApplyAppearance();
        };
    }

    /// <summary>Loads the video version if needed and covers the window with it.</summary>
    /// <summary>Leaves the video for the colors and fonts of its subtitles.</summary>
    internal void OpenSubtitleSettings(string scope)
    {
        Views.Video.VideoHost.CloseScreen?.Invoke();
        SettingsPage.SelectSubtitleTab(scope);
        NavFrame.Navigate(typeof(SettingsPage));
        Activate();
    }

    internal async Task OpenVideoAsync(bool fullScreen = false)
    {
        await _playback.SetVideoRequestedAsync(true);
        if (!_playback.CanShowVideo)
        {
            return;
        }

        AppTitleBar.Visibility = Visibility.Collapsed;
        AppWindow.TitleBar.PreferredTheme = TitleBarTheme.Dark;
        SetTitleBar(_videoScreen.DragArea);
        _videoScreen.Open(fullScreen);
    }

    private const double OverlayBelowWidth = 860;

    private void ScaleRoot_SizeChanged(object sender, SizeChangedEventArgs e) => ApplyScale();

    /// <summary>
    /// Scales everything under the title bar. The content is laid out at (size / scale) and then
    /// drawn magnified, so pages reflow as if the window were smaller or larger. Menus and dialogs
    /// are outside this tree and keep their normal size.
    /// </summary>
    private void ApplyScale()
    {
        var scale = _settings.UiScale / 100.0;
        SizeTitleButtons(scale);
        if (scale == 1.0)
        {
            ScaleHost.RenderTransform = null;
            ScaleHost.ClearValue(FrameworkElement.WidthProperty);
            ScaleHost.ClearValue(FrameworkElement.HeightProperty);
            ScaleHost.HorizontalAlignment = HorizontalAlignment.Stretch;
            ScaleHost.VerticalAlignment = VerticalAlignment.Stretch;
            return;
        }

        ScaleHost.HorizontalAlignment = HorizontalAlignment.Left;
        ScaleHost.VerticalAlignment = VerticalAlignment.Top;
        ScaleHost.Width = Math.Max(0, ScaleRoot.ActualWidth / scale);
        ScaleHost.Height = Math.Max(0, ScaleRoot.ActualHeight / scale);
        ScaleHost.RenderTransform = new ScaleTransform { ScaleX = scale, ScaleY = scale };
    }

    /// <summary>The title bar is outside the scaled tree; its buttons follow the scale so they match the sidebar items.</summary>
    private void SizeTitleButtons(double scale)
    {
        TitleRow.Height = new GridLength(Math.Max(48, (36 * scale) + 8));
        NavButtons.Margin = new Thickness(4 * scale, 0, 4 * scale, 0);
        foreach (var button in NavButtons.Children.OfType<Button>())
        {
            button.Width = 40 * scale;
            button.Height = 36 * scale;
            if (button.Content is FontIcon icon)
            {
                icon.FontSize = 16 * scale;
            }
        }
    }

    private void SetPanelOpen(bool open)
    {
        _panelOpen = open;
        ShowSidePanel();
        Side.SaveState(open);
    }

    private void Panel_Click(object sender, RoutedEventArgs e) => TogglePanel();

    /// <summary>Shows or hides the right panel on the tab used last (the transcript the first time).</summary>
    private void TogglePanel()
    {
        if (!_settings.SidePanelEnabled)
        {
            return;
        }

        SetPanelOpen(!_panelOpen);
    }

    /// <summary>Turns whole zones on or off from Settings (right panel, study tools).</summary>
    private void ApplyZones()
    {
        ActivityItem.Visibility = _settings.ActivitySectionEnabled ? Visibility.Visible : Visibility.Collapsed;
        ShowSidePanel();
    }

    private void ShowSidePanel()
    {
        var open = _settings.SidePanelEnabled && _panelOpen && NowPlayingOverlay.Visibility != Visibility.Visible;
        Side.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        PanelButton.Visibility = _settings.SidePanelEnabled && NowPlayingOverlay.Visibility != Visibility.Visible
            ? Visibility.Visible : Visibility.Collapsed;
        if (open)
        {
            Side.Refresh();
        }

        ReservePanelColumn();

    }

    /// <summary>In narrow windows the panel covers the page instead of squeezing it.</summary>
    private void Body_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var overlay = e.NewSize.Width < OverlayBelowWidth;
        Side.SetOverlay(overlay);
        Grid.SetColumn(Side, overlay ? 0 : 1);
        Grid.SetColumnSpan(Side, overlay ? 2 : 1);
        _panelOverlay = overlay;
        ReservePanelColumn();
    }

    private bool _panelOverlay;

    /// <summary>A docked panel takes exactly its own width from the page; an Auto column left the page too wide.</summary>
    private void ReservePanelColumn()
    {
        var width = Side.Visibility == Visibility.Visible && !_panelOverlay ? Side.Width : 0;
        if (PanelColumn.Width.Value != width)
        {
            PanelColumn.Width = new GridLength(width);
        }
    }

    private void OnOpenNowPlayingRequested(object? sender, EventArgs e)
    {
        if (NowPlayingFrame.Content is null)
        {
            NowPlayingFrame.Navigate(typeof(NowPlayingPage));
        }

        NowPlayingOverlay.Visibility = Visibility.Visible;
        NavView.Visibility = Visibility.Collapsed;
        Player.Visibility = Visibility.Collapsed;
        ApplyVisualizer();
        ShowSidePanel();
        UpdateHistoryButtons();
    }

    internal void HideNowPlaying()
    {
        NowPlayingOverlay.Visibility = Visibility.Collapsed;
        NavView.Visibility = Visibility.Visible;
        Player.Visibility = Visibility.Visible;
        ApplyVisualizer();
        ShowSidePanel();
        UpdateHistoryButtons();
    }

    private object? _pageParameter;
    private bool _syncingMenu;

    private void Frame_Navigated(object sender, Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        _pageParameter = e.Parameter;
        var tag = e.SourcePageType == typeof(BrowsePage) ? $"browse:{e.Parameter}"
            : e.SourcePageType == typeof(LibraryPage) ? $"library:{e.Parameter}"
            : e.SourcePageType == typeof(DiscoverPage) ? "search"
            : e.SourcePageType == typeof(SettingsPage) ? "settings"
            : e.SourcePageType == typeof(ActivityPage) ? "activity"
            : null;
        var item = NavView.MenuItems.Concat(NavView.FooterMenuItems).OfType<NavigationViewItem>()
            .FirstOrDefault(i => (string?)i.Tag == tag);
        if (item is not null && !ReferenceEquals(NavView.SelectedItem, item))
        {
            _syncingMenu = true;
            NavView.SelectedItem = item;
            _syncingMenu = false;
        }

        UpdateHistoryButtons();
    }

    private void UpdateHistoryButtons()
    {
        var playing = NowPlayingOverlay.Visibility == Visibility.Visible;
        BackButton.IsEnabled = playing || NavFrame.CanGoBack;
        ForwardButton.IsEnabled = !playing && NavFrame.CanGoForward;
    }

    private void Back_Click(object sender, RoutedEventArgs e) => GoBack();

    private void Forward_Click(object sender, RoutedEventArgs e) => GoForward();

    private void Reload_Click(object sender, RoutedEventArgs e) => Reload();

    private void GoForward()
    {
        if (NowPlayingOverlay.Visibility != Visibility.Visible && NavFrame.CanGoForward)
        {
            NavFrame.GoForward();
        }
    }

    /// <summary>Builds the current page again, without adding a history entry.</summary>
    private void Reload()
    {
        if (NowPlayingOverlay.Visibility == Visibility.Visible || NavFrame.CurrentSourcePageType is not { } page)
        {
            return;
        }

        var forward = NavFrame.ForwardStack.ToList();
        NavFrame.Navigate(page, _pageParameter, new Microsoft.UI.Xaml.Media.Animation.SuppressNavigationTransitionInfo());
        NavFrame.BackStack.RemoveAt(NavFrame.BackStack.Count - 1);
        foreach (var entry in forward)
        {
            NavFrame.ForwardStack.Add(entry);
        }

        UpdateHistoryButtons();
    }

    private void GoBack()
    {
        if (NowPlayingOverlay.Visibility == Visibility.Visible)
        {
            HideNowPlaying();
            return;
        }

        if (NavFrame.CanGoBack)
        {
            NavFrame.GoBack();
        }
    }

    private void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_syncingMenu || args.SelectedItem is not NavigationViewItem item)
        {
            return;
        }

        if (item.Tag is string tag && tag.StartsWith("library:", StringComparison.Ordinal))
        {
            NavFrame.Navigate(typeof(LibraryPage), tag["library:".Length..]);
            return;
        }

        if (item.Tag is string browse && browse.StartsWith("browse:", StringComparison.Ordinal))
        {
            NavFrame.Navigate(typeof(BrowsePage), browse["browse:".Length..]);
            return;
        }

        var pageType = item.Tag switch
        {
            "search" => typeof(DiscoverPage),
            "settings" => typeof(SettingsPage),
            "activity" => typeof(ActivityPage),
            _ => null,
        };

        if (pageType is not null && NavFrame.CurrentSourcePageType != pageType)
        {
            NavFrame.Navigate(pageType);
        }
    }

    /// <summary>Saves the playback position before the window closes.</summary>
    private readonly Services.ThumbnailControls _thumbnails;

    private readonly Services.TrayIcon _tray;

    private async void OnClosed(object sender, WindowEventArgs args)
    {
        _thumbnails.Dispose();
        _tray.Dispose();
        try
        {
            await _playback.FlushAsync();
        }
        finally
        {
            _playerViewModel.Dispose();
            _playback.Dispose();
        }
    }
}
