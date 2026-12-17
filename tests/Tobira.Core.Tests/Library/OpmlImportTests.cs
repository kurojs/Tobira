using Tobira.Core.Library;

namespace Tobira.Core.Tests.Library;

/// <summary>H8: OPML import reports what it did and accepts the shapes other apps write.</summary>
public sealed class OpmlImportTests : IAsyncLifetime
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "tobira-tests", Guid.NewGuid().ToString("N"));

    // What Pocket Casts, Overcast and similar apps write: a head, folders, mixed attribute case, one broken entry.
    private const string ForeignExport = """
        <?xml version="1.0" encoding="UTF-8"?>
        <opml version="1.0">
          <head><title>Subscriptions</title><dateCreated>Mon, 14 Dec 2026 10:00:00 GMT</dateCreated></head>
          <body>
            <outline text="feeds">
              <outline type="rss" text="Alpha" title="Alpha" xmlUrl="https://example.com/alpha.xml" htmlUrl="https://example.com"/>
              <outline type="rss" text="Beta" XMLURL="https://example.com/beta.rss"/>
              <outline type="rss" text="Gamma" xmlurl="https://example.com/gamma"/>
              <outline type="rss" text="Broken" xmlUrl="not a url"/>
              <outline type="rss" text="Alpha again" xmlUrl="https://example.com/alpha.xml"/>
            </outline>
          </body>
        </opml>
        """;

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(_directory);
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        try
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
        }

        return Task.CompletedTask;
    }

    [Fact]
    public void Parse_counts_unusable_addresses_but_not_folders_or_repeats()
    {
        var parsed = Opml.Parse(ForeignExport);

        Assert.Equal(3, parsed.Feeds.Count);
        Assert.Equal(1, parsed.Skipped);
        Assert.Equal("Beta", parsed.Feeds[1].Title);
    }

    [Fact]
    public async Task Import_reports_added_already_followed_and_skipped()
    {
        await using var repository = new SqliteLibraryRepository(Path.Combine(_directory, "library.db"));
        await repository.InitializeAsync();
        var feeds = new LibraryFeeds(repository, fetcher: null!);

        var first = await feeds.ImportOpmlDetailedAsync(ForeignExport);
        Assert.Equal(new OpmlImportResult(3, 0, 1), first);
        Assert.Equal(3, (await repository.GetSubscriptionsAsync()).Count);

        var second = await feeds.ImportOpmlDetailedAsync(ForeignExport);
        Assert.Equal(new OpmlImportResult(0, 3, 1), second);
        Assert.Equal(3, (await repository.GetSubscriptionsAsync()).Count);
    }

    [Fact]
    public async Task Export_then_import_into_an_empty_library_restores_the_subscriptions()
    {
        await using var source = new SqliteLibraryRepository(Path.Combine(_directory, "a.db"));
        await source.InitializeAsync();
        await new LibraryFeeds(source, null!).ImportOpmlDetailedAsync(ForeignExport);
        var xml = await new LibraryFeeds(source, null!).ExportOpmlAsync();

        await using var target = new SqliteLibraryRepository(Path.Combine(_directory, "b.db"));
        await target.InitializeAsync();
        var result = await new LibraryFeeds(target, null!).ImportOpmlDetailedAsync(xml);

        Assert.Equal(new OpmlImportResult(3, 0, 0), result);
    }
}
