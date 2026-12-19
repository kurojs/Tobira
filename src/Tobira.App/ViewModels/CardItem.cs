using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Tobira.Core.Catalog;
using Tobira.Core.Library;
using Tobira.Pages;
using Tobira.Services;

namespace Tobira.ViewModels;

/// <summary>One cover card (show or episode) used by Home, New, Rankings and categories.</summary>
public sealed class CardItem
{
    private CardItem(string title, string subtitle, string? artworkUrl, Func<Frame, Task> open)
    {
        Title = title;
        Subtitle = subtitle;
        Artwork = Tobira.ViewModels.Artwork.Load(artworkUrl, 360);
        Open = open;
    }

    public string Title { get; }

    public string Subtitle { get; }

    public ImageSource? Artwork { get; }

    /// <summary>Publication date of an episode.</summary>
    public string Eyebrow { get; private init; } = string.Empty;

    public string Length { get; private init; } = string.Empty;

    public double Progress { get; private init; }

    public Visibility EyebrowVisibility => string.IsNullOrEmpty(Eyebrow) ? Visibility.Collapsed : Visibility.Visible;

    public Visibility ProgressVisibility => Progress > 0 ? Visibility.Visible : Visibility.Collapsed;

    public string AccessibleName => Subtitle.Length == 0 ? Title : $"{Title}, {Subtitle}";

    public Func<Frame, Task> Open { get; }

    public static CardItem Show(PodcastShow show, int? rank = null) => new(
        rank is null ? show.Name : $"{rank}. {show.Name}",
        show.ArtistName,
        show.ArtworkUrl,
        frame => Navigate(frame, show));

    public static CardItem Trending(TrendingEpisode episode) => new(
        episode.Title,
        episode.ShowName,
        episode.ArtworkUrl,
        frame => Navigate(frame, new PodcastShow
        {
            CollectionId = episode.CollectionId,
            Name = episode.ShowName,
            ArtworkUrl = episode.ArtworkUrl,
        }));

    /// <summary>A library episode: opening it starts playback.</summary>
    public static CardItem Episode(LibraryEpisode episode)
    {
        var item = new EpisodeItem(episode);
        var total = episode.Duration?.TotalSeconds ?? 0;
        return new CardItem(
            episode.Title,
            episode.ShowTitle ?? string.Empty,
            episode.ImageUrl ?? episode.ShowArtworkUrl,
            _ => App.Services.GetRequiredService<PlaybackService>()
                .PlayAsync(item.ToQueueItem(episode.ShowTitle, episode.ShowArtworkUrl)))
        {
            Eyebrow = Fmt.ShortDate(episode.PublishedAt),
            Length = total > 0 ? $"\u25B6  {Math.Max(1, (int)Math.Round((total - (episode.IsPlayed ? 0 : episode.PositionSeconds)) / 60))} min" : "\u25B6",
            Progress = total > 0 && !episode.IsPlayed ? Math.Clamp(episode.PositionSeconds / total * 100, 0, 100) : 0,
        };
    }

    private static Task Navigate(Frame frame, PodcastShow show)
    {
        frame.Navigate(typeof(ShowDetailPage), show);
        return Task.CompletedTask;
    }
}
