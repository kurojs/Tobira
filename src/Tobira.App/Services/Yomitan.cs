using System.IO.Compression;
using System.Security.Cryptography;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Tobira.Core;

namespace Tobira.Services;

/// <summary>Runs the official Yomitan extension inside WebView2: download, shared profile and attaching views.</summary>
public static class Yomitan
{
    public const string Version = "26.11.25.0";

    private const string Url = "https://github.com/yomidevs/yomitan/releases/download/" + Version + "/yomitan-chrome.zip";
    private const string Sha256 = "16226c6a2d9772456b77b8fd09ddd546d4c402e0b2f5d117537781cdca30fa7b";

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static CoreWebView2Environment? _environment;
    private static string? _extensionId;

    private static string Root => AppDataPaths.YomitanDirectory;

    private static string ExtensionDirectory => Path.Combine(Root, "extension-" + Version);

    public static bool IsInstalled => File.Exists(Path.Combine(ExtensionDirectory, "manifest.json"));

    public static bool Active => IsInstalled && UiState.Settings.StudyToolsEnabled;

    public static event Action? Changed;

    public static async Task InstallAsync(HttpClient http)
    {
        if (IsInstalled)
        {
            return;
        }

        Directory.CreateDirectory(Root);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        using var response = await http.GetAsync(Url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        using var buffer = new MemoryStream();
        await response.Content.CopyToAsync(buffer, timeout.Token);
        var bytes = buffer.ToArray();
        if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The Yomitan download does not match the expected checksum.");
        }

        var staging = ExtensionDirectory + ".partial";
        if (Directory.Exists(staging))
        {
            Directory.Delete(staging, recursive: true);
        }

        await Task.Run(() =>
        {
            using var zip = new ZipArchive(new MemoryStream(bytes));
            zip.ExtractToDirectory(staging);
        });
        if (Directory.Exists(ExtensionDirectory))
        {
            Directory.Delete(ExtensionDirectory, recursive: true);
        }

        Directory.Move(staging, ExtensionDirectory);
        Changed?.Invoke();
    }

    /// <summary>Initializes a WebView2 on the shared Yomitan profile and returns the extension id.</summary>
    public static async Task<string> AttachAsync(WebView2 view)
    {
        await Gate.WaitAsync();
        try
        {
            _environment ??= await CoreWebView2Environment.CreateWithOptionsAsync(
                null,
                Path.Combine(Root, "profile"),
                new CoreWebView2EnvironmentOptions { AreBrowserExtensionsEnabled = true });
            await view.EnsureCoreWebView2Async(_environment);
            var core = view.CoreWebView2;
            if (_extensionId is null)
            {
                var installed = await core.Profile.GetBrowserExtensionsAsync();
                var extension = installed.FirstOrDefault(e => e.Name.StartsWith("Yomitan", StringComparison.Ordinal))
                    ?? await core.Profile.AddBrowserExtensionAsync(ExtensionDirectory);
                _extensionId = extension.Id;
            }

            return _extensionId;
        }
        finally
        {
            Gate.Release();
        }
    }
}
