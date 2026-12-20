using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Tobira.Core.Catalog;
using Tobira.ViewModels;

namespace Tobira.Pages;

public sealed partial class DiscoverPage : Page
{
    public DiscoverPage()
    {
        ViewModel = App.Services.GetRequiredService<DiscoverViewModel>();
        InitializeComponent();
        Services.FillGrid.AttachCards(ResultGrid, 210, 76);
        Services.FillGrid.Attach(Tiles, 264, 0.57);
        SearchBox.Text = ViewModel.SearchText;
        Loaded += OnLoaded;
    }

    public DiscoverViewModel ViewModel { get; }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        await LoadCategoriesAsync();
    }

    private async Task LoadCategoriesAsync()
    {
        try
        {
            var genres = GenreLocalization.ForApp(await App.Services.GetRequiredService<ICatalogClient>().GetGenresAsync());
            Tiles.ItemsSource = genres.Select((g, i) => CategoryTile.For(g.Id, g.Name, i)).ToList();
        }
        catch (Exception ex) when (ex is CatalogException or HttpRequestException or OperationCanceledException)
        {
            ViewModel.ErrorMessage = L.T("LoadFailed");
            ViewModel.HasError = true;
        }
    }

    private void Tile_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is CategoryTile tile)
        {
            Frame.Navigate(typeof(BrowsePage), new CategoryTarget(tile.Id, tile.Name));
        }
    }

    private void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput)
        {
            return;
        }

        sender.ItemsSource = ViewModel.GetSuggestions(sender.Text);
        ViewModel.SearchText = sender.Text;
        ViewModel.QueueSearch(sender.Text);
    }

    private void SearchBox_SuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        if (args.SelectedItem is string suggestion)
        {
            sender.Text = suggestion;
        }
    }

    private async void SearchBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        var term = args.ChosenSuggestion as string ?? args.QueryText;
        ViewModel.SearchText = term;
        await ViewModel.SearchAsync(term);
    }

    private void Results_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is ShowItem item)
        {
            ((ListViewBase)sender).PrepareConnectedAnimation("showCover", item, "CoverImage");
            Frame.Navigate(typeof(ShowDetailPage), item.Model);
        }
    }
}
