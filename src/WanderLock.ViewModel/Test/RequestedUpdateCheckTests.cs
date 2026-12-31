namespace WanderLock.ViewModel.Test;

/// <summary>
/// A check that the user asked for, in the menu or by clicking the notification about a new version: it always asks
/// GitHub, and shows one result at a time.
/// </summary>
public sealed class RequestedUpdateCheckTests : IDisposable
{
    private readonly Mock<IReleaseSource> _releases = new();
    private readonly Mock<IToastNotifier> _toasts = new();
    private readonly Mock<ITrayHost> _host = new();
    private readonly List<UpdateCheckResult> _shown = [];
    private readonly RequestedUpdateCheck _check;

    public RequestedUpdateCheckTests()
    {
        Release("v1.3.0");
        _host.Setup(h => h.ShowUpdateResult(It.IsAny<UpdateCheckResult>())).Callback<UpdateCheckResult>(_shown.Add);
        var updates = new UpdateChecker(_releases.Object, new SettingsService(new InMemorySettingsStore(), NoLog.Instance), "1.2.0", [".exe"],
            () => DateTimeOffset.Now, _toasts.Object, TestStrings.English, NoLog.Instance);
        _check = new RequestedUpdateCheck(updates, _host.Object, _toasts.Object);
        _check.Start();
    }

    public void Dispose() => _check.Dispose();

    private void Release(string tag) =>
        _releases.Setup(r => r.GetLatestReleaseJsonAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            $$"""{"tag_name":"{{tag}}","html_url":"https://github.com/owner/repo/r"}""");

    private void Click(string tag = UpdateChecker.ToastTag) => _toasts.Raise(t => t.Clicked += null, tag);

    [Fact]
    public void ClickingTheNotification_AsksGitHubAgain_AndShowsTheResult() // UPD-25
    {
        Release("v1.4.0"); // newer than the version that the notification was about

        Click();

        Assert.Equal((UpdateCheckStatus.Available, "v1.4.0"), (Assert.Single(_shown).Status, _shown[0].Version));
    }

    [Fact]
    public void ClickingAnOldNotification_ShowsThatThisVersionIsUpToDate() // UPD-25
    {
        Release("v1.2.0"); // the notification was about a version that is installed by now

        Click();

        Assert.Equal(UpdateCheckStatus.UpToDate, Assert.Single(_shown).Status);
    }

    [Fact]
    public void ClickingTheNotificationWhileOffline_ShowsThatTheCheckFailed() // UPD-25, UPD-3
    {
        _releases.Setup(r => r.GetLatestReleaseJsonAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException("offline"));

        Click();

        Assert.Equal(UpdateCheckStatus.Failed, Assert.Single(_shown).Status);
    }

    [Fact]
    public void ClickingAnotherNotification_ChecksNothing()
    {
        Click(LockNotifier.LockTag);

        Assert.Empty(_shown);
        _releases.VerifyNoOtherCalls();
    }

    [Fact]
    public void ClicksWhileTheResultIsShown_OpenNoSecondOne()
    {
        _host.Setup(h => h.ShowUpdateResult(It.IsAny<UpdateCheckResult>())).Callback<UpdateCheckResult>(result =>
        {
            _shown.Add(result);
            if (_shown.Count == 1)
                Click(); // the dialog runs until it is closed, and clicks still arrive
        });

        Click();
        Assert.Single(_shown);

        Click(); // it is closed now
        Assert.Equal(2, _shown.Count);
    }

    [Fact]
    public async Task ClicksWhileGitHubIsAsked_OpenNoSecondResult()
    {
        var answer = new TaskCompletionSource<string>();
        _releases.Setup(r => r.GetLatestReleaseJsonAsync(It.IsAny<CancellationToken>())).Returns(answer.Task);

        var first = _check.RunAsync();
        Click();
        answer.SetResult("""{"tag_name":"v1.3.0","html_url":"https://github.com/owner/repo/r"}""");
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

    [Fact]
    public void Starting_RemovesANotificationThatAnEarlierRunLeft() // UPD-26
    {
        // After a crash or a restart of the PC it can still be in the notification center, where a click would do nothing.
        _toasts.Verify(t => t.Remove(UpdateChecker.ToastTag), Times.Once());
    }

    [Fact]
    public void Quitting_RemovesTheNotification_AndAClickDoesNothing() // UPD-26
    {
        _toasts.Invocations.Clear();

        _check.Dispose();
        _check.Dispose(); // again is harmless
        Click();

        _toasts.Verify(t => t.Remove(UpdateChecker.ToastTag), Times.Once());
        Assert.Empty(_shown);
    }

    [Fact]
    public void WithoutStarting_NoNotificationIsTouched()
    {
        var toasts = new Mock<IToastNotifier>();
        var updates = new UpdateChecker(_releases.Object, new SettingsService(new InMemorySettingsStore(), NoLog.Instance), "1.2.0", [".exe"],
            () => DateTimeOffset.Now, toasts.Object, TestStrings.English, NoLog.Instance);

        new RequestedUpdateCheck(updates, _host.Object, toasts.Object).Dispose();

        toasts.Verify(t => t.Remove(It.IsAny<string>()), Times.Never());
    }
}