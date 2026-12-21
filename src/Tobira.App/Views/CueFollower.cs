using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Tobira.ViewModels;
using Tobira.Views.Settings;

namespace Tobira.Views;

/// <summary>
/// Keeps the spoken line of a transcript list in view. The same rules for the side panel, Now Playing and the floating window:
/// it follows when the line changes, when the list appears or resizes, and when the transcript finishes loading.
/// Scrolling with the wheel pauses it for a few seconds; clicking a line to seek does not.
/// </summary>
internal sealed class CueFollower
{
    private const int PauseSeconds = 4;

    private readonly ListView _list;
    private readonly NowPlayingViewModel _model;
    private readonly string _scope;
    private readonly DispatcherQueueTimer _resume;
    private ScrollViewer? _scroller;
    private DateTime _pausedUntil;
    private bool _scheduled;

    public CueFollower(ListView list, NowPlayingViewModel model, string scope)
    {
        _list = list;
        _model = model;
        _scope = scope;
        _resume = list.DispatcherQueue.CreateTimer();
        _resume.IsRepeating = false;
        _resume.Tick += (_, _) => Refresh();

        // The list scrolls itself; nothing around it should jump when the spoken line moves.
        list.BringIntoViewRequested += (_, e) => e.Handled = true;
        list.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler((_, _) => Pause()), true);
        list.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnPressed), true);
        list.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(OnReleased), true);
        list.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler((_, _) => Pause()), true);
        list.Loaded += (_, _) => Refresh();
        list.SizeChanged += (_, _) => Refresh();
        model.ActiveCueChanged += OnActiveCueChanged;
        model.Cues.CollectionChanged += (_, _) => Refresh();
    }

    /// <summary>Stops listening to the view model. Call when the view goes away.</summary>
    public void Detach() => _model.ActiveCueChanged -= OnActiveCueChanged;

    /// <summary>Lets the list follow again at once, e.g. after the listener clicked a line.</summary>
    public void Resume()
    {
        _pausedUntil = default;
        Refresh();
    }

    /// <summary>Scrolls to the line being spoken now, unless the listener is reading elsewhere.</summary>
    public void Refresh()
    {
        if (_scheduled)
        {
            return;
        }

        // One scroll per burst of layout events, after the layout has settled.
        _scheduled = _list.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            _scheduled = false;
            if (_model.Cues.FirstOrDefault(static c => c.IsActive) is { } cue)
            {
                ScrollTo(cue, 0);
            }
        });
    }

    private void OnActiveCueChanged(CueItem cue)
    {
        if (!_list.DispatcherQueue.TryEnqueue(() => ScrollTo(cue, 0)))
        {
            // The window is closing.
        }
    }

    private void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        // A mouse click only seeks; touch and pen start a drag that scrolls.
        if (e.Pointer.PointerDeviceType != Microsoft.UI.Input.PointerDeviceType.Mouse)
        {
            Pause();
        }

        // Text can be selected, and selectable text takes the click for itself, so a click on a line's text is seen here.
        var point = e.GetCurrentPoint(_list);
        _pressedText = point.Properties.IsLeftButtonPressed ? Ancestor<FuriganaText>(e.OriginalSource as DependencyObject) : null;
        _pressedAt = point.Position;
    }

    private FuriganaText? _pressedText;
    private Windows.Foundation.Point _pressedAt;
    private DateTime _swallowUntil;

    /// <summary>
    /// True just after a drag or a selection on a line's text. A list's own item click can still arrive then,
    /// and must not jump the audio to that line while the listener is copying text.
    /// </summary>
    public bool ClickSuppressed => DateTime.UtcNow < _swallowUntil;

    private void OnReleased(object sender, PointerRoutedEventArgs e)
    {
        var text = _pressedText;
        _pressedText = null;
        if (text is null)
        {
            return;
        }

        var at = e.GetCurrentPoint(_list).Position;
        var dragged = Math.Abs(at.X - _pressedAt.X) > 4 || Math.Abs(at.Y - _pressedAt.Y) > 4;
        if (dragged || text.HasSelection)
        {
            // The listener is selecting: leave the line alone and keep the list from scrolling away under the selection.
            _swallowUntil = DateTime.UtcNow.AddMilliseconds(400);
            if (text.HasSelection)
            {
                Pause();
            }

            return;
        }

        if (Ancestor<ListViewItem>(text) is { } container && _list.ItemFromContainer(container) is CueItem cue)
        {
            Resume();
            _model.SeekTo(cue.Start);
        }
    }

    private static T? Ancestor<T>(DependencyObject? from) where T : DependencyObject
    {
        while (from is not null)
        {
            if (from is T found)
            {
                return found;
            }

            from = from is UIElement ? VisualTreeHelper.GetParent(from) : null;
        }

        return null;
    }

    private void Pause()
    {
        _pausedUntil = DateTime.UtcNow.AddSeconds(PauseSeconds);
        _resume.Stop();
        _resume.Interval = TimeSpan.FromSeconds(PauseSeconds + 0.2);
        _resume.Start();
    }

    private void ScrollTo(CueItem cue, int attempt)
    {
        if (DateTime.UtcNow < _pausedUntil || !cue.IsActive || _list.ActualHeight < 1 || _list.Visibility != Visibility.Visible)
        {
            return;
        }

        _scroller ??= FindScroller(_list);
        if (_scroller is null)
        {
            return;
        }

        if (_list.ContainerFromItem(cue) is not FrameworkElement line || line.ActualHeight < 1)
        {
            // Not realized yet (virtualized or still measuring): bring it near, then try again once it exists.
            _list.ScrollIntoView(cue, ScrollIntoViewAlignment.Leading);
            if (attempt < 4)
            {
                _list.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => ScrollTo(cue, attempt + 1));
            }

            return;
        }

        var top = line.TransformToVisual(_scroller).TransformPoint(default).Y;
        var target = Math.Max(0, _scroller.VerticalOffset + top - ((_scroller.ViewportHeight - line.ActualHeight) * SubtitleStyle.Position(_scope)));
        var far = Math.Abs(target - _scroller.VerticalOffset) > _scroller.ViewportHeight * 1.5;
        _scroller.ChangeView(null, target, null, disableAnimation: far);
    }

    private static ScrollViewer? FindScroller(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if ((child as ScrollViewer ?? FindScroller(child)) is { } found)
            {
                return found;
            }
        }

        return null;
    }
}
