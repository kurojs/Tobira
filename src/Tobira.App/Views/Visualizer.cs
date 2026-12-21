using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using NAudio.Dsp;
using NAudio.Wave;
using Tobira.Services;
using Windows.UI;

namespace Tobira.Views;

/// <summary>The sound of the PC (WASAPI loopback) drawn as bars, thin lines, mirrored bars or a wave.</summary>
public sealed partial class Visualizer : Grid
{
    private const int Bars = 48, Size = 1024;
    private readonly float[] _samples = new float[Size];
    private readonly double[] _levels = new double[Bars];
    private readonly Rectangle[] _bars = new Rectangle[Bars];
    private readonly Polygon _wave = new() { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private WasapiLoopbackCapture? _capture;
    private int _next;
    private string _style = "bars";

    public Visualizer()
    {
        IsHitTestVisible = false;
        Opacity = 0.35;
        for (var i = 0; i < Bars; i++)
        {
            ColumnDefinitions.Add(new ColumnDefinition());
            _bars[i] = new Rectangle { Height = 0, VerticalAlignment = VerticalAlignment.Bottom };
            SetColumn(_bars[i], i);
            Children.Add(_bars[i]);
        }

        SetColumnSpan(_wave, Bars);
        Children.Add(_wave);
        _timer.Tick += (_, _) => Draw();
    }

    private static Microsoft.UI.Xaml.Media.Brush Paint(Color color, bool soft, bool symmetric)
    {
        if (!soft)
        {
            return new SolidColorBrush(color);
        }

        var clear = Color.FromArgb(0, color.R, color.G, color.B);
        var brush = new Microsoft.UI.Xaml.Media.LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 1),
            EndPoint = new Windows.Foundation.Point(0, 0),
        };
        if (symmetric)
        {
            brush.GradientStops.Add(new Microsoft.UI.Xaml.Media.GradientStop { Color = clear, Offset = 0 });
            brush.GradientStops.Add(new Microsoft.UI.Xaml.Media.GradientStop { Color = color, Offset = 0.5 });
            brush.GradientStops.Add(new Microsoft.UI.Xaml.Media.GradientStop { Color = clear, Offset = 1 });
        }
        else
        {
            brush.GradientStops.Add(new Microsoft.UI.Xaml.Media.GradientStop { Color = color, Offset = 0 });
            brush.GradientStops.Add(new Microsoft.UI.Xaml.Media.GradientStop { Color = clear, Offset = 1 });
        }

        return brush;
    }

    private string _signature = string.Empty;

    public void Apply(bool on, Color color, string style, bool soft, double opacity = 0.35)
    {
        // Settings changes arrive often; redo the work only when something this control shows changed.
        var signature = $"{on}|{color}|{style}|{soft}|{opacity}";
        if (signature == _signature)
        {
            return;
        }

        _signature = signature;
        _style = style;
        Opacity = opacity;
        var wave = style == "wave";
        var mirror = style == "mirror";
        var thin = style == "thin";
        var brush = Paint(color, soft, mirror);
        foreach (var bar in _bars)
        {
            bar.Fill = brush;
            bar.Visibility = wave ? Visibility.Collapsed : Visibility.Visible;
            bar.VerticalAlignment = mirror ? VerticalAlignment.Center : VerticalAlignment.Bottom;
            bar.HorizontalAlignment = thin ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
            bar.Width = thin ? 3 : double.NaN;
            bar.Margin = new Thickness(thin ? 0 : 2, 0, thin ? 0 : 2, 0);
            bar.RadiusX = bar.RadiusY = thin ? 2 : 4;
        }

        _wave.Fill = brush;
        _wave.Visibility = wave ? Visibility.Visible : Visibility.Collapsed;
        Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (!on) { Stop(); return; }
        if (_capture is not null) return;
        try
        {
            _capture = new WasapiLoopbackCapture();
            var block = _capture.WaveFormat.BlockAlign;
            _capture.DataAvailable += (_, e) =>
            {
                // Loopback delivers 32-bit float frames; the first channel is enough.
                for (var i = 0; i + 4 <= e.BytesRecorded; i += block)
                {
                    _samples[_next] = BitConverter.ToSingle(e.Buffer, i);
                    _next = (_next + 1) % Size;
                }
            };
            _capture.StartRecording();
            _timer.Start();
        }
        catch (Exception)
        {
            Stop(); // no output device
        }
    }

    public void Stop()
    {
        _timer.Stop();
        _capture?.Dispose();
        _capture = null;
    }

    private void Draw()
    {
        var playing = App.Services.GetRequiredService<PlaybackService>().IsPlaying;
        var data = new Complex[Size];
        for (var i = 0; i < Size; i++)
        {
            data[i].X = playing ? _samples[(_next + i) % Size] * (float)FastFourierTransform.HannWindow(i, Size) : 0;
        }

        FastFourierTransform.FFT(true, 10, data);
        var mirror = _style == "mirror";
        var cap = mirror ? ActualHeight / 2 : ActualHeight;
        for (var i = 0; i < Bars; i++)
        {
            var bin = (int)Math.Pow(Size / 3.0, (i + 1.0) / Bars) + 1;
            var level = Math.Sqrt(data[bin].X * data[bin].X + data[bin].Y * data[bin].Y);
            var height = Math.Clamp((20 * Math.Log10(level + 1e-9) + 70) * 3.2, 0, cap);
            _levels[i] = Math.Max(height, _levels[i] * 0.85);
            _bars[i].Height = mirror ? _levels[i] * 2 : _levels[i];
        }

        if (_style == "wave" && ActualWidth > 0 && ActualHeight > 0)
        {
            var w = ActualWidth;
            var h = ActualHeight;
            _wave.Width = w;
            _wave.Height = h;
            var points = new Microsoft.UI.Xaml.Media.PointCollection { new Windows.Foundation.Point(0, h) };
            for (var i = 0; i < Bars; i++)
            {
                var smooth = (_levels[Math.Max(0, i - 1)] + _levels[i] + _levels[Math.Min(Bars - 1, i + 1)]) / 3;
                points.Add(new Windows.Foundation.Point(w * i / (Bars - 1.0), h - smooth));
            }

            points.Add(new Windows.Foundation.Point(w, h));
            _wave.Points = points;
        }
    }
}
