using BLEUnlockWin.Model;
using BLEUnlockWin.Model.Proximity;
using BLEUnlockWin.Model.Services;
using Moq;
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
    private readonly Mock<ISessionEvents> _session = new();
    private readonly Settings _settings = new() { DelayToLock = 2000, PauseMediaWhileLocked = true };
    private readonly ProximityMonitor _monitor;
    private ProximityAutomationEngine _engine = null!;
    private ManualLock _manualLock = null!;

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

    private MediaPauser Create(bool isDryRun = false)
    {
        _engine = new ProximityAutomationEngine(_monitor, Mock.Of<IIdleTimeSource>(i => i.GetIdleTime() == TimeSpan.FromHours(1)), Mock.Of<IWorkstation>(w => w.IsSimulated == isDryRun), _settings);
        _manualLock = new ManualLock(Mock.Of<IWorkstation>(), () => _settings);
        return new MediaPauser(_engine, _manualLock, _session.Object, _media, () => _settings);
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

        _session.Raise(s => s.Unlocked += null, EventArgs.Empty);
        Assert.Equal(["Edge", "Spotify"], _media.Resumed);
    }

    [Fact]
    public void Unlock_ResumesOnlyOnce()
    {
        using var pauser = Create();
        Samples(-90, 0, 10);

        _session.Raise(s => s.Unlocked += null, EventArgs.Empty);
        _session.Raise(s => s.Unlocked += null, EventArgs.Empty);

        Assert.Equal(2, _media.Resumed.Count);
    }

    [Fact]
    public void UnlockWithoutAnAppLock_ResumesNothing()
    {
        using var pauser = Create();

        _session.Raise(s => s.Unlocked += null, EventArgs.Empty);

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

        _manualLock.LockNow();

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
        _session.Raise(s => s.Unlocked += null, EventArgs.Empty);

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
