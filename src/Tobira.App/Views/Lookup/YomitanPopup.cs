using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Tobira.Core.Study;
using Tobira.Services;
using Windows.Graphics;

namespace Tobira.Views.Lookup;

/// <summary>
/// Yomitan's results in a borderless window of their own, so the popup can open next to the cursor
/// and extend past the transcript or the app. search.html is loaded once and then driven in place:
/// reloading it for every word is what made lookups slow.
/// </summary>
public sealed partial class YomitanPopup : Window
{
    private const int Parked = -32000;
    private const string PageScript = """
        if (location.protocol === 'chrome-extension:' && location.pathname === '/search.html') {
          const send = (action, params) => new Promise((resolve, reject) =>
            chrome.runtime.sendMessage({ action, params }, x => x && !x.error ? resolve(x.result) : reject(new Error(JSON.stringify(x && x.error)))));
          window.__tobira = {
            options: async () => JSON.stringify(await send('optionsGetFull')),
            match: async (text) => {
              const r = await send('termsFind', { text, details: {}, optionsContext: { depth: 0, url: location.href } });
              return r.dictionaryEntries.length ? r.originalTextLength : 0;
            },
            show: (query) => new Promise(resolve => {
              const box = document.querySelector('#dictionary-entries');
              if (!box) { resolve(false); return; }
              box.textContent = '';
              const finish = ok => { observer.disconnect(); clearTimeout(timer); resolve(ok); };
              const observer = new MutationObserver(() => { if (box.querySelector('.entry')) finish(true); });
              const timer = setTimeout(() => finish(false), 3000);
              observer.observe(box, { childList: true, subtree: true });
              history.replaceState(null, '', location.pathname + '?' + query);
              window.dispatchEvent(new PopStateEvent('popstate'));
            }),
          };
          document.addEventListener('DOMContentLoaded', () => {
            const style = document.createElement('style');
            style.textContent = '.search-header-wrapper, #query-parser-container, #intro { display: none !important; }';
            document.head.appendChild(style);
          });
        }
        """;

    private static YomitanPopup? _instance;

    private readonly WebView2 _view = new();
    private readonly DispatcherQueueTimer _watch;
    private readonly nint _hwnd;
    private Task? _ready;
    private YomitanScanning _scanning = YomitanScanning.Default;
    private long _scanningReadAt;
    private int _request;
    private (FuriganaText? Owner, string Line, int Index) _last;
    private nint _foregroundAtShow;
    private bool _visible;

    private static YomitanPopup Instance => _instance ??= new YomitanPopup();

    /// <summary>Loads the extension ahead of the first hover, and picks up its current options.</summary>
    public static void Warm()
    {
        if (Yomitan.Active)
        {
            _ = Instance.RefreshScanningAsync();
        }
    }

    /// <summary>Called while the pointer moves over a line. <paramref name="held"/> uses Yomitan's modifier names.</summary>
    public static void Hover(FuriganaText owner, string line, int index, IReadOnlySet<string> held)
    {
        if (!Yomitan.Active)
        {
            return;
        }

        var popup = Instance;
        _ = popup.RefreshScanningAsync();
        if (index < 0 || index >= line.Length || !popup._scanning.TryMatch(held, out var delay))
        {
            popup.CancelPending();
            return;
        }

        if (popup._last == (owner, line, index))
        {
            return;
        }

        _ = popup.LookupAsync(owner, line, index, delay);
    }

    public static void Leave()
    {
        _instance?.CancelPending();
    }

    private YomitanPopup()
    {
        Title = "Yomitan";
        Content = _view;
        _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        AppWindow.IsShownInSwitchers = false;
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = true;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsResizable = false;
            presenter.SetBorderAndTitleBar(true, false);
        }

        AppWindow.Move(new PointInt32(Parked, Parked));
        AppWindow.Show(false);

        _watch = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _watch.Interval = TimeSpan.FromMilliseconds(60);
        _watch.Tick += (_, _) => DismissIfNeeded();

        if (App.MainWindow is { } main)
        {
            main.Closed += (_, _) => Close();
        }

