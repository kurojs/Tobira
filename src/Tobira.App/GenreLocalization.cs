using Tobira.Core.Catalog;

namespace Tobira;

/// <summary>Localizes Apple's category names to the language the app is currently running in.</summary>
internal static class GenreLocalization
{
    public static IReadOnlyList<PodcastGenre> ForApp(IReadOnlyList<PodcastGenre> genres) =>
        GenreNames.Localize(genres, Microsoft.Windows.Globalization.ApplicationLanguages.Languages.FirstOrDefault());
}