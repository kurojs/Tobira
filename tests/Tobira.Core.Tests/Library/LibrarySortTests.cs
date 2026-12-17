using Tobira.Core.Library;

namespace Tobira.Core.Tests.Library;

public class LibrarySortTests
{
    private sealed record Row(string Title, string? Show, DateTimeOffset? Date);

    private static readonly Row[] Rows =
    {
        new("Beta", "News", new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero)),
        new("alpha", "Comedy", new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)),
        new("Gamma", null, null),
    };

    private static string Titles(LibraryOrder order, string filter = "") => string.Join(
        ",",
        LibrarySort.Apply(Rows, order, filter, r => r.Title, r => r.Show, r => r.Date).Select(r => r.Title));

    [Fact]
    public void Orders() 
    {
        Assert.Equal("Beta,alpha,Gamma", Titles(LibraryOrder.Default));
        Assert.Equal("alpha,Beta,Gamma", Titles(LibraryOrder.Oldest));
        Assert.Equal("alpha,Beta,Gamma", Titles(LibraryOrder.Title));
    }

    [Fact]
    public void Filters_by_title_or_show()
    {
        Assert.Equal("alpha", Titles(LibraryOrder.Default, "come"));
        Assert.Equal("Gamma", Titles(LibraryOrder.Default, " gam "));
    }
}
