using Microsoft.UI.Xaml.Media;
using Tobira.Core.Catalog;

namespace Tobira.ViewModels;

/// <summary>
/// Presentation wrapper for a catalog show: adds a decoded thumbnail so lists stay cheap.
/// </summary>
public sealed class ShowItem
{
    public ShowItem(PodcastShow show)
    {
        Model = show;
        Artwork = Tobira.ViewModels.Artwork.Load(show.ArtworkUrl, 400);
    }

    public PodcastShow Model { get; }

    public long CollectionId => Model.CollectionId;

    public string Name => Model.Name;

    public string ArtistName => Model.ArtistName;

    public string Genres => string.Join(" · ", Model.Genres.Take(2));

    /// <summary>Second line of a result row: "Comedy · 214 episodes".</summary>
    public string Meta => Fmt.Join(
        Model.PrimaryGenre ?? Model.Genres.FirstOrDefault(),
        Model.TrackCount > 0 ? L.F("EpisodesN", Model.TrackCount) : null);

    public bool HasFeed => Model.HasFeed;

    public ImageSource? Artwork { get; }
}
