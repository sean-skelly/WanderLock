using BLEUnlockWin.Model.Services;
using System.Net.Http;
using System.Net.Http.Headers;

namespace BLEUnlockWin.Platform;

/// <summary>
/// The latest release from GitHub's REST API, unauthenticated, as the macOS app reads it. A private repository
/// answers 404 here, so checks stay off until the repository is public (PLAN §6 decision 11).
/// </summary>
public sealed class GitHubReleaseSource : IReleaseSource
{
    private readonly HttpClient _http;
    private readonly Uri _latestRelease;

    /// <param name="repository">"owner/name".</param>
    public GitHubReleaseSource(HttpClient http, string repository)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        var parts = (repository ?? "").Split('/');
        if (parts.Length != 2 || parts.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Expected \"owner/name\".", nameof(repository));
        _latestRelease = new Uri($"https://api.github.com/repos/{parts[0]}/{parts[1]}/releases/latest");
    }

    public async Task<string> GetLatestReleaseJsonAsync(CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, _latestRelease);
        // GitHub requires a User-Agent; a generic client name, nothing about the user.
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("BLEUnlockWin", "1"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        // macOS: reloadIgnoringLocalAndRemoteCacheData.
        request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };

        using var response = await _http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancellationToken);
    }
}