        Closed += (_, _) =>
        {
            _watch.Stop();
            _view.Close();
            _instance = null;
        };
    }

    private Task ReadyAsync()
    {
        if (_ready is null || _ready.IsFaulted || _ready.IsCanceled)
        {
            _ready = LoadAsync();
        }

        return _ready;
    }

    private async Task LoadAsync()
    {
        var id = await Yomitan.AttachAsync(_view);
        var core = _view.CoreWebView2;
        await core.AddScriptToExecuteOnDocumentCreatedAsync(PageScript);
        var loaded = new TaskCompletionSource();
        void OnLoaded(object? s, object e) => loaded.TrySetResult();
        core.NavigationCompleted += OnLoaded;
        core.Navigate($"chrome-extension://{id}/search.html");
        try
        {
            await loaded.Task.WaitAsync(TimeSpan.FromSeconds(15));
        }
        finally
        {
            core.NavigationCompleted -= OnLoaded;
        }
    }

    private async Task<JsonElement> EvalAsync(string expression)
    {
        var json = await _view.CoreWebView2.CallDevToolsProtocolMethodAsync("Runtime.evaluate",
            JsonSerializer.Serialize(new { expression, awaitPromise = true, returnByValue = true }));
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.TryGetProperty("exceptionDetails", out var error))
        {
            throw new InvalidOperationException(error.ToString());
        }

        return document.RootElement.GetProperty("result").TryGetProperty("value", out var value) ? value.Clone() : default;
    }

    // Options can change at any time in Yomitan's settings window; reading them is cheap.
    private async Task RefreshScanningAsync()
    {
        if (_scanningReadAt != 0 && Environment.TickCount64 - _scanningReadAt < 2000)
        {
            return;
        }

        _scanningReadAt = Environment.TickCount64;
        try
        {
            await ReadyAsync();
            _scanning = YomitanScanning.Parse((await EvalAsync("__tobira.options()")).GetString()!);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
        }
    }

    private void CancelPending()
    {
        if (_visible || _last.Owner is null)
        {
            return;
        }

        _request++;
        ClearSelection();
    }

    private void ClearSelection()
    {
        _last.Owner?.SetLookupRange(0, 0);
        _last = default;
    }

    private async Task LookupAsync(FuriganaText owner, string line, int index, int delay)
    {
        var request = ++_request;
        if (_last.Owner != owner)
        {
            _last.Owner?.SetLookupRange(0, 0);
        }

        _last = (owner, line, index);
        try
        {
            if (delay > 0)
            {
                owner.SetLookupRange(0, 0);
                await Task.Delay(delay);
                if (request != _request)
                {
                    return;
                }
            }

            // Immediate feedback; it grows to the whole word as soon as the match is known.
            owner.SetLookupRange(index, 1);
            await ReadyAsync();
            if (request != _request)
            {
                return;
            }

            var text = line.Substring(index, Math.Min(_scanning.Length, line.Length - index));
            var length = (await EvalAsync($"__tobira.match({JsonSerializer.Serialize(text)})")).GetInt32();
            if (request != _request)
            {
                return;
            }

            if (length == 0)
            {
                owner.SetLookupRange(0, 0);
                Park(keepTarget: true);
                return;
            }

            owner.SetLookupRange(index, Math.Min(length, line.Length - index));
            var query = $"type=terms&query={Uri.EscapeDataString(line[index..])}"
                + $"&full={Uri.EscapeDataString(line)}&offset={index}&wildcards=off";
            var shown = (await EvalAsync($"__tobira.show({JsonSerializer.Serialize(query)})")).GetBoolean();
            if (request != _request)
            {
                return;
            }

            if (shown)
            {
                ShowAtCursor();
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            if (request == _request)
            {
                Park();
            }
        }
    }

    private void ShowAtCursor()
    {
        GetCursorPos(out var cursor);
        if (_visible && Contains(cursor))
        {
            return;
        }

        var area = DisplayArea.GetFromPoint(new PointInt32(cursor.X, cursor.Y), DisplayAreaFallback.Nearest).WorkArea;
        if (!_visible)
        {
            AppWindow.Move(new PointInt32(area.X, area.Y));
        }

        var scale = GetDpiForWindow(_hwnd) / 96.0;
        int width = Math.Min(area.Width, (int)(_scanning.PopupWidth * scale));
        int height = Math.Min(area.Height, (int)(_scanning.PopupHeight * scale));
        var gap = (int)(22 * scale);
        var x = Math.Clamp(cursor.X - gap, area.X, area.X + area.Width - width);
        var y = cursor.Y + gap + height <= area.Y + area.Height ? cursor.Y + gap : cursor.Y - gap - height;
        AppWindow.MoveAndResize(new RectInt32(x, Math.Max(area.Y, y), width, height));
        AppWindow.MoveInZOrderAtTop();
        _foregroundAtShow = GetForegroundWindow();
        _visible = true;
        _watch.Start();
    }

    private void Park(bool keepTarget = false)
    {
        _visible = false;
        _watch.Stop();
        AppWindow.Move(new PointInt32(Parked, Parked));
        if (!keepTarget)
        {
            ClearSelection();
        }
    }

    private bool Contains(NativePoint point)
    {
        var p = AppWindow.Position;
        var s = AppWindow.Size;
        return point.X >= p.X && point.X < p.X + s.Width && point.Y >= p.Y && point.Y < p.Y + s.Height;
    }

    private void DismissIfNeeded()
    {
        GetCursorPos(out var cursor);
        var clicked = !Contains(cursor) && ((GetAsyncKeyState(0x01) | GetAsyncKeyState(0x02)) & 0x8000) != 0;
        var escaped = (GetAsyncKeyState(0x1B) & 0x8000) != 0;
        var foreground = GetForegroundWindow();
        var switched = foreground != _foregroundAtShow && foreground != _hwnd;
        if (clicked || escaped || switched)
        {
            _request++;
            Park();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint point);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);
}
