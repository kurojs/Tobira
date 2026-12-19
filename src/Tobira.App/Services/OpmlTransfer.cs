using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
using Tobira.Core.Library;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace Tobira.Services;

/// <summary>What to tell the person after an OPML import or export; shared by Settings and the Library.</summary>
public sealed record OpmlOutcome(string Message, InfoBarSeverity Severity);

/// <summary>Picks the file, runs the import or export and words the result, so both screens behave the same.</summary>
public static class OpmlTransfer
{
    /// <summary>Returns null when the person closes the file picker.</summary>
    public static async Task<OpmlOutcome?> ImportAsync()
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(".opml");
        picker.FileTypeFilter.Add(".xml");
        Own(picker);
        if (await picker.PickSingleFileAsync() is not { } file)
        {
            return null;
        }

        try
        {
            var xml = await Windows.Storage.FileIO.ReadTextAsync(file);
            var result = await App.Services.GetRequiredService<LibraryFeeds>().ImportOpmlDetailedAsync(xml);

            // New shows have no episodes until their feed is read once.
            var refresh = await App.Services.GetRequiredService<FeedUpdater>().RefreshAsync();

            var message = L.F("OpmlSummary", result.Added, result.AlreadyFollowed, result.Skipped);
            if (refresh.Failed > 0)
            {
                message += " " + L.F("FeedsFailed", refresh.Failed);
            }

            var severity = result.Added == 0 && result.AlreadyFollowed == 0
                ? InfoBarSeverity.Warning
                : refresh.Failed > 0 || result.Skipped > 0 ? InfoBarSeverity.Warning : InfoBarSeverity.Success;
            return new OpmlOutcome(message, severity);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException
            or OpmlException or InvalidOperationException)
        {
            return new OpmlOutcome(L.T("OpmlFailed"), InfoBarSeverity.Error);
        }
    }

    /// <summary>Returns null when the person closes the file picker.</summary>
    public static async Task<OpmlOutcome?> ExportAsync()
    {
        var picker = new FileSavePicker { SuggestedFileName = "tobira-subscriptions" };
        picker.FileTypeChoices.Add("OPML", new List<string> { ".opml" });
        Own(picker);
        if (await picker.PickSaveFileAsync() is not { } file)
        {
            return null;
        }

        try
        {
            var xml = await App.Services.GetRequiredService<LibraryFeeds>().ExportOpmlAsync();
            await File.WriteAllTextAsync(file.Path, xml);
            return new OpmlOutcome(L.T("OpmlExported"), InfoBarSeverity.Success);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new OpmlOutcome(L.T("ExportFailed"), InfoBarSeverity.Error);
        }
    }

    private static void Own(object picker)
    {
        if (App.MainWindow is { } window)
        {
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(window));
        }
    }
}
