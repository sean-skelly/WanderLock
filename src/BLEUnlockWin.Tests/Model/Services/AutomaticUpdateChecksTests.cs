using BLEUnlockWin.Model.Proximity;
using BLEUnlockWin.Model.Services;
using Moq;
using Xunit;

namespace BLEUnlockWin.Tests.Model.Services;

/// <summary>
/// <see cref="AutomaticUpdateChecks"/> runs the daily check when the app starts and two seconds after each
/// unlock, as the macOS app does (<c>applicationDidFinishLaunching</c>, <c>onUnlock</c>).
/// </summary>
public class AutomaticUpdateChecksTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BLEUnlockWinTests", Guid.NewGuid().ToString("N"));
    private readonly SettingsService _settings;
    private readonly Mock<IReleaseSource> _source = new();
    private readonly Mock<ISessionEvents> _session = new();
    private readonly List<TimeSpan> _delays = new();
    private DateTimeOffset _now = new(2026, 12, 12, 9, 0, 0, TimeSpan.Zero);
    private readonly AutomaticUpdateChecks _checks;

    public AutomaticUpdateChecksTests()
    {
        _settings = new SettingsService(Path.Combine(_dir, "settings.json"), new XorProtector());
        _source.Setup(s => s.GetLatestReleaseJsonAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync("""{"tag_name":"v1.2.0","html_url":"https://github.com/owner/repo/r"}""");
        var checker = new UpdateChecker(_source.Object, _settings, "1.2.0", () => _now, Mock.Of<IToastNotifier>(), TestStrings.English);
        _checks = new AutomaticUpdateChecks(checker, _session.Object, (delay, _) =>
        {
            _delays.Add(delay);
            return Task.CompletedTask;
        });
    }

    public void Dispose()
    {
        _checks.Dispose();
        _settings.Dispose();
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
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

        _session.Raise(s => s.Unlocked += null, EventArgs.Empty);
        await _checks.LastCheck;

        Assert.Equal([TimeSpan.FromSeconds(2)], _delays);
        VerifyChecks(2);
    }

    [Fact]
    public async Task Unlock_WithinADay_DoesNotContactGitHubAgain()
    {
        await _checks.StartAsync();

        _session.Raise(s => s.Unlocked += null, EventArgs.Empty);
        await _checks.LastCheck;

        VerifyChecks(1);
    }

    [Fact]
    public async Task Dispose_StopsListeningForUnlocks()
    {
        await _checks.StartAsync();
        _now += TimeSpan.FromDays(1);
        _checks.Dispose();

        _session.Raise(s => s.Unlocked += null, EventArgs.Empty);

        Assert.Empty(_delays);
        VerifyChecks(1);
    }
}
