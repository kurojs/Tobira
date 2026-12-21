using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Tobira.Services;
using Windows.Foundation;
using Windows.UI;

namespace Tobira.Views.Video;

/// <summary>How the material behind a control is painted: blur of the picture, then a tint, then an optional glow.</summary>
internal readonly record struct GlassStyle(float Blur, Color Tint, Color? Glow);

/// <summary>
/// Draws the current video picture, and frosted panes over it where asked. Frames are presented straight from the
/// media thread to a swap chain, so the picture does not wait for the UI thread; the UI thread only keeps a snapshot
/// of the size and of the panes up to date. Blurs run on a tiny copy of the picture, which is cheap.
/// </summary>
internal sealed partial class VideoView : UserControl
{
    private const float Shrink = 10f;

    private readonly CanvasSwapChainPanel _panel = new();
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly object _sync = new();
    private CanvasSwapChain? _chain;
    private CanvasRenderTarget? _sharp;
    private CanvasRenderTarget? _ambient;
    private (Rect Bounds, float Radius, GlassStyle Style)[] _panes = [];
    private float _width;
    private float _height;
    private float _dpi = 96;
    private bool _visible;

    /// <summary>Fill the letterbox with a dim blur of the picture instead of black.</summary>
    public bool Ambient { get; set; }

    /// <summary>Corner radius of the picture (XAML clipping does not reach a swap chain).</summary>
    public float Radius { get; set; }

    /// <summary>Rounded rectangles, in this view's coordinates, to paint as glass.</summary>
    public Func<IReadOnlyList<(Rect Bounds, float Radius, GlassStyle Style)>>? Panes { get; set; }

