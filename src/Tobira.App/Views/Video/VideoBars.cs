using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Tobira.ViewModels;
using Tobira.Views.Settings;
using Windows.Foundation;
using Windows.UI;

namespace Tobira.Views.Video;

/// <summary>What the controls offer; a null action leaves its button out.</summary>
internal sealed class VideoBarActions
{
    /// <summary>"video" for the screen, "pip" for the floating window: where its settings live.</summary>
    public string Scope { get; init; } = "video";

    /// <summary>Top left: leaves this view for where the person came from.</summary>
    public required Action Back { get; init; }

    public string BackGlyph { get; init; } = "\uE72B";

    public string BackKey { get; init; } = "Back";

    public Action? Pip { get; init; }

    public Action? Minimize { get; init; }

    public Action? Close { get; init; }

    public Action? Full { get; init; }

    /// <summary>Room kept at the top right for the window's caption buttons.</summary>
    public double ReserveRight { get; init; }
}

/// <summary>
/// Controls over a picture: square buttons at the top and a floating panel at the bottom.
/// Their glass is painted by the picture, see <see cref="Panes"/>.
/// </summary>
internal sealed partial class VideoBar : UserControl
{
    private const double Edge = 14;
    private const double Square = 40;
    private const float Corner = 8;

    private static readonly SolidColorBrush Clear = new(Microsoft.UI.Colors.Transparent);

    private readonly PlayerViewModel _player = App.Services.GetRequiredService<PlayerViewModel>();
    private readonly Grid _top = new() { VerticalAlignment = VerticalAlignment.Top, OpacityTransition = new ScalarTransition() };
    private readonly StackPanel _corner = new() { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly VideoPanel _panel;
    private readonly Button _backButton;
    private readonly string _scope;
    private bool _docked;
    private int _over;
    private bool _started;

    public VideoBar(VideoBarActions a)
    {
        Skin = new VideoSkin(a.Scope);
        _scope = a.Scope;
        RequestedTheme = ElementTheme.Dark;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        var root = new Grid();
        Content = root;

        var corners = new[] { a.Pip, a.Minimize, a.Close }.Count(static x => x is not null);
        var cornerWidth = (corners * (Square + 8)) + Edge;
        DragArea.Height = 48;
        DragArea.VerticalAlignment = VerticalAlignment.Top;
        DragArea.Margin = new Thickness(Square + (2 * Edge), 0, Math.Max(a.ReserveRight, cornerWidth), 0);
        root.Children.Add(DragArea);

        _backButton = SquareButton(a.BackGlyph, a.BackKey, a.Back);
        _backButton.HorizontalAlignment = HorizontalAlignment.Left;
        _backButton.VerticalAlignment = VerticalAlignment.Top;
        _backButton.Margin = new Thickness(Edge);

        void Add(string glyph, string key, Action? action)
        {
            if (action is not null)
            {
                _corner.Children.Add(SquareButton(glyph, key, action));
            }
        }

        Add("\uE8A7", "VideoPip", a.Pip);
        Add("\uE921", "VideoMinimize", a.Minimize);
        Add("\uE8BB", "Close", a.Close);
        _corner.Margin = new Thickness(Edge);
        _corner.VerticalAlignment = VerticalAlignment.Top;
        _top.Children.Add(_backButton);
        _top.Children.Add(_corner);
        root.Children.Add(_top);

        _panel = new VideoPanel(a, Skin, () => ReadVolume, () => WriteVolume) { OpacityTransition = new ScalarTransition() };
        Over(_panel);
        root.Children.Add(_panel);
        _panel.SizeChanged += (_, _) =>
        {
            if (_docked)
            {
                DockChanged?.Invoke();
            }
        };
        Place(false);

        SizeChanged += (_, e) => _panel.SetCompact(e.NewSize.Height < 300);

        // The panel follows the chosen theme, light or dark, and so do the square buttons.
        Skin.Changed += () =>
        {
            _panel.RequestedTheme = _top.RequestedTheme = Skin.Theme;
            if (_docked)
            {
                _panel.Background = Skin.Surface;
            }
        };
        Skin.Apply();
    }

    /// <summary>Height of the strip under the picture; 0 while the panel floats over it.</summary>
    public double DockHeight => _docked ? _panel.ActualHeight : 0;

    public event Action? DockChanged;

    public VideoSkin Skin { get; }

    /// <summary>The empty top strip that moves the window when it is the title bar.</summary>
    public Border DragArea { get; } = new() { Background = Clear };

    public Func<double>? ReadVolume { get; set; }

    public Action<double>? WriteVolume { get; set; }

    /// <summary>The pointer is on a control, a menu is open or the progress is being dragged: do not hide.</summary>
    public bool Busy => _over > 0 || _panel.MenuOpen || _player.IsSeeking;

    /// <summary>Height taken from the bottom edge, for whatever has to sit above the panel.</summary>
    public double ControlsHeight => !_docked && _panel.Opacity > 0 && _panel.ActualHeight > 0 ? _panel.ActualHeight + Edge + 8 : 0;

    /// <summary>Space taken at the top by the window's caption buttons; the right hand buttons sit below them.</summary>
    public void SetTopInset(double inset) => _corner.Margin = new Thickness(Edge, Edge + inset, Edge, Edge);

    public void SetFullScreen(bool full) => _panel.SetFullScreen(full);

    public void SetShown(bool shown)
    {
        _top.Opacity = shown ? 1 : 0;
        _top.IsHitTestVisible = shown;
        _panel.Opacity = shown || _docked ? 1 : 0;
        _panel.IsHitTestVisible = shown || _docked;
        if (!shown)
        {
            _over = 0;
        }
    }

    /// <summary>Where the picture should paint frosted glass, in <paramref name="relativeTo"/> coordinates.</summary>
    public IReadOnlyList<(Rect Bounds, float Radius, GlassStyle Style)> Panes(UIElement relativeTo)
    {
        var panes = new List<(Rect Bounds, float Radius, GlassStyle Style)>();

        void AddPane(FrameworkElement element)
        {
            if (element.ActualWidth > 0)
            {
                var bounds = element.TransformToVisual(relativeTo).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));
                panes.Add((bounds, Corner, Skin.Glass));
            }
        }

