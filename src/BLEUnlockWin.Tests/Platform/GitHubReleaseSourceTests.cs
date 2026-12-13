using BLEUnlockWin.Platform;
using System.Net;
using System.Net.Http;
using Xunit;

namespace BLEUnlockWin.Tests.Platform;

/// <summary>
/// <see cref="GitHubReleaseSource"/> asks GitHub's REST API for the latest release, as the macOS app does.
/// </summary>
public class GitHubReleaseSourceTests
{
    private sealed class RecordingHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public HttpRequestMessage? Request;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }

    [Fact]
    public async Task GetLatestReleaseJson_AsksForTheRepositorysLatestRelease()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK, """{"tag_name":"v1"}""");
        var source = new GitHubReleaseSource(new HttpClient(handler), "owner/repo");

        var json = await source.GetLatestReleaseJsonAsync(TestContext.Current.CancellationToken);

        Assert.Equal("""{"tag_name":"v1"}""", json);
        Assert.Equal(new Uri("https://api.github.com/repos/owner/repo/releases/latest"), handler.Request?.RequestUri);
        Assert.Equal("BLEUnlockWin", handler.Request?.Headers.UserAgent.Single().Product?.Name);
        Assert.Contains(handler.Request!.Headers.Accept, a => a.MediaType == "application/vnd.github+json");
        Assert.True(handler.Request.Headers.CacheControl?.NoCache);
    }

    [Fact]
    public async Task GetLatestReleaseJson_NotFound_Throws()
    {
        // What a private repository looks like without a token.
        var source = new GitHubReleaseSource(new HttpClient(new RecordingHandler(HttpStatusCode.NotFound, "{}")), "owner/repo");

        var error = await Assert.ThrowsAsync<HttpRequestException>(
            () => source.GetLatestReleaseJsonAsync(TestContext.Current.CancellationToken));

        Assert.Equal(HttpStatusCode.NotFound, error.StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("owner")]
    [InlineData("owner/repo/extra")]
    public void Constructor_RejectsARepositoryThatIsNotOwnerSlashName(string repository)
    {
        Assert.Throws<ArgumentException>(() => new GitHubReleaseSource(new HttpClient(), repository));
    }
}
