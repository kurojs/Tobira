using System.Collections.ObjectModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Tobira.Core.Library;
using Tobira.Core.Playback;
using Tobira.Services;
using Tobira.ViewModels;

namespace Tobira.Pages;

public sealed partial class LibraryPage : Page
{
    private readonly DownloadManager _downloads = App.Services.GetRequiredService<DownloadManager>();

    public LibraryPage()
    {
        ViewModel = App.Services.GetRequiredService<LibraryViewModel>();
        InitializeComponent();
        Tabs.SectionChosen += Tabs_SectionChosen;
        BuildMoreMenu();
        Services.FillGrid.Attach(ShowGrid, 162, 1.52);
        SortBox.ItemsSource = new[] { L.T("SortDefault"), L.T("SortOldest"), L.T("SortTitle") };
        SortBox.SelectedIndex = 0;
        Unloaded += (_, _) => _downloads.Changed -= OnDownloadChanged;
    }

    public LibraryViewModel ViewModel { get; }

    public ObservableCollection<DownloadRow> Queue { get; } = new();

    private MenuFlyoutItem _exportItem = null!;

    private void BuildMoreMenu()
    {
        var import = new MenuFlyoutItem { Text = L.T("ImportOpml") };
        import.Click += ImportOpml_Click;
        _exportItem = new MenuFlyoutItem { Text = L.T("ExportOpml") };
        _exportItem.Click += ExportOpml_Click;
        var menu = new MenuFlyout();
        menu.Items.Add(import);
        menu.Items.Add(_exportItem);
        MoreButton.Flyout = menu;
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        await LoadSectionAsync(e.Parameter as string ?? "shows");
    }

    private async void Tabs_SectionChosen(object? sender, string section)
    {
        await LoadSectionAsync(section);
    }

    private async Task LoadSectionAsync(string section)
    {
        _downloads.Changed -= OnDownloadChanged;
        Queue.Clear();
        Tabs.Select(section);
        ViewModel.Section = section;
        FilterBox.Text = string.Empty;
        ViewModel.Filter = string.Empty;
        CheckButton.Visibility = section is "shows" or "updates" ? Visibility.Visible : Visibility.Collapsed;
        MoreButton.Visibility = section == "shows" ? Visibility.Visible : Visibility.Collapsed;
        await ViewModel.RefreshAsync();
        _exportItem.IsEnabled = ViewModel.HasSubscriptions;
        UpdateCount();

        if (section == "downloads")
        {
            _downloads.Changed += OnDownloadChanged;
            foreach (var job in _downloads.Jobs.Where(j => j.State != DownloadState.Done))
            {
                await UpdateRowAsync(job);
            }
        }
    }

    private void UpdateCount()
    {
        EpisodeHeader.Visibility = ViewModel.Episodes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        var count = ViewModel.Section == "shows" ? ViewModel.Subscriptions.Count : ViewModel.Episodes.Count;
        CountText.Text = count == 0 ? string.Empty : L.F(ViewModel.Section == "shows" ? "ShowsN" : "EpisodesN", count);
    }

    private void OnDownloadChanged(object? sender, DownloadJob job) =>
        DispatcherQueue.TryEnqueue(async () => await UpdateRowAsync(job));

    private async Task UpdateRowAsync(DownloadJob job)
    {
        var row = Queue.FirstOrDefault(r => r.EpisodeId == job.EpisodeId);
        if (job.State == DownloadState.Done || _downloads.Find(job.EpisodeId) is null)
        {
            if (row is not null)
            {
                Queue.Remove(row);
            }

            await ViewModel.RefreshAsync();
            return;
        }

        if (row is null)
        {
            var episode = await App.Services.GetRequiredService<ILibraryRepository>().GetEpisodeAsync(job.EpisodeId);

            // Another notification may have added the row while we were reading.
            row = Queue.FirstOrDefault(r => r.EpisodeId == job.EpisodeId);
            if (row is null)
            {
                row = new DownloadRow(job.EpisodeId, episode?.Title ?? job.EpisodeId);
                Queue.Add(row);
            }
        }

        row.Update(_downloads.Find(job.EpisodeId) ?? job);
    }

