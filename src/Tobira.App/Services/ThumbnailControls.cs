using System.Runtime.InteropServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Tobira.Core.Library;

namespace Tobira.Services;

/// <summary>Save, previous, play/pause and next buttons under the taskbar thumbnail (shown when the pointer is over the taskbar icon).</summary>
internal sealed class ThumbnailControls : IDisposable
{
    private const uint WmCommand = 0x0111;
    private const uint ThumbClicked = 0x1800;
    private const uint MaskIcon = 2, MaskTip = 4, MaskFlags = 8;
    private const uint ButtonCount = 4;
    private const uint FlagEnabled = 0, FlagDisabled = 1;
    private static readonly nuint SubclassId = 0x4F4F4C;

    private readonly nint _hwnd;
    private readonly PlaybackService _playback;
    private readonly DispatcherQueue _ui;
    private readonly uint _created = RegisterWindowMessage("TaskbarButtonCreated");
    private readonly SubclassProc _proc;
    private readonly nint _previous;
    private readonly nint _play;
    private readonly nint _pause;
    private readonly nint _next;
    private readonly nint _save;
    private readonly nint _saved;
    private bool _isSaved;
    private bool _canSave;
    private ITaskbarList3? _taskbar;
    private bool _added;

    public ThumbnailControls(nint hwnd, PlaybackService playback)
    {
        _hwnd = hwnd;
        _playback = playback;
        _ui = DispatcherQueue.GetForCurrentThread();
        // Icons are drawn at the exact small-icon size of this screen, in the color the taskbar needs.
        var size = (int)Math.Max(16, Math.Round(16 * GetDpiForWindow(hwnd) / 96.0));
        var light = Microsoft.Win32.Registry.GetValue(
            @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0) is 1;
        _previous = MakeIcon("prev", size, light);
        _play = MakeIcon("play", size, light);
        _pause = MakeIcon("pause", size, light);
        _next = MakeIcon("next", size, light);
        _save = MakeIcon("save", size, light);
        _saved = MakeIcon("saved", size, light);
        _proc = WindowProc;
        SetWindowSubclass(hwnd, _proc, SubclassId, 0);
        _playback.StateChanged += OnState;
        UiState.FavoriteChanged += OnState;
    }

    public void Dispose()
    {
        _playback.StateChanged -= OnState;
        UiState.FavoriteChanged -= OnState;
        RemoveWindowSubclass(_hwnd, _proc, SubclassId);
        foreach (var icon in new[] { _previous, _play, _pause, _next, _save, _saved })
        {
            DestroyIcon(icon);
        }
    }

    private void OnState(object? sender, EventArgs e) => _ui.TryEnqueue(async () => await RefreshAsync());

    private async Task RefreshAsync()
    {
        var id = _playback.Current?.EpisodeId;
        var episode = id is null ? null : await Library.GetEpisodeAsync(id);
        _canSave = episode is not null;
        _isSaved = episode?.IsFavorite == true;
        Update();
    }

    private static ILibraryRepository Library => App.Services.GetRequiredService<ILibraryRepository>();

    private async Task ToggleSavedAsync()
    {
        if (_playback.Current?.EpisodeId is { } id)
        {
            await Library.ToggleFavoriteAsync(id);
            UiState.RaiseFavoriteChanged();
        }
    }

