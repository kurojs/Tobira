using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Tobira.Core.Catalog;
using Tobira.Core.Library;
using Tobira.ViewModels;
using Tobira.Views;

namespace Tobira.Pages;

/// <summary>Parameter for a category page.</summary>
public sealed record CategoryTarget(int Id, string Name);

/// <summary>Home, New, Rankings and one category: the same layout with different shelves.</summary>
public sealed partial class BrowsePage : Page
{
    // Comedy, news and education: shown until the subscriptions say what the user likes.
    private static readonly int[] DefaultGenres = { 1303, 1489, 1304 };

    private readonly ICatalogClient _catalog = App.Services.GetRequiredService<ICatalogClient>();
    private readonly ILibraryRepository _library = App.Services.GetRequiredService<ILibraryRepository>();
    private CancellationTokenSource _load = new();

    public BrowsePage()
    {
        InitializeComponent();
        Unloaded += (_, _) => _load.Cancel();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        var token = Restart();
        await RunAsync(token, e.Parameter switch
        {
            CategoryTarget category => () => CategoryAsync(category, token),
            "new" => () => NewAsync(token),
            "rankings" => () => RankingsAsync(token),
            _ => () => HomeAsync(token),
        });
    }

    private CancellationToken Restart()
    {
        _load.Cancel();
        _load = new CancellationTokenSource();
        return _load.Token;
    }

    private async Task RunAsync(CancellationToken token, Func<Task> work)
    {
        Busy.IsActive = true;
        Notice.IsOpen = false;
        try
        {
            await work();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is CatalogException or HttpRequestException or IOException or InvalidOperationException)
        {
            Show(L.T("LoadFailed"));
        }
        finally
        {
            if (!token.IsCancellationRequested)
            {
                Busy.IsActive = false;
            }
        }
    }

    private void Show(string message)
    {
        Notice.Message = message;
        Notice.IsOpen = true;
    }

    private void Add(string title, IReadOnlyList<CardItem> cards, CancellationToken token, bool grid = false, Action? more = null, CardStyle style = CardStyle.Cover)
    {
        token.ThrowIfCancellationRequested();
        if (cards.Count > 0)
        {
            Shelves.Children.Add(new CardShelf(Frame, title, cards, grid, more, style));
        }
    }

    private async Task HomeAsync(CancellationToken token)
    {
        PageTitle.Text = L.T("NavHome");

        // Local rows first: they show even without a connection.
        var recent = await _library.GetRecentEpisodesAsync(DateTimeOffset.UtcNow.AddDays(-30), token);
        Add(L.T("NewFromShows"), recent.Where(x => !x.IsPlayed).Take(20).Select(CardItem.Episode).ToList(), token, style: CardStyle.Hero);
        var progress = await _library.GetInProgressAsync(20, token);
        Add(L.T("ContinueListening"), progress.Select(CardItem.Episode).ToList(), token, style: CardStyle.Lockup);

        var top = await _catalog.GetTopShowsAsync(25, token);
        Add(L.T("PopularInRegion"), top.Select(s => CardItem.Show(s)).ToList(), token,
            more: () => Frame.Navigate(typeof(BrowsePage), "rankings"));

        foreach (var genre in await PreferredGenresAsync(token))
        {
            var shows = await _catalog.GetTopShowsByGenreAsync(genre.Id, 20, token);
            Add(genre.Name, shows.Select(s => CardItem.Show(s)).ToList(), token,
                more: () => Frame.Navigate(typeof(BrowsePage), new CategoryTarget(genre.Id, genre.Name)));
        }

        var history = await _library.GetHistoryAsync(20, token);
        Add(L.T("RecentlyPlayed"), history.Select(CardItem.Episode).ToList(), token, style: CardStyle.Lockup);
    }

