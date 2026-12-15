using Tobira.Core.Catalog;
using Tobira.Core.Study;

namespace Tobira.Core.Tests;

public class LanguageSettingsTests
{
    [Fact]
    public void Language_defaults_to_system_and_does_not_overwrite_the_region()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "settings.json");
        Assert.Equal("", new LanguageSettings(path).Load());

        new RegionSettings(path).Save("jp");
        new LanguageSettings(path).Save("es");
        Assert.Equal("es", new LanguageSettings(path).Load());
        Assert.Equal("jp", new RegionSettings(path).Load());

        new RegionSettings(path).Save("mx");
        Assert.Equal("es", new LanguageSettings(path).Load());

        new LanguageSettings(path).Save("xx");
        Assert.Equal("", new LanguageSettings(path).Load());
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }

    [Fact]
    public void Japanese_content_follows_the_feed_language_and_falls_back_to_kana()
    {
        Assert.True(ContentLanguage.IsJapanese("ja"));
        Assert.True(ContentLanguage.IsJapanese("ja-JP"));
        Assert.False(ContentLanguage.IsJapanese("en-us", "こんにちは"));
        Assert.True(ContentLanguage.IsJapanese(null, "今日はいい天気"));
        Assert.True(ContentLanguage.IsJapanese("", "ポッドキャスト"));
        Assert.False(ContentLanguage.IsJapanese(null, "今天天气很好"));
        Assert.False(ContentLanguage.IsJapanese(null));
    }
}