    private nint WindowProc(nint hwnd, uint message, nint wParam, nint lParam, nuint id, nuint data)
    {
        if (message == _created)
        {
            Create();
        }
        else if (message == WmCommand && (((ulong)wParam >> 16) & 0xFFFF) == ThumbClicked)
        {
            switch ((uint)((ulong)wParam & 0xFFFF))
            {
                case 0:
                    _ = _playback.PlayPreviousAsync();
                    break;
                case 3:
                    _ = ToggleSavedAsync();
                    break;
                case 1:
                    _ = _playback.TogglePlayPauseAsync();
                    break;
                case 2:
                    _ = _playback.PlayNextAsync();
                    break;
            }

            return 0;
        }

        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    private void Create()
    {
        try
        {
            _taskbar = (ITaskbarList3)new TaskbarList();
            _taskbar.HrInit();
            _taskbar.ThumbBarAddButtons(_hwnd, ButtonCount, Buttons());
            _added = true;
            OnState(this, EventArgs.Empty);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            _taskbar = null; // the shell is not ready or does not support it; the app works without
        }
    }

    private void Update()
    {
        if (!_added || _taskbar is null)
        {
            return;
        }

        try
        {
            _taskbar.ThumbBarUpdateButtons(_hwnd, ButtonCount, Buttons());
        }
        catch (COMException)
        {
            // The window is closing.
        }
    }

    private ThumbButton[] Buttons()
    {
        var any = _playback.HasCurrent;
        var playing = _playback.IsPlaying;
        return
        [
            Button(3, _isSaved ? _saved : _save, L.T("BtnFavorite"), any && _canSave),
            Button(0, _previous, L.T("PreviousEpisode"), any),
            Button(1, playing ? _pause : _play, L.T(playing ? "Pause" : "Play"), any),
            Button(2, _next, L.T("NextEpisode"), any),
        ];
    }

    private static ThumbButton Button(uint id, nint icon, string tip, bool enabled) => new()
    {
        Mask = MaskIcon | MaskTip | MaskFlags,
        Id = id,
        Icon = icon,
        Tip = tip,
        // No NOBACKGROUND flag: it removes the hover and pressed highlight of the shell.
        Flags = enabled ? FlagEnabled : FlagDisabled,
    };

    // ---- Glyphs drawn here on a 16x16 grid, so no image files or drawing library are needed ----

    private static nint MakeIcon(string kind, int size, bool dark)
    {
        var pixels = new int[size * size];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var hits = 0;
                for (var sy = 0; sy < 4; sy++)
                {
                    for (var sx = 0; sx < 4; sx++)
                    {
                        if (Inside(kind, (x + ((sx + 0.5) / 4)) * 16 / size, (y + ((sy + 0.5) / 4)) * 16 / size))
                        {
                            hits++;
                        }
                    }
                }

                var a = hits * 255 / 16;
                var c = dark ? 0 : a; // premultiplied black or white
                pixels[(y * size) + x] = kind == "saved"
                    ? (a << 24) | ((a * 0xD9 / 255) << 16) | ((a * 0x77 / 255) << 8) | (a * 0x7E / 255) // red heart, premultiplied
                    : (a << 24) | (c << 16) | (c << 8) | c;
            }
        }

