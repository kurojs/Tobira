using System.Diagnostics;
using Microsoft.Graphics.Canvas;
using Windows.Media.Playback;

namespace Tobira.Services;

/// <summary>
/// Receives the decoded picture from the shared player. A MediaPlayerPresenter draws in its own swapchain, which
/// XAML brushes cannot blur and only one view can show; with the frames here any number of views can draw them.
/// </summary>
internal static class VideoFrames
{
    private static readonly object Gate = new();
    private static CanvasRenderTarget? _frame;

    /// <summary>A new picture is ready. Raised on a media thread.</summary>
    public static event Action? FrameReady;

    public static void Attach(MediaPlayer player)
    {
        player.IsVideoFrameServerEnabled = true;
        player.VideoFrameAvailable += OnFrame;
        player.SourceChanged += (_, _) => Clear();
    }

    /// <summary>Runs <paramref name="use"/> with the latest picture (null if none); the picture is valid only inside.</summary>
    public static void Read(Action<CanvasBitmap?> use)
    {
        lock (Gate)
        {
            use(_frame);
        }
    }

    private static void Clear()
    {
        lock (Gate)
        {
            _frame?.Dispose();
            _frame = null;
        }

        FrameReady?.Invoke();
    }

    private static void OnFrame(MediaPlayer sender, object args)
    {
        var session = sender.PlaybackSession;
        float width = session.NaturalVideoWidth, height = session.NaturalVideoHeight;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var scale = Math.Min(1f, 1920f / width);
        width = MathF.Round(width * scale);
        height = MathF.Round(height * scale);
        try
        {
            lock (Gate)
            {
                if (_frame is null || _frame.Size.Width != width || _frame.Size.Height != height)
                {
                    _frame?.Dispose();
                    _frame = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), width, height, 96);
                }

                sender.CopyFrameToVideoSurface(_frame);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Video frame copy failed: {ex}");
            return;
        }

        FrameReady?.Invoke();
    }
}