    private void QueueAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id } && _downloads.Find(id) is { } job)
        {
            if (job.State is DownloadState.Queued or DownloadState.Downloading)
            {
                _downloads.Pause(id);
            }
            else
            {
                _downloads.Enqueue(id, job.AudioUrl);
            }
        }
    }

    private async void QueueRemove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id })
        {
            await _downloads.RemoveAsync(id);
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await ViewModel.CheckFeedsAsync();

    private async void ImportOpml_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.IsBusy = true;
        try
        {
            if (await OpmlTransfer.ImportAsync() is { } outcome)
            {
                ShowOpml(outcome);
                await ViewModel.RefreshAsync();
                _exportItem.IsEnabled = ViewModel.HasSubscriptions;
            }
        }
        finally
        {
            ViewModel.IsBusy = false;
        }
    }

    private async void ExportOpml_Click(object sender, RoutedEventArgs e)
    {
        if (await OpmlTransfer.ExportAsync() is { } outcome)
        {
            ShowOpml(outcome);
        }
    }

    private void ShowOpml(OpmlOutcome outcome)
    {
        OpmlBar.Message = outcome.Message;
        OpmlBar.Severity = outcome.Severity;
        OpmlBar.IsOpen = true;
    }

    private void Filter_TextChanged(object sender, TextChangedEventArgs e)
    {
        ViewModel.Filter = FilterBox.Text;
        ViewModel.Apply();
        UpdateCount();
    }

    private void Sort_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var order = (LibraryOrder)Math.Max(0, SortBox.SelectedIndex);
        if (order != ViewModel.Order)
        {
            ViewModel.Order = order;
            ViewModel.Apply();
            UpdateCount();
        }
    }

    private void Subscriptions_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is LibraryShowItem item)
        {
            ((GridView)sender).PrepareConnectedAnimation("showCover", item, "CoverImage");
            Frame.Navigate(typeof(ShowDetailPage), item.Model);
        }
    }

    private static void Hover(object row, bool value)
    {
        if (row is FrameworkElement { DataContext: EpisodeItem item })
        {
            item.IsHovered = value;
        }
    }

    private void Row_Enter(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e) => Hover(sender, true);

    private void Row_Leave(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e) => Hover(sender, false);

    private void Row_Focus(object sender, RoutedEventArgs e) => Hover(sender, true);

    private void Row_Blur(object sender, RoutedEventArgs e) => Hover(sender, false);

    private void Row_Changing(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.Item is EpisodeItem item)
        {
            item.Number = (args.ItemIndex + 1).ToString();
        }
    }

    private static void AddItem(MenuFlyout menu, string key, object tag, object context, RoutedEventHandler click)
    {
        var entry = new MenuFlyoutItem { Text = L.T(key), Tag = tag, DataContext = context };
        entry.Click += click;
        menu.Items.Add(entry);
    }

    private void RowMore_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: EpisodeItem item } button)
        {
            return;
        }

        var menu = new MenuFlyout();
        AddItem(menu, "Play", item, item, Play_Click);
        AddItem(menu, "MarkPlayed", item, item, Played_Click);
        AddItem(menu, "Saved", item, item, Favorite_Click);
        AddItem(menu, "DownloadOffline", item, item, Download_Click);
        AddItem(menu, "ViewShow", item.Model.CollectionId, item, OpenShow_Click);
        if (item.RemoveVisibility == Visibility.Visible)
        {
            AddItem(menu, "RemoveFromHistory", item, item, RemoveHistory_Click);
        }

        if (item.GenerateVisibility == Visibility.Visible)
        {
            AddItem(menu, "ImportSubtitleFile", item, item, SubtitleImport_Click);
            AddItem(menu, "GenerateSubtitles", item, item, SubtitleGenerate_Click);
        }

        menu.ShowAt(button);
    }
    private async void Play_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: EpisodeItem item })
        {
            await App.Services.GetRequiredService<PlaybackService>()
                .PlayAsync(item.ToQueueItem(artworkUrl: item.Model.ShowArtworkUrl));
        }
    }

    private async void Download_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: EpisodeItem item } || item.AudioUrl is not { Length: > 0 } url)
        {
            return;
        }

        if (App.Services.GetRequiredService<PlaybackService>().IsDownloaded(item.EpisodeId))
        {
            var confirm = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = L.T("RemoveDownload"),
                Content = L.F("RemoveDownloadConfirm", item.Title),
                PrimaryButtonText = L.T("Remove"),
                CloseButtonText = L.T("Cancel"),
                DefaultButton = ContentDialogButton.Close,
            };
            if (await confirm.ShowAsync() != ContentDialogResult.Primary)
            {
                return;
            }

            await _downloads.RemoveAsync(item.EpisodeId);
            await ViewModel.RefreshAsync();
        }
        else
        {
            _downloads.Enqueue(item.EpisodeId, url);
        }
    }

    private async void ShowRename_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: LibraryShowItem item })
        {
            return;
        }

        var box = new TextBox { Text = item.Model.Title, Header = L.T("ShowRenameHint"), SelectionStart = 0 };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = L.T("ShowRename"),
            Content = box,
            PrimaryButtonText = L.T("RenameSave"),
            CloseButtonText = L.T("Cancel"),
            DefaultButton = ContentDialogButton.Primary,
        };
        var name = box.Text.Trim();
        if (await dialog.ShowAsync() != ContentDialogResult.Primary
            || (name = box.Text.Trim()).Length == 0
            || name == item.Model.Title)
        {
            return;
        }

        await App.Services.GetRequiredService<ILibraryRepository>().RenameShowAsync(item.Model.CollectionId, name);
        await ViewModel.RefreshAsync();
    }

    private async void ShowUnfollow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: LibraryShowItem item })
        {
            return;
        }

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = L.T("ShowUnfollow"),
            Content = L.F("ShowUnfollowConfirm", item.Model.Title),
            PrimaryButtonText = L.T("Remove"),
            CloseButtonText = L.T("Cancel"),
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        var library = App.Services.GetRequiredService<ILibraryRepository>();
        foreach (var episode in (await library.GetDownloadedAsync()).Where(x => x.CollectionId == item.Model.CollectionId))
        {
            await _downloads.RemoveAsync(episode.EpisodeId);
        }

        await library.UnsubscribeAsync(item.Model.CollectionId);
        await ViewModel.RefreshAsync();
        _exportItem.IsEnabled = ViewModel.HasSubscriptions;
    }

    private async void ShowClearData_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: LibraryShowItem item })
        {
            return;
        }

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = L.T("ShowClearData"),
            Content = L.F("ShowClearDataConfirm", item.Model.Title),
            PrimaryButtonText = L.T("Remove"),
            CloseButtonText = L.T("Cancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        var library = App.Services.GetRequiredService<ILibraryRepository>();
        foreach (var episode in (await library.GetDownloadedAsync()).Where(x => x.CollectionId == item.Model.CollectionId))
        {
            await _downloads.RemoveAsync(episode.EpisodeId);
        }

        await library.ClearShowDataAsync(item.Model.CollectionId);
        await ViewModel.RefreshAsync();
    }

    private async void RemoveHistory_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: EpisodeItem item })
        {
            await ViewModel.RemoveFromHistoryAsync(item);
        }
    }

    private async void Played_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: EpisodeItem item })
        {
            await ViewModel.TogglePlayedAsync(item);
        }
    }

    private async void Favorite_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: EpisodeItem item })
        {
            await ViewModel.ToggleFavoriteAsync(item);
        }
    }

    private void OpenShow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: long collectionId } element)
        {
            Frame.Navigate(
                typeof(ShowDetailPage),
                new LibraryShow
                {
                    CollectionId = collectionId,
                    Title = element.DataContext is EpisodeItem item ? item.ShowTitleText : string.Empty,
                });
        }
    }

    private async void SubtitleImport_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: EpisodeItem item })
        {
            await EpisodeSubtitleCommands.ImportAsync(item, XamlRoot);
        }
    }

    private async void SubtitleGenerate_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: EpisodeItem item })
        {
            await EpisodeSubtitleCommands.GenerateAsync(item, XamlRoot);
        }
    }
}