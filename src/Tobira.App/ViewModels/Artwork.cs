using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Tobira.ViewModels;

/// <summary>Decodes remote artwork once per item at a bounded size.</summary>
internal static class Artwork
{
    public static ImageSource? Load(string? url, int decodeWidth = 200)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(Tobira.Core.Catalog.ArtworkUrls.HighRes(url), UriKind.Absolute, out var uri))
        {
            return null;
        }

        return new BitmapImage(uri) { DecodePixelType = DecodePixelType.Logical, DecodePixelWidth = decodeWidth };
    }
}
