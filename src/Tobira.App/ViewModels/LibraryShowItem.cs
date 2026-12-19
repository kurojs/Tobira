using Microsoft.UI.Xaml.Media;
using Tobira.Core.Library;

namespace Tobira.ViewModels;

/// <summary>One subscribed show in the library grid.</summary>
public sealed class LibraryShowItem
{
    public LibraryShowItem(LibraryShow show)
    {
        Model = show;
        Artwork = Tobira.ViewModels.Artwork.Load(show.ArtworkUrl, 240);
    }

    public LibraryShow Model { get; }

    public long CollectionId => Model.CollectionId;

    public string Title => Model.Title;

    public string ArtistName => Model.ArtistName;

    public string FeedUrl => Model.FeedUrl ?? string.Empty;

    public ImageSource? Artwork { get; }
}
