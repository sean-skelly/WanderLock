namespace WanderLock.ViewModel.Test;

/// <summary>
/// A check that the user asked for, in the menu or by clicking the notification about a new version: it always asks
/// GitHub, and shows one result at a time.
/// </summary>
public sealed class RequestedUpdateCheckTests
{
    private readonly Mock<IReleaseSource> _releases = new();
    private readonly Mock<ITrayHost> _host = new();
    private readonly List<UpdateCheckResult> _shown = [];
    private readonly RequestedUpdateCheck _check;

    public RequestedUpdateCheckTests()
    {
        Release("v1.3.0");
        _host.Setup(h => h.ShowUpdateResult(It.IsAny<UpdateCheckResult>())).Callback<UpdateCheckResult>(_shown.Add);
        var updates = new UpdateChecker(_releases.Object, new SettingsService(new InMemorySettingsStore(), NoLog.Instance), "1.2.0", [".exe"],
            () => DateTimeOffset.Now, Mock.Of<IToastNotifier>(), TestStrings.English, NoLog.Instance);
        _check = new RequestedUpdateCheck(updates, _host.Object);
    }

    private void Release(string tag) =>
        _releases.Setup(r => r.GetLatestReleaseJsonAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            $$"""{"tag_name":"{{tag}}","html_url":"https://github.com/owner/repo/r"}""");

    [Theory]
    [InlineData("v1.4.0", UpdateCheckStatus.Available)] // newer than the version that the notification was about
    [InlineData("v1.2.0", UpdateCheckStatus.UpToDate)]  // that version is installed by now
    public async Task EachRequest_AsksGitHubAgain_AndShowsTheResult(string latest, UpdateCheckStatus expected) // UPD-25
    {
        await _check.RunAsync();
        Release(latest);

        await _check.RunAsync();

        Assert.Equal((expected, latest), (_shown[^1].Status, _shown[^1].Version));
    }

    [Fact]
    public async Task ARequestWhileOffline_ShowsThatTheCheckFailed() // UPD-3, UPD-25
    {
        _releases.Setup(r => r.GetLatestReleaseJsonAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException("offline"));

        await _check.RunAsync();

        Assert.Equal(UpdateCheckStatus.Failed, Assert.Single(_shown).Status);
    }

    [Fact]
    public async Task ARequestWhileTheResultIsShown_OpensNoSecondOne()
    {
        _host.Setup(h => h.ShowUpdateResult(It.IsAny<UpdateCheckResult>())).Callback<UpdateCheckResult>(result =>
        {
            _shown.Add(result);
            if (_shown.Count == 1)
                _ = _check.RunAsync(); // the dialog runs until it is closed, and clicks still arrive
        });

        await _check.RunAsync();
        Assert.Single(_shown);

        await _check.RunAsync(); // it is closed now
        Assert.Equal(2, _shown.Count);
    }

    [Fact]
    public async Task ARequestWhileGitHubIsAsked_OpensNoSecondResult()
    {
        var answer = new TaskCompletionSource<string>();
        _releases.Setup(r => r.GetLatestReleaseJsonAsync(It.IsAny<CancellationToken>())).Returns(answer.Task);

        var first = _check.RunAsync();
        await _check.RunAsync();
        answer.SetResult(/*lang=json,strict*/ """{"tag_name":"v1.3.0","html_url":"https://github.com/owner/repo/r"}""");
        await first;

        Assert.Single(_shown);
        _releases.Verify(r => r.GetLatestReleaseJsonAsync(It.IsAny<CancellationToken>()), Times.Once());
    }

    [Fact]
    public async Task AfterAResultThatCouldNotBeShown_TheNextRequestWorks()
    {
        _host.SetupSequence(h => h.ShowUpdateResult(It.IsAny<UpdateCheckResult>())).Throws(new InvalidOperationException("no window")).Pass();

        await Assert.ThrowsAsync<InvalidOperationException>(_check.RunAsync);
        await _check.RunAsync();

        _host.Verify(h => h.ShowUpdateResult(It.IsAny<UpdateCheckResult>()), Times.Exactly(2));
    }
}