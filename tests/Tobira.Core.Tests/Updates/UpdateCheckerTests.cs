using System.Net;
using System.Text.Json;
using Tobira.Core.Updates;

namespace Tobira.Core.Tests.Updates;

public class UpdateCheckerTests
{
    private static readonly AppVersion Current = new(0, 1, 0);

    private const string Repo = "https://github.com/kurojs/Tobira";

    private static string Release(
        string tag = "v0.2.0",
        bool draft = false,
        bool prerelease = false,
        string? installer = null,
        string? checksum = null,
        bool includeChecksum = true,
        string? page = null,
        string body = "Fixes and a new look.")
    {
        var version = tag.TrimStart('v');
        var installerUrl = installer ?? $"{Repo}/releases/download/{tag}/Tobira-Setup-{version}.exe";
        var assets = new List<object>
        {
            new { name = $"Tobira-Setup-{version}.exe", browser_download_url = installerUrl, size = 130_000_000L },
        };
        if (includeChecksum)
        {
            assets.Add(new { name = $"Tobira-Setup-{version}.exe.sha256", browser_download_url = checksum ?? installerUrl + ".sha256", size = 90L });
        }

        return JsonSerializer.Serialize(new
        {
            tag_name = tag,
            name = $"Tobira {version}",
            body,
            html_url = page ?? $"{Repo}/releases/tag/{tag}",
            draft,
            prerelease,
            assets,
        });
    }

    [Fact]
    public void Offers_a_newer_release_with_everything_needed_to_install_it()
    {
        var update = UpdateChecker.Parse(Release(), Current);

        Assert.NotNull(update);
        Assert.Equal(new AppVersion(0, 2, 0), update.Version);
        Assert.Equal("Tobira 0.2.0", update.Title);
        Assert.Equal("Fixes and a new look.", update.Notes);
        Assert.Equal($"{Repo}/releases/tag/v0.2.0", update.ReleaseUrl.AbsoluteUri);
        Assert.Equal($"{Repo}/releases/download/v0.2.0/Tobira-Setup-0.2.0.exe", update.InstallerUrl.AbsoluteUri);
        Assert.Equal(update.InstallerUrl.AbsoluteUri + ".sha256", update.ChecksumUrl.AbsoluteUri);
        Assert.Equal(130_000_000L, update.Size);
    }

    [Theory]
    [InlineData("v0.1.0")]
    [InlineData("v0.0.9")]
    public void Offers_nothing_when_the_release_is_not_newer(string tag) =>
        Assert.Null(UpdateChecker.Parse(Release(tag), Current));

    [Fact]
    public void Ignores_drafts_and_pre_releases()
    {
        Assert.Null(UpdateChecker.Parse(Release(draft: true), Current));
        Assert.Null(UpdateChecker.Parse(Release(prerelease: true), Current));
        Assert.Null(UpdateChecker.Parse(Release(tag: "v0.3.0-beta.1"), Current));
    }

    [Fact]
    public void A_pre_release_build_is_offered_its_own_final_release()
    {
        var beta = new AppVersion(0, 2, 0, "beta.1");
        Assert.NotNull(UpdateChecker.Parse(Release("v0.2.0"), beta));
    }

    [Fact]
    public void Needs_the_checksum_file_next_to_the_installer() =>
        Assert.Null(UpdateChecker.Parse(Release(includeChecksum: false), Current));

    [Fact]
    public void Needs_the_checksum_to_belong_to_the_same_installer() =>
        Assert.Null(UpdateChecker.Parse(Release(checksum: $"{Repo}/releases/download/v0.1.5/Tobira-Setup-0.1.5.exe.sha256"), Current));

    [Theory]
    [InlineData("https://evil.example/releases/download/v0.2.0/Tobira-Setup-0.2.0.exe")]
    [InlineData("https://github.com/someone-else/Tobira/releases/download/v0.2.0/Tobira-Setup-0.2.0.exe")]
    [InlineData("https://github.com/kurojs/Tobira-fork/releases/download/v0.2.0/Tobira-Setup-0.2.0.exe")]
    [InlineData("http://github.com/kurojs/Tobira/releases/download/v0.2.0/Tobira-Setup-0.2.0.exe")]
    [InlineData("https://github.com/kurojs/Tobira/raw/main/Tobira-Setup-0.2.0.exe")]
    public void Refuses_installers_that_do_not_come_from_this_repository_releases(string installer) =>
        Assert.Null(UpdateChecker.Parse(Release(installer: installer), Current));

    [Fact]
    public void Refuses_a_release_page_outside_this_repository() =>
        Assert.Null(UpdateChecker.Parse(Release(page: "https://evil.example/releases/tag/v0.2.0"), Current));

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"tag_name\": 7}")]
    public void Survives_responses_that_are_not_a_release(string json) =>
        Assert.Null(UpdateChecker.Parse(json, Current));

    [Fact]
    public void Cuts_very_long_release_notes()
    {
        var update = UpdateChecker.Parse(Release(body: new string('x', 10_000)), Current);

        Assert.NotNull(update);
        Assert.True(update.Notes.Length <= 4001);
        Assert.EndsWith("…", update.Notes);
    }

    [Fact]
    public async Task Asks_the_latest_release_endpoint_and_returns_the_update()
    {
        var handler = new StubHandler(HttpStatusCode.OK, Release());
        using var http = new HttpClient(handler);

        var update = await UpdateChecker.CheckAsync(http, Current);

        Assert.NotNull(update);
        Assert.Equal(AppInfo.LatestReleaseApi, handler.Requested?.AbsoluteUri);
        Assert.Contains("application/vnd.github+json", handler.Accept);
        Assert.Equal("Tobira/0.1.0", handler.UserAgent);
    }

    [Fact]
    public async Task A_missing_release_is_not_an_error()
    {
        using var http = new HttpClient(new StubHandler(HttpStatusCode.NotFound, "{}"));

        Assert.Null(await UpdateChecker.CheckAsync(http, Current));
    }

    [Fact]
    public async Task A_server_error_is_reported_to_the_caller()
    {
        using var http = new HttpClient(new StubHandler(HttpStatusCode.InternalServerError, "oops"));

        await Assert.ThrowsAsync<HttpRequestException>(() => UpdateChecker.CheckAsync(http, Current));
    }

    private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public Uri? Requested { get; private set; }

        public string Accept { get; private set; } = string.Empty;

        public string UserAgent { get; private set; } = string.Empty;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requested = request.RequestUri;
            Accept = string.Join(',', request.Headers.Accept.Select(a => a.MediaType));
            UserAgent = request.Headers.UserAgent.ToString();
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }
}
