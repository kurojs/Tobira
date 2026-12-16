using Tobira.Core.Catalog;

namespace Tobira.Core.Tests.Catalog;

public class RecentSearchesTests
{
    [Fact]
    public void Add_PutsNewestFirst_AndDropsDuplicatesIgnoringCase()
    {
        var stored = RecentSearches.Add(null, "jazz");
        stored = RecentSearches.Add(stored, "history");
        stored = RecentSearches.Add(stored, "JAZZ");

        Assert.Equal(new[] { "JAZZ", "history" }, RecentSearches.Parse(stored));
    }

    [Fact]
    public void Add_KeepsOnlyTheLatestEight_AndIgnoresBlank()
    {
        var stored = string.Empty;
        for (var i = 0; i < 12; i++)
        {
            stored = RecentSearches.Add(stored, $"term {i}");
        }

        stored = RecentSearches.Add(stored, "   ");

        var terms = RecentSearches.Parse(stored);
        Assert.Equal(RecentSearches.Max, terms.Count);
        Assert.Equal("term 11", terms[0]);
    }

    [Fact]
    public void Remove_DeletesOneTerm()
    {
        var stored = RecentSearches.Add(RecentSearches.Add(null, "a"), "b");

        Assert.Equal(new[] { "b" }, RecentSearches.Parse(RecentSearches.Remove(stored, "A")));
    }
}