        if (!_docked && _panel.Opacity > 0)
        {
            AddPane(_panel);
        }

        if (_top.Opacity > 0)
        {
            AddPane(_backButton);
            foreach (var button in _corner.Children.OfType<FrameworkElement>())
            {
                AddPane(button);
            }
        }

        return panes;
    }

    public void FocusPlay() => _panel.FocusPlay();

    public void Start()
    {
        if (_started)
        {
            return;
        }

        _started = true;
        _player.PropertyChanged += OnPlayer;
        UiState.Settings.Changed += OnSettings;
        UiState.CoverColorChanged += OnSettings;
        Refresh();
    }

    public void Stop()
    {
        if (!_started)
        {
            return;
        }

        _started = false;
        _player.PropertyChanged -= OnPlayer;
        UiState.Settings.Changed -= OnSettings;
        UiState.CoverColorChanged -= OnSettings;
    }

    private void Refresh()
    {
        Skin.Apply();
        var docked = SubtitleStyle.Text(_scope + "Controls", "inside") == "outside";
        if (docked != _docked)
        {
            Place(docked);
            DockChanged?.Invoke();
        }

        _panel.Refresh();
    }

    private void Place(bool docked)
    {
        _docked = docked;
        _panel.Margin = new Thickness(docked ? 0 : Edge);
        _panel.CornerRadius = new CornerRadius(docked ? 0 : Corner);
        _panel.Background = docked ? Skin.Surface : Clear;
        if (docked)
        {
            _panel.Opacity = 1;
            _panel.IsHitTestVisible = true;
        }
    }

    private Button SquareButton(string glyph, string tipKey, Action click)
    {
        var button = new Button
        {
            Content = new FontIcon { Glyph = glyph, FontSize = 16 },
            Width = Square,
            Height = Square,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(Corner),
            BorderThickness = new Thickness(0),
        };
        var over = new SolidColorBrush(Color.FromArgb(60, 128, 128, 128));
        button.Background = Clear;
        button.Resources["ButtonBackground"] = Clear;
        button.Resources["ButtonBackgroundPointerOver"] = over;
        button.Resources["ButtonBackgroundPressed"] = over;
        VideoSkin.SetName(button, L.T(tipKey));
        button.Click += (_, _) => click();
        Over(button);
        return button;
    }

    private void Over(UIElement element)
    {
        element.PointerEntered += (_, _) => _over++;
        element.PointerExited += (_, _) => _over = Math.Max(0, _over - 1);
    }

    private void OnPlayer(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => DispatcherQueue.TryEnqueue(_panel.Sync);

    private void OnSettings(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(Refresh);
}
