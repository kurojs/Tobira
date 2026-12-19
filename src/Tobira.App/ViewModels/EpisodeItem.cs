using CommunityToolkit.Mvvm.ComponentModel;
using Tobira.Core.Library;
using Tobira.Core.Playback;

namespace Tobira.ViewModels;

/// <summary>One episode row: metadata plus the mutable local state (played, favorite).</summary>
public sealed partial class EpisodeItem : ObservableObject
{
    public EpisodeItem(LibraryEpisode episode)
    {
        Model = episode;
        Artwork = Tobira.ViewModels.Artwork.Load(episode.ImageUrl, 96);
    }

    public LibraryEpisode Model { get; }

    public string EpisodeId => Model.EpisodeId;

    public string Title => Model.Title;

    public string? AudioUrl => Model.AudioUrl;

    public Microsoft.UI.Xaml.Media.ImageSource? Artwork { get; }

    public string DateText => Model.PublishedAt is null
        ? L.T("NoDate")
        : Model.PublishedAt.Value.ToLocalTime().ToString(L.T("DateFormat"), new System.Globalization.CultureInfo(L.T("CultureName")));

    public string DurationText => Model.Duration is null
        ? string.Empty
        : Model.Duration.Value.TotalHours >= 1
            ? Model.Duration.Value.ToString(@"h\:mm\:ss")
            : Model.Duration.Value.ToString(@"m\:ss");

    [ObservableProperty]
    public partial bool IsPlayed { get; set; }

    [ObservableProperty]
    public partial bool IsFavorite { get; set; }

    /// <summary>True while subtitles for this row are being generated; the row shows a spinner instead of the menu.</summary>
    [ObservableProperty]
    public partial bool IsGenerating { get; set; }

    public string PlayedGlyph => IsPlayed ? "\u2714" : "\u25CB";

    public string FavoriteGlyph => IsFavorite ? "\uEB52" : "\uEB51";

    /// <summary>The row's subtitle button only exists while transcripts are turned on in Settings.</summary>
    public Microsoft.UI.Xaml.Visibility GenerateVisibility =>
        Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
            .GetRequiredService<Tobira.Core.AppSettings>(App.Services).TranscriptionEnabled
            ? Microsoft.UI.Xaml.Visibility.Visible
            : Microsoft.UI.Xaml.Visibility.Collapsed;

    /// <summary>Shown only in the History list: the row's "remove from history" button.</summary>
    public Microsoft.UI.Xaml.Visibility RemoveVisibility { get; init; } = Microsoft.UI.Xaml.Visibility.Collapsed;

    public string ShowTitleText => Model.ShowTitle ?? string.Empty;

    /// <summary>Position in the visible list, set when the row is drawn.</summary>
    [ObservableProperty]
    public partial string Number { get; set; } = string.Empty;

    /// <summary>When it was last played (History) or else when it came out.</summary>
    public string WhenText => RemoveVisibility == Microsoft.UI.Xaml.Visibility.Visible && Model.LastPlayedAt is { } played
        ? played.ToLocalTime().ToString(L.T("DateFormat") + " HH:mm", new System.Globalization.CultureInfo(L.T("CultureName")))
        : DateText;

    /// <summary>The pointer or keyboard focus is on the row.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NumberOpacity), nameof(PlayOpacity), nameof(HeartOpacity))]
    public partial bool IsHovered { get; set; }

    public double NumberOpacity => IsHovered ? 0 : 1;

    public double PlayOpacity => IsHovered ? 1 : 0;

    /// <summary>A saved episode always shows its heart; the others only under the pointer.</summary>
    public double HeartOpacity => IsHovered || IsFavorite ? 1 : 0;

    public string LengthText => IsPlayed ? "\u2713 " + DurationText : DurationText;

    /// <summary>
    /// Builds the player queue entry. Show-level title and artwork are used as
    /// fallbacks because the join only fills them for favorites and history.
    /// </summary>
    public QueueItem ToQueueItem(string? showTitle = null, string? artworkUrl = null) => new()
    {
        EpisodeId = Model.EpisodeId,
        CollectionId = Model.CollectionId,
        Title = Model.Title,
        AudioUrl = Model.AudioUrl,
        ShowTitle = showTitle ?? Model.ShowTitle,
        ArtworkUrl = Model.ImageUrl ?? artworkUrl,
        Duration = Model.Duration,
    };

    partial void OnIsPlayedChanged(bool value)
    {
        OnPropertyChanged(nameof(PlayedGlyph));
        OnPropertyChanged(nameof(LengthText));
    }

    partial void OnIsFavoriteChanged(bool value)
    {
        OnPropertyChanged(nameof(FavoriteGlyph));
        OnPropertyChanged(nameof(HeartOpacity));
    }
}
