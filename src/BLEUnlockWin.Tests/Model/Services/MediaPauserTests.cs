using BLEUnlockWin.Model;
using BLEUnlockWin.Model.Proximity;
using BLEUnlockWin.Model.Services;
using Xunit;

namespace BLEUnlockWin.Tests.Model.Services;

/// <summary>
/// Pause media while locked (macOS "Pause Now Playing while Locked", AppDelegate.pauseNowPlaying /
/// playNowPlaying): pause what is playing when the app locks the PC, and resume only that after unlocking.
/// </summary>
public class MediaPauserTests
{
    private static readonly Guid Phone = Guid.Parse("00000000-0000-0000-0000-000000000001");

    private TimeSpan _now = TimeSpan.FromSeconds(1000);
    private readonly FakeMedia _media = new();
    private readonly FakeSessionEvents _session = new();
    private readonly Settings _settings = new() { DelayToLock = 2000, PauseMediaWhileLocked = true };
    private readonly ProximityMonitor _monitor;
    private ProximityAutomationEngine _engine = null!;

    public MediaPauserTests()
    {
        _monitor = new ProximityMonitor(() => _now, _settings);
        _monitor.SetMonitoredDevices([Phone]);
    }

    private sealed class FakeMedia : IMediaSessions
    {
        public readonly HashSet<string> Playing = ["Spotify", "Edge"];
        public readonly List<string> Resumed = new();
        public bool Throw;

        public Task<IReadOnlyList<string>> PausePlayingAsync()
        {
            if (Throw)
                throw new InvalidOperationException("SMTC unavailable");
            IReadOnlyList<string> paused = Playing.Order().ToList();
            Playing.Clear();
            return Task.FromResult(paused);
        }

        public Task ResumeAsync(IReadOnlyCollection<string> sessions)
        {
            if (Throw)
                throw new InvalidOperationException("SMTC unavailable");
            Resumed.AddRange(sessions.Order());
            return Task.CompletedTask;
        }
    }

    private sealed class FakeSessionEvents : ISessionEvents
    {
        public event EventHandler? Unlocked;
        public void RaiseUnlocked() => Unlocked?.Invoke(this, EventArgs.Empty);
    }

    private sealed class NoWorkstation : IWorkstation
    {
        public bool IsLocked => false;
        public void Lock() { }
        public void StartScreensaver() { }
        public void TurnOffDisplay() { }
        public void WakeDisplay() { }
    }

    private sealed class LongIdle : IIdleTimeSource
    {
        public TimeSpan GetIdleTime() => TimeSpan.FromHours(1);
    }

    private MediaPauser Create(bool isDryRun = false)
    {
        _engine = new ProximityAutomationEngine(_monitor, new LongIdle(), new NoWorkstation(), _settings);
        return new MediaPauser(_engine, _session, _media, () => _settings, isDryRun);
    }

    private void Samples(int rssi, int from, int to)
    {
        for (var t = from; t <= to; t++)
        {
            _now = TimeSpan.FromSeconds(1000 + t);
            _monitor.OnSample(Phone, rssi);
        }
    }

    [Fact]
    public void AutomaticLock_PausesPlayingMedia_AndUnlockResumesIt()
    {
        using var pauser = Create();

        Samples(-90, 0, 10);
        Assert.Empty(_media.Playing);

        _session.RaiseUnlocked();
        Assert.Equal(["Edge", "Spotify"], _media.Resumed);
    }

    [Fact]
    public void Unlock_ResumesOnlyOnce()
    {
        using var pauser = Create();
        Samples(-90, 0, 10);

        _session.RaiseUnlocked();
        _session.RaiseUnlocked();

        Assert.Equal(2, _media.Resumed.Count);
    }

    [Fact]
    public void UnlockWithoutAnAppLock_ResumesNothing()
    {
        using var pauser = Create();

        _session.RaiseUnlocked();

        Assert.Empty(_media.Resumed);
    }

    [Fact]
    public void SettingOff_DoesNothing()
    {
        _settings.PauseMediaWhileLocked = false;
        using var pauser = Create();

        Samples(-90, 0, 10);

        Assert.Equal(2, _media.Playing.Count);
    }

    [Fact]
    public void DryRun_DoesNotPause()
    {
        using var pauser = Create(isDryRun: true);

        Samples(-90, 0, 10);

        Assert.Equal(2, _media.Playing.Count);
    }

    [Fact]
    public void ManualLock_Pauses()
    {
        using var pauser = Create();

        pauser.PauseForLock();

        Assert.Empty(_media.Playing);
    }

    [Fact]
    public void BlankScreen_ReturningResumes()
    {
        _settings.UnlockStrategy = UnlockStrategy.BlankScreen;
        using var pauser = Create();

        Samples(-90, 0, 10); // display off, media paused
        Assert.Empty(_media.Playing);

        Samples(-50, 11, 20); // back: no session unlock, the display just comes back on
        Assert.Equal(["Edge", "Spotify"], _media.Resumed);
    }

    [Fact]
    public void MediaErrors_AreSwallowed()
    {
        _media.Throw = true;
        using var pauser = Create();

        Samples(-90, 0, 10);
        _session.RaiseUnlocked();

        Assert.Empty(_media.Resumed);
    }

    [Fact]
    public void Dispose_StopsListening()
    {
        var pauser = Create();
        pauser.Dispose();

        Samples(-90, 0, 10);

        Assert.Equal(2, _media.Playing.Count);
    }
}
