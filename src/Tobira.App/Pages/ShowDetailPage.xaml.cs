using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Tobira.Core.Catalog;
using Tobira.Core.Library;
using Tobira.Services;
using Tobira.ViewModels;

namespace Tobira.Pages;

public sealed partial class ShowDetailPage : Page
{
    private CancellationTokenSource? _load;
    private object? _source;

    public ShowDetailPage()
    {
        ViewModel = App.Services.GetRequiredService<ShowDetailViewModel>();
        InitializeComponent();
    }

    public ShowDetailViewModel ViewModel { get; }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        _load?.Cancel();
        _load?.Dispose();
        _load = new CancellationTokenSource();
        _source = e.Parameter;
        var animation = Microsoft.UI.Xaml.Media.Animation.ConnectedAnimationService.GetForCurrentView().GetAnimation("showCover");
        if (animation is not null)
        {
            DispatcherQueue.TryEnqueue(() => animation.TryStart(CoverHost));
        }

        try
        {
            switch (e.Parameter)
            {
                case PodcastShow show:
                    await ViewModel.LoadAsync(show, _load.Token);
                    break;
                case LibraryShow show:
                    await ViewModel.LoadAsync(show, _load.Token);
                    break;
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _load?.Cancel();
    }

    private async void Subscribe_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.ToggleSubscriptionAsync();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        _load?.Cancel();
        _load?.Dispose();
        _load = new CancellationTokenSource();

        switch (_source)
        {
            case PodcastShow show:
                await ViewModel.LoadAsync(show, _load.Token);
                break;
            case LibraryShow show:
                await ViewModel.LoadAsync(show, _load.Token);
                break;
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
        if (item.GenerateVisibility == Visibility.Visible)
        {
            AddItem(menu, "ImportSubtitleFile", item, item, SubtitleImport_Click);
            AddItem(menu, "GenerateSubtitles", item, item, SubtitleGenerate_Click);
        }

        menu.ShowAt(button);
    }
    private async void Play_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: EpisodeItem item })
        {
            return;
        }

        var queue = ViewModel.Episodes
            .Select(episode => episode.ToQueueItem(ViewModel.Title, ViewModel.ArtworkUrl))
            .ToList();

        var index = Math.Max(0, ViewModel.Episodes.IndexOf(item));
        await App.Services.GetRequiredService<PlaybackService>().PlayAsync(queue, index);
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