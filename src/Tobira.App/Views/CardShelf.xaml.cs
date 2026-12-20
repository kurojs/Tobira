using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Tobira.ViewModels;

namespace Tobira.Views;

public enum CardStyle { Cover, Hero, Lockup }

/// <summary>A titled set of cards, either one horizontal row or a wrapping grid.</summary>
public sealed partial class CardShelf : UserControl
{
    private const string Row =
        "<ItemsPanelTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>"
        + "<ItemsStackPanel Orientation='Horizontal'/></ItemsPanelTemplate>";

    private const string Wrap =
        "<ItemsPanelTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>"
        + "<ItemsWrapGrid Orientation='Horizontal'/></ItemsPanelTemplate>";

    private readonly Frame _frame;
    private readonly Action? _more;

    public CardShelf(Frame frame, string title, IReadOnlyList<CardItem> items, bool grid = false, Action? more = null, CardStyle style = CardStyle.Cover)
    {
        InitializeComponent();
        _frame = frame;
        _more = more;
        Heading.Text = title;
        Heading.Visibility = title.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (more is not null)
        {
            More.Content = L.T("SeeAll");
            More.Visibility = Visibility.Visible;
        }

        Cards.ItemsPanel = (ItemsPanelTemplate)XamlReader.Load(grid ? Wrap : Row);
        if (!grid)
        {
            // A row moves only with the arrow buttons; the wheel belongs to the page.
            // Hidden (not Disabled) keeps ChangeView working for the arrows.
            ScrollViewer.SetHorizontalScrollMode(Cards, ScrollMode.Disabled);
            ScrollViewer.SetHorizontalScrollBarVisibility(Cards, ScrollBarVisibility.Hidden);
            ScrollViewer.SetVerticalScrollMode(Cards, ScrollMode.Disabled);
            ScrollViewer.SetVerticalScrollBarVisibility(Cards, ScrollBarVisibility.Disabled);
        }

        if (grid && style == CardStyle.Cover) Services.FillGrid.Attach(Cards, 182, 1.45);
        if (style != CardStyle.Cover)
        {
            Cards.ItemTemplate = (DataTemplate)Resources[style == CardStyle.Hero ? "HeroTemplate" : "LockupTemplate"];
        }

        if (grid && style == CardStyle.Lockup)
        {
            var stretch = new Style(typeof(GridViewItem));
            stretch.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
            Cards.ItemContainerStyle = stretch;
            Cards.ItemTemplate = (DataTemplate)Resources["RowTemplate"];
            Services.FillGrid.AttachRows(Cards, 360, 132);
        }

        Arrows.Visibility = grid ? Visibility.Collapsed : Visibility.Visible;
        Cards.ItemsSource = items;
    }

    private async void Cards_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is CardItem card)
        {
            await card.Open(_frame);
        }
    }

    private void Arrow_Click(object sender, RoutedEventArgs e)
    {
        if (FindScroller(Cards) is { } scroller)
        {
            var page = scroller.ViewportWidth * 0.85 * int.Parse((string)((FrameworkElement)sender).Tag, System.Globalization.CultureInfo.InvariantCulture);
            scroller.ChangeView(scroller.HorizontalOffset + page, null, null);
        }
    }

    private static ScrollViewer? FindScroller(DependencyObject root)
    {
        for (var i = 0; i < Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i);
            if ((child as ScrollViewer ?? FindScroller(child)) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private void More_Click(object sender, RoutedEventArgs e) => _more?.Invoke();
}
