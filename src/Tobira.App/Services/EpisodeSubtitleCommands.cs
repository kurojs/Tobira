using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Tobira.ViewModels;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace Tobira.Services;

/// <summary>
/// The "Subtitles" menu of an episode row (Library and show page): import a file or generate with Gemini.
/// Results are told in a dialog; the row only shows a spinner while generating.
/// </summary>
public static class EpisodeSubtitleCommands
{
    public static async Task ImportAsync(EpisodeItem item, XamlRoot root)
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(".srt");
        picker.FileTypeFilter.Add(".vtt");
        picker.FileTypeFilter.Add(".lrc");
        if (App.MainWindow is { } window)
        {
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(window));
        }

        if (await picker.PickSingleFileAsync() is not { } file)
        {
            return;
        }

        try
        {
            var result = await App.Services.GetRequiredService<EpisodeTextStore>().ImportAsync(item.Model, file);
            await ShowAsync(root, result.Track.Cues.Count > 0 ? L.T("SubtitlesReady") : L.T("NoSubtitlesHere"));
        }
        catch (Exception ex) when (ex is NotSupportedException or IOException or UnauthorizedAccessException)
        {
            await ShowAsync(root, ex.Message);
        }
    }

    public static async Task GenerateAsync(EpisodeItem item, XamlRoot root)
    {
        if (item.IsGenerating)
        {
            return;
        }

        item.IsGenerating = true;
        try
        {
            await App.Services.GetRequiredService<SubtitleGenerator>().GenerateAsync(item.Model);
            await ShowAsync(root, L.T("SubtitlesReady"));
        }
        catch (SubtitleGenerationException ex)
        {
            await ShowAsync(root, ex.Message);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            item.IsGenerating = false;
        }
    }

    private static async Task ShowAsync(XamlRoot root, string message)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = L.T("SubtitlesMenu"),
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            CloseButtonText = L.T("Close"),
        };
        try
        {
            await dialog.ShowAsync();
        }
        catch (InvalidOperationException)
        {
            // Another dialog is already open; the message is not worth stacking.
        }
    }
}
