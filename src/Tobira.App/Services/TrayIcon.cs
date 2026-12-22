using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Tobira.Core;

namespace Tobira.Services;

/// <summary>
/// Notification-area icon, like Spotify's: left click opens the window; right click offers play/pause,
/// previous, next and quit. It exists only while "keep running in the tray" is on; closing the window then
/// hides it and the audio keeps playing.
/// </summary>
internal sealed class TrayIcon : IDisposable
{
    private const uint CallbackMessage = 0x8000 + 41;
    private const uint WmLButtonUp = 0x0202;
    private const uint WmRButtonUp = 0x0205;
    private const uint WmQueryEndSession = 0x0011;
    private const uint WmEndSession = 0x0016;
    private const uint WmNull = 0;
    private const uint NimAdd = 0, NimModify = 1, NimDelete = 2;
    private const uint NifMessage = 1, NifIcon = 2, NifTip = 4;
    private const uint MfString = 0, MfGrayed = 1, MfSeparator = 0x800;
    private const uint TpmBottomAlign = 0x20, TpmRightButton = 0x2, TpmReturnCmd = 0x100, TpmNoNotify = 0x80;
    private const nuint IdOpen = 1, IdPlay = 2, IdPrevious = 3, IdNext = 4, IdQuit = 5;
    private static readonly nuint SubclassId = 0x555259;

    private readonly Window _window;
    private readonly nint _hwnd;
    private readonly PlaybackService _playback;
    private readonly AppSettings _settings;
    private readonly DispatcherQueue _ui;
    private readonly uint _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private readonly SubclassProc _proc;
    private readonly nint _icon;
    private bool _added;
    private bool _quitting;
    private bool _ending;
    private bool _disposed;

    static TrayIcon()
    {
        try
        {
            // Lets the right-click menu follow the system dark mode instead of always being light.
            SetPreferredAppMode(1);
            FlushMenuThemes();
        }
        catch (Exception)
        {
            // Not available on this Windows build: the menu stays light.
        }
    }

    public TrayIcon(Window window, nint hwnd, PlaybackService playback, AppSettings settings)
    {
        _window = window;
        _hwnd = hwnd;
        _playback = playback;
        _settings = settings;
        _ui = DispatcherQueue.GetForCurrentThread();
        var size = GetSystemMetrics(49);
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
        _icon = File.Exists(path) ? LoadImageW(0, path, 1, size, size, 0x10) : 0;
        _proc = WindowProc;
        SetWindowSubclass(hwnd, _proc, SubclassId, 0);
        _playback.StateChanged += OnState;
        _settings.Changed += OnSettings;
        Sync();
    }

    /// <summary>True when closing the window must only hide it.</summary>
    public bool HideOnClose => _settings.CloseToTray && !_quitting && !_ending;

