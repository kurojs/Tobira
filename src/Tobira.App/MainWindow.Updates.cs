using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Tobira.Core.Updates;
using Tobira.Services;

namespace Tobira;

/// <summary>The "new version available" dialog: it downloads the installer and hands over to it.</summary>
public sealed partial class MainWindow
{
    private UpdateService _updates = null!;
    private bool _updateDialogPending;
    private bool _updating;

    private void InitUpdates()
    {
        _updates = App.Services.GetRequiredService<UpdateService>();
        _updates.AvailableChanged += (_, _) => DispatcherQueue.TryEnqueue(ShowUpdate);

        // Wait for the window to settle so the check never competes with startup.
        DispatcherQueue.TryEnqueue(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(8));
            await _updates.CheckOnLaunchAsync();
        });
    }

    private async void ShowUpdate()
    {
        if (_updateDialogPending || _updates.Available is not { } update)
        {
            return;
        }

        _updateDialogPending = true;
        try
        {
            var root = (FrameworkElement)Content;

            // Only one ContentDialog can be open at a time: wait for the current one to close.
            while (VisualTreeHelper.GetOpenPopupsForXamlRoot(root.XamlRoot).Any(popup => popup.Child is ContentDialog))
            {
                await Task.Delay(TimeSpan.FromSeconds(1));
            }

            await CreateUpdateDialog(update, root).ShowAsync();
        }
        finally
        {
            _updateDialogPending = false;
        }
    }

    private ContentDialog CreateUpdateDialog(UpdateInfo update, FrameworkElement root)
    {
        var notes = new HyperlinkButton { Content = L.T("UpdateNotes"), NavigateUri = update.ReleaseUrl, Padding = new Thickness(0) };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        var content = new StackPanel { Spacing = 8 };
        if (update.Notes.Length > 0)
        {
            var changes = new TextBlock { Text = update.Notes, TextWrapping = TextWrapping.Wrap };
            content.Children.Add(new ScrollViewer { Content = changes, MaxHeight = 240 });
        }

        content.Children.Add(notes);
        content.Children.Add(status);

        var dialog = new ContentDialog
        {
            XamlRoot = root.XamlRoot,
            RequestedTheme = root.ActualTheme,
            Title = L.F("UpdateAvailable", update.Version),
            Content = content,
            PrimaryButtonText = L.T("UpdateNow"),
            CloseButtonText = L.T("UpdateLater"),
            DefaultButton = ContentDialogButton.Primary,
        };
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            // The dialog stays open to show the download.
            args.Cancel = true;
            await InstallUpdateAsync(update, dialog, status);
        };
        dialog.Closing += (_, args) => args.Cancel = _updating;
        return dialog;
    }

    private async Task InstallUpdateAsync(UpdateInfo update, ContentDialog dialog, TextBlock status)
    {
        _updating = true;
        dialog.IsPrimaryButtonEnabled = false;
        dialog.CloseButtonText = string.Empty;
        status.Visibility = Visibility.Visible;
        status.Text = L.F("UpdateDownloading", 0);
        var progress = new Progress<double>(p => status.Text = L.F("UpdateDownloading", (int)(p * 100)));
        try
        {
            await _updates.DownloadAndStartAsync(update, progress);
            status.Text = L.T("UpdateInstalling");

            // The installer replaces the files; save the playback position first, then get out of its way.
            await _playback.FlushAsync();
            Application.Current.Exit();
        }
        catch (InvalidDataException)
        {
            FailUpdate("UpdateCorrupt", dialog, status);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException
            or OperationCanceledException or System.ComponentModel.Win32Exception)
        {
            FailUpdate("UpdateFailed", dialog, status);
        }
    }

    private void FailUpdate(string messageKey, ContentDialog dialog, TextBlock status)
    {
        _updating = false;
        status.Text = L.T(messageKey);
        dialog.CloseButtonText = L.T("UpdateLater");
        dialog.IsPrimaryButtonEnabled = true;
    }
}
