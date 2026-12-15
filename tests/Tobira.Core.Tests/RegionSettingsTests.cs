using Tobira.Core.Catalog;

namespace Tobira.Core.Tests;

public class RegionSettingsTests
{
    [Fact]
    public void Region_defaults_to_global_persists_and_maps_to_a_storefront()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "settings.json");
        Assert.Equal("", new RegionSettings(path).Load());
        Assert.Equal("us", RegionSettings.ToStorefront(""));

        new RegionSettings(path).Save("jp");
        Assert.Equal("jp", new RegionSettings(path).Load());
        Assert.Equal("jp", RegionSettings.ToStorefront("jp"));

        File.WriteAllText(path, "broken");
        Assert.Equal("", new RegionSettings(path).Load());
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }
}
