using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Tobira.Services;
using Windows.Graphics;

namespace Tobira.Views.Lookup;

/// <summary>Yomitan's own settings page: dictionaries, AnkiConnect, scanning, appearance.</summary>
public sealed partial class YomitanWindow : Window
{
    private static YomitanWindow? _open;

    private readonly WebView2 _view = new();

    public static void Show(IReadOnlyList<string>? dictionaries = null)
    {
        _open?.Close();
        _open = new YomitanWindow(dictionaries);
        _open.Activate();
    }

    private YomitanWindow(IReadOnlyList<string>? dictionaries)
    {
        Title = "Yomitan - Tobira";
        AppWindow.SetIcon("Assets/AppIcon.ico");
        AppWindow.Resize(new SizeInt32(1200, 900));
        Content = _view;
        var main = App.MainWindow;
        void OnMainClosed(object sender, WindowEventArgs e) => Close();
        if (main is not null)
        {
            main.Closed += OnMainClosed;
        }

        Closed += (_, _) =>
        {
            if (main is not null)
            {
                main.Closed -= OnMainClosed;
            }

            if (ReferenceEquals(_open, this))
            {
                _open = null;
            }

            _view.Close();
        };
        _ = LoadAsync(dictionaries);
    }

    private async Task LoadAsync(IReadOnlyList<string>? dictionaries)
    {
        try
        {
            var id = await Yomitan.AttachAsync(_view);
            var core = _view.CoreWebView2;
            if (dictionaries is { Count: > 0 })
            {
                var loaded = new TaskCompletionSource();
                core.NavigationCompleted += (_, _) => loaded.TrySetResult();
                core.Navigate($"chrome-extension://{id}/settings.html");
                await loaded.Task;
                await ImportAsync(dictionaries);
            }
            else
            {
                core.Navigate($"chrome-extension://{id}/settings.html");
            }
        }
        catch (Exception ex)
        {
            Content = new TextBlock { Text = ex.Message, Margin = new Thickness(24), TextWrapping = TextWrapping.Wrap };
        }
    }

    // Yomitan imports dictionaries as disabled when driven this way, so new ones are switched on as they land.
    private const string EnableNew = """
        (async () => {
          const send = (action, params) => new Promise(r => chrome.runtime.sendMessage({ action, params }, x => r(x && x.result)));
          const seen = new Set((await send('getDictionaryInfo')).map(d => d.title));
          setInterval(async () => {
            const fresh = (await send('getDictionaryInfo')).filter(d => d.importSuccess && !seen.has(d.title)).map(d => d.title);
            if (!fresh.length) return;
            const options = await send('optionsGetFull');
            const done = new Set();
            for (const p of options.profiles)
              for (const d of p.options.dictionaries)
                if (fresh.includes(d.name)) { d.enabled = true; done.add(d.name); }
            if (!done.size) return;
            await send('setAllSettings', { value: options, source: 'tobira' });
            done.forEach(t => seen.add(t));
          }, 2000);
          return true;
        })()
        """;

    private async Task ImportAsync(IReadOnlyList<string> files)
    {
        var core = _view.CoreWebView2;
        await core.CallDevToolsProtocolMethodAsync("Runtime.evaluate",
            JsonSerializer.Serialize(new { expression = EnableNew, awaitPromise = true, returnByValue = true }));
        for (var attempt = 0; attempt < 30; attempt++)
        {
            using var document = JsonDocument.Parse(await core.CallDevToolsProtocolMethodAsync("DOM.getDocument", "{}"));
            var root = document.RootElement.GetProperty("root").GetProperty("nodeId").GetInt32();
            using var found = JsonDocument.Parse(await core.CallDevToolsProtocolMethodAsync("DOM.querySelector",
                JsonSerializer.Serialize(new { nodeId = root, selector = "#dictionary-import-file-input" })));
            var node = found.RootElement.GetProperty("nodeId").GetInt32();
            if (node > 0)
            {
                // Give the settings page a moment to hook its change handler.
                await Task.Delay(2500);
                await core.CallDevToolsProtocolMethodAsync("DOM.setFileInputFiles",
                    JsonSerializer.Serialize(new { nodeId = node, files }));
                return;
            }

            await Task.Delay(500);
        }
    }
}
