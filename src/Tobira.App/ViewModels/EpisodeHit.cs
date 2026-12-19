using Microsoft.UI.Xaml.Media;
using Tobira.Core.Catalog;
using Tobira.Core.Feeds;

namespace Tobira.ViewModels;

/// <summary>An episode found in the catalog (not necessarily followed): shown as a result row.</summary>
public sealed class EpisodeHit
{
    public EpisodeHit(PodcastEpisode episode)
    {
        Model = episode;
        Artwork = Tobira.ViewModels.Artwork.Load(episode.ArtworkUrl, 128);
        var plain = HtmlText.ToPlain(episode.Description).Replace('\n', ' ');
        Snippet = plain.Length > 240 ? plain[..240] : plain;
    }

    public PodcastEpisode Model { get; }

    public string Title => Model.Title;

    public string ShowName => Model.ShowName ?? string.Empty;

    public string Meta => Fmt.Join(Fmt.Date(Model.ReleaseDate), Fmt.Length(Model.Duration));

    public string Snippet { get; }

    public ImageSource? Artwork { get; }

}
