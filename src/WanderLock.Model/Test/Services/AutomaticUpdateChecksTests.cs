namespace WanderLock.Test.Services;

/// <summary>
/// <see cref="AutomaticUpdateChecks"/> runs the daily check when the app starts and two seconds after each
/// unlock, as the macOS app does (<c>applicationDidFinishLaunching</c>, <c>onUnlock</c>).
/// </summary>
public sealed class AutomaticUpdateChecksTests : IDisposable
{
    private readonly SettingsService _settings;
    private readonly Mock<IReleaseSource> _source = new();
    private readonly Mock<IToastNotifier> _toasts = new();
    private readonly List<TimeSpan> _delays = [];
    private DateTimeOffset _now = new(2026, 12, 12, 9, 0, 0, TimeSpan.Zero);
    private readonly AutomaticUpdateChecks _checks;

    public AutomaticUpdateChecksTests()
    {
        _settings = new SettingsService(new InMemorySettingsStore(), NoLog.Instance);
        _settings.Change(s => s.CheckForUpdatesAutomatically = true); // off by default
        _source.Setup(s => s.GetLatestReleaseJsonAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(/*lang=json,strict*/ """{"tag_name":"v1.2.0","html_url":"https://github.com/owner/repo/r"}""");
        var checker = new UpdateChecker(_source.Object, _settings, "1.2.0", [".exe", ".msi"], () => _now, _toasts.Object, TestStrings.English, NoLog.Instance);
        _checks = new AutomaticUpdateChecks(checker, (delay, _) =>
        {
            _delays.Add(delay);
            return Task.CompletedTask;
        });
    }

    public void Dispose()
    {
        _checks.Dispose();
    }

    private void VerifyChecks(int times) =>
        _source.Verify(s => s.GetLatestReleaseJsonAsync(It.IsAny<CancellationToken>()), Times.Exactly(times));

    [Fact]
    public async Task Start_ChecksRightAway()
    {
        await _checks.StartAsync();

        VerifyChecks(1);
        Assert.Empty(_delays);
    }

    [Fact]
    public async Task Unlock_ChecksAfterTwoSeconds_WhenDue()
    {
        await _checks.StartAsync();
        _now += TimeSpan.FromDays(1);

        _checks.SessionUnlocked();
        await _checks.LastCheck;

        Assert.Equal([TimeSpan.FromSeconds(2)], _delays);
        VerifyChecks(2);
    }

    [Fact]
    public async Task Unlock_WithinADay_DoesNotContactGitHubAgain()
    {
        await _checks.StartAsync();

        _checks.SessionUnlocked();
        await _checks.LastCheck;

        VerifyChecks(1);
    }

    [Fact]
    public void Unlock_BeforeStart_StartsNoCheck()
    {
        _now += TimeSpan.FromDays(1);

        _checks.SessionUnlocked();

        Assert.Empty(_delays);
        VerifyChecks(0);
    }

    [Fact]
    public async Task Dispose_StopsChecksAfterUnlocks()
    {
        await _checks.StartAsync();
        _now += TimeSpan.FromDays(1);
        _checks.Dispose();

        _checks.SessionUnlocked();

        Assert.Empty(_delays);
        VerifyChecks(1);
    }

    [Fact]
    public async Task TheNotification_GoesWhenTheAppQuits_AndAtTheNextStart() // UPD-26
    {
        await _checks.StartAsync();
        VerifyRemoved(1); // left by a run that crashed: a click on it would do nothing

        _checks.Dispose();
        _checks.Dispose(); // again is harmless
        VerifyRemoved(2);
    }

    [Fact]
    public void WithoutStarting_NoNotificationIsTouched()
    {
        _checks.Dispose();

        VerifyRemoved(0);
    }

    private void VerifyRemoved(int times) =>
        _toasts.Verify(t => t.Remove(UpdateChecker.ToastTag), Times.Exactly(times));

    [Fact]
    public async Task Quitting_DuringTheWaitAfterAnUnlock_EndsTheCheckQuietly()
    {
        var checker = new UpdateChecker(_source.Object, _settings, "1.2.0", [".exe", ".msi"], () => _now, Mock.Of<IToastNotifier>(), TestStrings.English, NoLog.Instance);
        using var checks = new AutomaticUpdateChecks(checker); // the real two-second wait
        await checks.StartAsync();
        _now += TimeSpan.FromDays(1);
        checks.SessionUnlocked();

        checks.Dispose();

        await checks.LastCheck.WaitAsync(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken); // ends without the wait, and without throwing
        VerifyChecks(1); // only the startup check
    }
}