        var header = new BitmapInfoHeader
        {
            Size = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
            Width = size,
            Height = -size,
            Planes = 1,
            BitCount = 32,
        };
        var color = CreateDIBSection(0, ref header, 0, out var bits, 0, 0);
        Marshal.Copy(pixels, 0, bits, pixels.Length);
        var mask = CreateBitmap(size, size, 1, 1, 0);
        var info = new IconInfo { IsIcon = true, Mask = mask, Color = color };
        var icon = CreateIconIndirect(ref info);
        DeleteObject(color);
        DeleteObject(mask);
        return icon;
    }

    private static bool Inside(string kind, double x, double y) => kind switch
    {
        "play" => Triangle(x, y, 3.5, 1.5, 3.5, 14.5, 14.5, 8),
        "pause" => Box(x, y, 3, 2, 6.5, 14) || Box(x, y, 9.5, 2, 13, 14),
        "next" => Triangle(x, y, 2, 2, 2, 14, 11.5, 8) || Box(x, y, 11.5, 2, 14, 14),
        "prev" => Triangle(16 - x, y, 2, 2, 2, 14, 11.5, 8) || Box(16 - x, y, 11.5, 2, 14, 14),
        "save" => Heart(x, y, 1) && !Heart(x, y, 0.74),
        _ => Heart(x, y, 1), // saved
    };

    /// <summary>The curve (u² + v² - 1)³ = u²v³ on the 16x16 grid; a smaller scale gives the hole of the outline.</summary>
    private static bool Heart(double x, double y, double scale)
    {
        var u = (x - 8) / (6.6 * scale);
        var v = ((8 - y) / (6.6 * scale)) + 0.12;
        var a = (u * u) + (v * v) - 1;
        return (a * a * a) - (u * u * v * v * v) <= 0;
    }

    private static bool Box(double x, double y, double x0, double y0, double x1, double y1) => x >= x0 && x <= x1 && y >= y0 && y <= y1;

    private static bool Triangle(double x, double y, double ax, double ay, double bx, double by, double cx, double cy)
    {
        var d1 = ((x - bx) * (ay - by)) - ((ax - bx) * (y - by));
        var d2 = ((x - cx) * (by - cy)) - ((bx - cx) * (y - cy));
        var d3 = ((x - ax) * (cy - ay)) - ((cx - ax) * (y - ay));
        var negative = d1 < 0 || d2 < 0 || d3 < 0;
        var positive = d1 > 0 || d2 > 0 || d3 > 0;
        return !(negative && positive);
    }

    // ---- Win32 and COM ----

    private delegate nint SubclassProc(nint hwnd, uint message, nint wParam, nint lParam, nuint id, nuint data);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ThumbButton
    {
        public uint Mask;
        public uint Id;
        public uint Bitmap;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string Tip;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public uint Compression;
        public uint SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public uint ColorsUsed;
        public uint ColorsImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        [MarshalAs(UnmanagedType.Bool)]
        public bool IsIcon;
        public uint HotspotX;
        public uint HotspotY;
        public nint Mask;
        public nint Color;
    }

    [ComImport, Guid("ea1afb91-9e28-4b86-90e9-9e9f8a5eefaf"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITaskbarList3
    {
        void HrInit();
        void AddTab(nint hwnd);
        void DeleteTab(nint hwnd);
        void ActivateTab(nint hwnd);
        void SetActiveAlt(nint hwnd);
        void MarkFullscreenWindow(nint hwnd, [MarshalAs(UnmanagedType.Bool)] bool fullscreen);
        void SetProgressValue(nint hwnd, ulong completed, ulong total);
        void SetProgressState(nint hwnd, int flags);
        void RegisterTab(nint hwndTab, nint hwndMdi);
        void UnregisterTab(nint hwndTab);
        void SetTabOrder(nint hwndTab, nint hwndInsertBefore);
        void SetTabActive(nint hwndTab, nint hwndMdi, uint reserved);
        void ThumbBarAddButtons(nint hwnd, uint count, [MarshalAs(UnmanagedType.LPArray)] ThumbButton[] buttons);
        void ThumbBarUpdateButtons(nint hwnd, uint count, [MarshalAs(UnmanagedType.LPArray)] ThumbButton[] buttons);
        void ThumbBarSetImageList(nint hwnd, nint imageList);
        void SetOverlayIcon(nint hwnd, nint icon, [MarshalAs(UnmanagedType.LPWStr)] string? description);
        void SetThumbnailTooltip(nint hwnd, [MarshalAs(UnmanagedType.LPWStr)] string tip);
        void SetThumbnailClip(nint hwnd, nint rect);
    }

    [ComImport, Guid("56FDF344-FD6D-11d0-958A-006097C9A090")]
    private class TaskbarList
    {
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);

    [DllImport("user32.dll")]
    private static extern nint CreateIconIndirect(ref IconInfo info);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint icon);

    [DllImport("gdi32.dll")]
    private static extern nint CreateDIBSection(nint hdc, ref BitmapInfoHeader info, uint usage, out nint bits, nint section, uint offset);

    [DllImport("gdi32.dll")]
    private static extern nint CreateBitmap(int width, int height, uint planes, uint bitCount, nint bits);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint handle);

    [DllImport("comctl32.dll")]
    private static extern bool SetWindowSubclass(nint hwnd, SubclassProc proc, nuint id, nuint data);

    [DllImport("comctl32.dll")]
    private static extern bool RemoveWindowSubclass(nint hwnd, SubclassProc proc, nuint id);

    [DllImport("comctl32.dll")]
    private static extern nint DefSubclassProc(nint hwnd, uint message, nint wParam, nint lParam);
}