    public void Show()
    {
        _window.AppWindow.Show();
        if (_window.AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
        {
            presenter.Restore();
        }

        _window.Activate();
        SetForegroundWindow(_hwnd);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _playback.StateChanged -= OnState;
        _settings.Changed -= OnSettings;
        Remove();
        RemoveWindowSubclass(_hwnd, _proc, SubclassId);
        if (_icon != 0)
        {
            DestroyIcon(_icon);
        }
    }

    private void OnSettings(object? sender, EventArgs e) => _ui.TryEnqueue(Sync);

    private void OnState(object? sender, EventArgs e) => _ui.TryEnqueue(() =>
    {
        if (_added)
        {
            Notify(NimModify);
        }
    });

    private void Sync()
    {
        if (_disposed)
        {
            return;
        }

        if (_settings.CloseToTray && !_added)
        {
            _added = Notify(NimAdd);
        }
        else if (!_settings.CloseToTray && _added)
        {
            Remove();
            if (!_window.AppWindow.IsVisible)
            {
                // Without the icon a hidden window could never be reopened.
                Show();
            }
        }
    }

    private void Remove()
    {
        if (_added)
        {
            Notify(NimDelete);
            _added = false;
        }
    }

    private bool Notify(uint message)
    {
        var title = _playback.Current?.Title;
        var tip = string.IsNullOrWhiteSpace(title) ? "Tobira" : $"Tobira - {title}";
        var data = new NotifyIconData
        {
            Size = (uint)Marshal.SizeOf<NotifyIconData>(),
            Window = _hwnd,
            Id = 1,
            Flags = NifMessage | NifIcon | NifTip,
            CallbackMessage = CallbackMessage,
            Icon = _icon,
            Tip = tip.Length > 127 ? tip[..127] : tip,
        };
        return Shell_NotifyIconW(message, ref data);
    }

    private nint WindowProc(nint hwnd, uint message, nint wParam, nint lParam, nuint id, nuint data)
    {
        if (message == CallbackMessage)
        {
            switch ((uint)((ulong)lParam & 0xFFFF))
            {
                case WmLButtonUp:
                    Show();
                    break;
                case WmRButtonUp:
                    ShowMenu();
                    break;
            }

            return 0;
        }

        if (message == _taskbarCreated && _settings.CloseToTray)
        {
            // Explorer restarted: its notification area is empty again.
            _added = Notify(NimAdd);
        }
        else if (message is WmQueryEndSession or WmEndSession)
        {
            // Windows is signing out or shutting down: the window must really close.
            _ending = true;
        }

        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    private void ShowMenu()
    {
        var hasEpisode = _playback.Current is not null;
        var menu = CreatePopupMenu();
        AppendMenuW(menu, MfString, IdOpen, L.T("TrayOpen"));
        AppendMenuW(menu, MfSeparator, 0, null);
        AppendMenuW(menu, hasEpisode ? MfString : MfGrayed, IdPlay, L.T("PlayPause"));
        AppendMenuW(menu, hasEpisode ? MfString : MfGrayed, IdPrevious, L.T("PreviousEpisode"));
        AppendMenuW(menu, hasEpisode ? MfString : MfGrayed, IdNext, L.T("NextEpisode"));
        AppendMenuW(menu, MfSeparator, 0, null);
        AppendMenuW(menu, MfString, IdQuit, L.T("TrayQuit"));
        SetMenuDefaultItem(menu, (uint)IdOpen, 0);
        GetCursorPos(out var point);

        // The window must be in front or the menu would not close when the user clicks elsewhere.
        SetForegroundWindow(_hwnd);
        var command = TrackPopupMenu(menu, TpmBottomAlign | TpmRightButton | TpmReturnCmd | TpmNoNotify, point.X, point.Y, 0, _hwnd, 0);
        PostMessage(_hwnd, WmNull, 0, 0);
        DestroyMenu(menu);

        switch ((nuint)command)
        {
            case IdOpen:
                Show();
                break;
            case IdPlay:
                _ = _playback.TogglePlayPauseAsync();
                break;
            case IdPrevious:
                _ = _playback.PlayPreviousAsync();
                break;
            case IdNext:
                _ = _playback.PlayNextAsync();
                break;
            case IdQuit:
                _quitting = true;
                Remove();
                _window.Close();
                break;
        }
    }

    private delegate nint SubclassProc(nint hwnd, uint message, nint wParam, nint lParam, nuint id, nuint data);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint Size;
        public nint Window;
        public uint Id;
        public uint Flags;
        public uint CallbackMessage;
        public nint Icon;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Tip;

        public uint State;
        public uint StateMask;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string Info;

        public uint TimeoutOrVersion;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string InfoTitle;

        public uint InfoFlags;
        public Guid Item;
        public nint BalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorPoint
    {
        public int X;
        public int Y;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIconW(uint message, ref NotifyIconData data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint LoadImageW(nint instance, string name, uint type, int width, int height, uint flags);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint icon);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);

    [DllImport("user32.dll")]
    private static extern nint CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenuW(nint menu, uint flags, nuint id, string? text);

    [DllImport("user32.dll")]
    private static extern bool SetMenuDefaultItem(nint menu, uint item, uint byPosition);

    [DllImport("user32.dll")]
    private static extern int TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint hwnd, nint rect);

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(nint menu);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint hwnd);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(nint hwnd, uint message, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out CursorPoint point);

    [DllImport("comctl32.dll")]
    private static extern bool SetWindowSubclass(nint hwnd, SubclassProc proc, nuint id, nuint data);

    [DllImport("comctl32.dll")]
    private static extern bool RemoveWindowSubclass(nint hwnd, SubclassProc proc, nuint id);

    [DllImport("comctl32.dll")]
    private static extern nint DefSubclassProc(nint hwnd, uint message, nint wParam, nint lParam);

    [DllImport("uxtheme.dll", EntryPoint = "#135")]
    private static extern int SetPreferredAppMode(int mode);

    [DllImport("uxtheme.dll", EntryPoint = "#136")]
    private static extern void FlushMenuThemes();
}
