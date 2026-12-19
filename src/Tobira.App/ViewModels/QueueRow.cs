using Microsoft.UI.Xaml.Media;
using Tobira.Core.Playback;

namespace Tobira.ViewModels;

/// <summary>One line of the queue panel: the episode plus its decoded cover.</summary>
public sealed class QueueRow
{
    public QueueRow(QueueItem item)
    {
        Item = item;
        Cover = Tobira.ViewModels.Artwork.Load(item.ArtworkUrl, 96);
    }

    public QueueItem Item { get; }

    public string Title => Item.Title;

    public string Subtitle => Item.ShowTitle ?? string.Empty;

    public ImageSource? Cover { get; }
}