    public VideoView()
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        Content = _panel;
        _panel.CompositionScaleChanged += (_, _) => Redraw();
        _panel.SizeChanged += (_, _) => Redraw();
        _watch.Tick += (_, _) =>
        {
            if (Capture())
            {
                Render();
            }
        };
        Loaded += (_, _) =>
        {
            VideoFrames.FrameReady -= Render;
            VideoFrames.FrameReady += Render;
            _watch.Start();
            Redraw();
        };
        Unloaded += (_, _) =>
        {
            VideoFrames.FrameReady -= Render;
            _watch.Stop();
            Release();
        };
    }

    public void Redraw()
    {
        Capture();
        Render();
    }

    private bool Shown()
    {
        for (DependencyObject? node = this; node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is UIElement { Visibility: Visibility.Collapsed })
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>UI thread: reads the layout into the snapshot the render uses. True when something changed.</summary>
    private bool Capture()
    {
        if (!IsLoaded)
        {
            return false;
        }

        var visible = Shown();
        var width = (float)_panel.ActualWidth;
        var height = (float)_panel.ActualHeight;
        var dpi = 96f * Math.Max(0.1f, _panel.CompositionScaleX);
        (Rect Bounds, float Radius, GlassStyle Style)[] panes = visible && Panes?.Invoke() is { } list ? [.. list] : [];
        lock (_sync)
        {
            var resized = width != _width || height != _height || dpi != _dpi;
            var changed = resized || visible != _visible || !panes.AsSpan().SequenceEqual(_panes);
            (_visible, _width, _height, _dpi, _panes) = (visible, width, height, dpi, panes);
            if (width < 1 || height < 1)
            {
                return changed;
            }

            try
            {
                if (_chain is null)
                {
                    _chain = new CanvasSwapChain(CanvasDevice.GetSharedDevice(), width, height, dpi);
                    _panel.SwapChain = _chain;
                    changed = true;
                }
                else if (resized)
                {
                    _chain.ResizeBuffers(width, height, dpi);
                }
            }
            catch (Exception ex)
            {
                // Typically a lost device; the next capture builds a new chain.
                System.Diagnostics.Debug.WriteLine($"Video surface failed: {ex.Message}");
                _chain = null;
            }

            return changed;
        }
    }

    private void Release()
    {
        lock (_sync)
        {
            _panel.SwapChain = null;
            _chain?.Dispose();
            _sharp?.Dispose();
            _ambient?.Dispose();
            (_chain, _sharp, _ambient) = (null, null, null);
        }
    }

    /// <summary>Any thread. Lock order is always the frame first, then this view.</summary>
    private void Render() => VideoFrames.Read(frame =>
    {
        lock (_sync)
        {
            if (_chain is null || !_visible || _width < 1 || _height < 1)
            {
                return;
            }

            try
            {
                Draw(_chain, frame);
                _chain.Present(0);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Video draw failed: {ex.Message}");
                _chain = null;
            }
        }
    });

    private void Draw(CanvasSwapChain chain, CanvasBitmap? frame)
    {
        using var ds = chain.CreateDrawingSession(Colors.Transparent);
        var bounds = new Rect(0, 0, _width, _height);
        using var clip = Radius > 0 ? CanvasGeometry.CreateRoundedRectangle(chain.Device, bounds, Radius, Radius) : null;
        using var layer = clip is null ? null : ds.CreateLayer(1f, clip);
        ds.FillRectangle(bounds, Colors.Black);
        if (frame is null)
        {
            return;
        }

        var fw = frame.Size.Width;
        var fh = frame.Size.Height;
        var source = new Rect(0, 0, fw, fh);
        Rect Placed(double scale, double w, double h) => new((w - (fw * scale)) / 2, (h - (fh * scale)) / 2, fw * scale, fh * scale);

        var sw = MathF.Max(1, MathF.Round(_width / Shrink));
        var sh = MathF.Max(1, MathF.Round(_height / Shrink));
        var small = new Rect(0, 0, sw, sh);

        if (Ambient && Math.Abs((_width / _height) - (fw / fh)) > 0.02)
        {
            var back = Target(ref _ambient, chain.Device, sw, sh);
            using (var s = back.CreateDrawingSession())
            {
                s.DrawImage(frame, Placed(Math.Max(sw / fw, sh / fh), sw, sh), source);
            }

            using var soft = new GaussianBlurEffect { Source = back, BlurAmount = 4, BorderMode = EffectBorderMode.Hard };
            ds.DrawImage(soft, bounds, small);
            ds.FillRectangle(bounds, Color.FromArgb(120, 0, 0, 0));
        }

        var placed = Placed(Math.Min(_width / fw, _height / fh), _width, _height);
        ds.DrawImage(frame, placed, source, 1, CanvasImageInterpolation.Linear);
        if (_panes.Length == 0)
        {
            return;
        }

        var copy = Target(ref _sharp, chain.Device, sw, sh);
        using (var s = copy.CreateDrawingSession())
        {
            s.Clear(Colors.Black);
            var k = sw / _width;
            s.DrawImage(frame, new Rect(placed.X * k, placed.Y * k, placed.Width * k, placed.Height * k), source);
        }

        using var blur = new GaussianBlurEffect { Source = copy, BlurAmount = 2.5f, BorderMode = EffectBorderMode.Hard };
        foreach (var (pane, radius, glass) in _panes)
        {
            using var shape = CanvasGeometry.CreateRoundedRectangle(chain.Device, pane, radius, radius);
            using (ds.CreateLayer(1f, shape))
            {
                if (glass.Blur > 0)
                {
                    ds.DrawImage(blur, bounds, small);
                }

                ds.FillRectangle(pane, glass.Tint);
                if (glass.Glow is { } tone)
                {
                    using var light = new CanvasRadialGradientBrush(chain.Device, tone, Color.FromArgb(0, tone.R, tone.G, tone.B))
                    {
                        Center = new Vector2((float)(pane.X + (pane.Width / 2)), (float)(pane.Y + pane.Height)),
                        RadiusX = (float)Math.Max(1, pane.Width * 0.7),
                        RadiusY = (float)Math.Max(1, pane.Height),
                    };
                    ds.FillRectangle(pane, light);
                }
            }

            ds.DrawGeometry(shape, Color.FromArgb(46, 255, 255, 255), 1);
        }
    }

    private static CanvasRenderTarget Target(ref CanvasRenderTarget? target, CanvasDevice device, float width, float height)
    {
        if (target is null || target.Size.Width != width || target.Size.Height != height || target.Device != device)
        {
            target?.Dispose();
            target = new CanvasRenderTarget(device, width, height, 96);
        }

        return target;
    }
}
