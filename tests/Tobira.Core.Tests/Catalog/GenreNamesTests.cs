using Tobira.Core.Catalog;

namespace Tobira.Core.Tests.Catalog;

public class GenreNamesTests
{
    private static readonly IReadOnlyList<PodcastGenre> Tree =
    [
        new PodcastGenre(1303, "コメディ", [new PodcastGenre(1497, "スタンドアップ", [])]),
        new PodcastGenre(9999, "未知", []),
    ];

    [Fact]
    public void Spanish_translates_categories_and_subcategories()
    {
        var result = GenreNames.Localize(Tree, "es-MX");
        Assert.Equal("Comedia", result[0].Name);
        Assert.Equal("Stand-up", result[0].Subgenres[0].Name);
    }

    [Fact]
    public void English_uses_english_names()
    {
        Assert.Equal("Comedy", GenreNames.Localize(Tree, "en-US")[0].Name);
    }

    [Fact]
    public void Japanese_and_unknown_ids_keep_the_name_they_came_with()
    {
        Assert.Equal("コメディ", GenreNames.Localize(Tree, "ja-JP")[0].Name);
        Assert.Equal("未知", GenreNames.Localize(Tree, "es-ES")[1].Name);
    }
}