    /// <summary>"Recommended" is local: the categories of the subscriptions, filled up with the defaults.</summary>
    private async Task<IReadOnlyList<PodcastGenre>> PreferredGenresAsync(CancellationToken token)
    {
        var genres = GenreLocalization.ForApp(await _catalog.GetGenresAsync(token));
        var all = genres.Concat(genres.SelectMany(g => g.Subgenres)).ToList();
        var subscriptions = await _library.GetSubscriptionsAsync(token);
        var liked = subscriptions
            .Where(s => !string.IsNullOrWhiteSpace(s.Genre))
            .GroupBy(s => s.Genre!)
            .OrderByDescending(g => g.Count())
            .Select(g => all.FirstOrDefault(x => x.Name == g.Key));
        return liked
            .Concat(DefaultGenres.Select(id => all.FirstOrDefault(x => x.Id == id)))
            .OfType<PodcastGenre>()
            .DistinctBy(g => g.Id)
            .Take(3)
            .ToList();
    }

    private async Task NewAsync(CancellationToken token)
    {
        PageTitle.Text = L.T("NavNew");
        var episodes = await _catalog.GetTopEpisodesAsync(50, token);
        Add(L.T("TrendingEpisodes"), episodes.Take(10).Select(CardItem.Trending).ToList(), token, style: CardStyle.Hero);
        Add(string.Empty, episodes.Skip(10).Select(CardItem.Trending).ToList(), token, grid: true, style: CardStyle.Lockup);
        if (episodes.Count == 0)
        {
            Show(L.T("LoadFailed"));
        }
    }

    private async Task RankingsAsync(CancellationToken token)
    {
        PageTitle.Text = L.T("NavRankings");
        var top = await _catalog.GetTopShowsAsync(100, token);
        Add(L.T("TopShows"), top.Select((s, i) => CardItem.Show(s, i + 1)).ToList(), token, grid: true, style: CardStyle.Lockup);

        var genres = GenreLocalization.ForApp(await _catalog.GetGenresAsync(token));
        GenrePicker.Items.Clear();
        GenrePicker.Items.Add(new ComboBoxItem { Content = L.T("AllCategories") });
        foreach (var genre in genres)
        {
            GenrePicker.Items.Add(new ComboBoxItem { Content = genre.Name, Tag = genre.Id });
        }

        GenrePicker.SelectedIndex = 0;
        GenrePicker.Visibility = Visibility.Visible;
    }

    private async void GenrePicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // The first selection is set by code, when the full chart is already on screen.
        if (e.RemovedItems.Count == 0 || GenrePicker.SelectedItem is not ComboBoxItem item)
        {
            return;
        }

        var token = Restart();
        Shelves.Children.Clear();
        await RunAsync(token, async () =>
        {
            var shows = item.Tag is int id
                ? await _catalog.GetTopShowsByGenreAsync(id, 100, token)
                : await _catalog.GetTopShowsAsync(100, token);
            Add((string)item.Content, shows.Select((s, i) => CardItem.Show(s, i + 1)).ToList(), token, grid: true, style: CardStyle.Lockup);
        });
    }

    private async Task CategoryAsync(CategoryTarget category, CancellationToken token)
    {
        PageTitle.Text = category.Name;
        var genres = GenreLocalization.ForApp(await _catalog.GetGenresAsync(token));
        var match = genres.FirstOrDefault(g => g.Id == category.Id);
        foreach (var sub in match?.Subgenres ?? Array.Empty<PodcastGenre>())
        {
            var button = new Button
            {
                Content = new TextBlock { Text = sub.Name, TextTrimming = TextTrimming.CharacterEllipsis },
                Padding = new Thickness(16, 7, 16, 8),
                CornerRadius = new CornerRadius(18),
                MaxWidth = 320,
            };
            ToolTipService.SetToolTip(button, sub.Name);
            button.Click += (_, _) => Frame.Navigate(typeof(BrowsePage), new CategoryTarget(sub.Id, sub.Name));
            Chips.Items.Add(button);
        }

        var shows = await _catalog.GetTopShowsByGenreAsync(category.Id, 100, token);
        Add(L.T("TopShows"), shows.Select((s, i) => CardItem.Show(s, i + 1)).ToList(), token, grid: true, style: CardStyle.Lockup);
        if (shows.Count == 0)
        {
            Show(L.T("LoadFailed"));
        }
    }
}
