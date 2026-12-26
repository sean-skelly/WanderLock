namespace BLEUnlock.Test.Services;

/// <summary>
/// Pause media while locked (macOS "Pause Now Playing while Locked", AppDelegate.pauseNowPlaying /
/// playNowPlaying): pause what is playing when the app locks the PC, and resume only that after unlocking.
/// </summary>
public class MediaPauserTests
{
    private static readonly Guid Phone = Guid.Parse("00000000-0000-0000-0000-000000000001");

    private TimeSpan _now = TimeSpan.FromSeconds(1000);
    private readonly FakeMedia _media = new();
    private readonly Settings _settings = new() { DelayToLock = 2000, PauseMediaWhileLocked = true };
    private readonly ProximityMonitor _monitor;

    public MediaPauserTests()
    {
        _monitor = new ProximityMonitor(() => _now, _settings);
        _monitor.SetMonitoredDevices([Phone]);
    }

    private sealed class FakeMedia : IMediaSessions
    {
        public readonly HashSet<string> Playing = ["Spotify", "Edge"];
        public readonly List<string> Resumed = [];
        public bool Throw;
        public bool ThrowOnResume;

        /// <summary>While set and not completed, a pause is still in progress (SMTC answers asynchronously).</summary>
        public TaskCompletionSource? PauseGate;

        public async Task<IReadOnlyList<string>> PausePlayingAsync()
        {
            if (Throw)
                throw new InvalidOperationException("SMTC unavailable");
            if (PauseGate is { } gate)
                await gate.Task.ConfigureAwait(false);
            IReadOnlyList<string> paused = [.. Playing.Order()];
            Playing.Clear();
            return paused;
        }

        public Task ResumeAsync(IReadOnlyCollection<string> sessions)
        {
            if (Throw || ThrowOnResume)
                throw new InvalidOperationException("SMTC unavailable");
            Resumed.AddRange(sessions.Order());
            return Task.CompletedTask;
        }
    }

    /// <summary>The pauser, with an engine that reports its locks and returns to it.</summary>
    private MediaPauser Create(bool isDryRun = false)
    {
        var pauser = new MediaPauser(_media, () => _settings);
        _ = new ProximityAutomationEngine(_monitor, Mock.Of<IIdleTimeSource>(i => i.GetIdleTime() == TimeSpan.FromHours(1)),
            Mock.Of<IWorkstation>(w => w.IsSimulated == isDryRun && w.Lock() && w.StartScreensaver()), _settings, pauser);
        return pauser;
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
        var pauser = Create();

        Samples(-90, 0, 10);
        Assert.Empty(_media.Playing);

        pauser.SessionUnlocked();
        Assert.Equal(["Edge", "Spotify"], _media.Resumed);
    }

    [Fact]
    public void Unlock_ResumesOnlyOnce()
    {
        var pauser = Create();
        Samples(-90, 0, 10);

        pauser.SessionUnlocked();
        pauser.SessionUnlocked();

        Assert.Equal(2, _media.Resumed.Count);
    }

    [Fact]
    public void UnlockWithoutAnAppLock_ResumesNothing()
    {
        var pauser = Create();

        pauser.SessionUnlocked();

        Assert.Empty(_media.Resumed);
    }

    [Fact]
    public void SettingOff_DoesNothing()
    {
        _settings.PauseMediaWhileLocked = false;
        Create();

        Samples(-90, 0, 10);

        Assert.Equal(2, _media.Playing.Count);
    }

    [Fact]
    public void DryRun_DoesNotPause()
    {
        Create(isDryRun: true);

        Samples(-90, 0, 10);

        Assert.Equal(2, _media.Playing.Count);
    }

    [Fact]
    public void ManualLock_Pauses()
    {
        var pauser = Create();

        pauser.ManuallyLocked(LockOutcome.SessionLocked);

        Assert.Empty(_media.Playing);
    }

    [Fact]
    public void BlankScreen_ReturningResumes()
    {
        _settings.UnlockStrategy = UnlockStrategy.BlankScreen;
        Create();

        Samples(-90, 0, 10); // display off, media paused
        Assert.Empty(_media.Playing);

        Samples(-50, 11, 20); // back: no session unlock, the display just comes back on
        Assert.Equal(["Edge", "Spotify"], _media.Resumed);
    }

    [Fact]
    public void LockStrategy_TheReturn_DoesNotResume_UntilTheSessionIsUnlocked()
    {
        var pauser = Create();
        Samples(-90, 0, 10); // locked, media paused

        Samples(-50, 11, 20); // back, but the PC is still locked
        Assert.Empty(_media.Resumed);

        pauser.SessionUnlocked();
        Assert.Equal(["Edge", "Spotify"], _media.Resumed);
    }

    [Fact]
    public void BlankScreen_ThenLockScreenNow_TheReturnDoesNotResume_UntilTheSessionIsUnlocked()
    {
        _settings.UnlockStrategy = UnlockStrategy.BlankScreen;
        var pauser = Create();
        Samples(-90, 0, 10); // display off, media paused
        pauser.ManuallyLocked(LockOutcome.SessionLocked); // then the session is locked as well

        Samples(-50, 11, 20);
        Assert.Empty(_media.Resumed);

        pauser.SessionUnlocked();
        Assert.Equal(["Edge", "Spotify"], _media.Resumed);
    }

    [Fact]
    public Task AnUnlockBeforeThePauseHasFinished_StillResumesWhatWasPaused() => Task.Run(() =>
    {
        // Run without a synchronization context, so every continuation runs at once when the pause finishes.
        _media.PauseGate = new TaskCompletionSource();
        var pauser = Create();
        pauser.ManuallyLocked(LockOutcome.SessionLocked);

        pauser.SessionUnlocked(); // unlocked again before Windows has answered the pause
        _media.PauseGate.SetResult();

        Assert.Equal(["Edge", "Spotify"], _media.Resumed);
    }, TestContext.Current.CancellationToken);

    [Fact]
    public void MediaErrors_AreSwallowed()
    {
        _media.Throw = true;
        var pauser = Create();

        Samples(-90, 0, 10);
        pauser.SessionUnlocked();

        Assert.Empty(_media.Resumed);
    }

    [Fact]
    public void APauseThatFailed_DoesNotStopLaterLocksFromResuming()
    {
        // Each resume first waits for the pauses before it: a failed one must not fail every resume after it.
        _media.Throw = true;
        var pauser = Create();
        Samples(-90, 0, 10);
        pauser.SessionUnlocked();

        _media.Throw = false;
        Samples(-55, 11, 15);
        Samples(-90, 16, 30);
        pauser.SessionUnlocked();

        Assert.Equal(["Edge", "Spotify"], _media.Resumed);
    }

    [Fact]
    public void AResumeThatFails_IsSwallowed_AndTheNextLockPausesAgain()
    {
        _media.ThrowOnResume = true;
        var pauser = Create();
        Samples(-90, 0, 10);

        pauser.SessionUnlocked(); // throws inside: nothing resumed, nothing kept to resume later

        _media.ThrowOnResume = false;
        _media.Playing.Add("Music");
        Samples(-55, 11, 15);
        Samples(-90, 16, 30);
        pauser.SessionUnlocked();
        Assert.Equal(["Music"], _media.Resumed);
    }

    // ----- The screensaver, which may or may not lock the session -----

    [Fact]
    public void AScreensaverThatLocksNothing_TheReturnResumes()
    {
        _settings.UseScreensaverToLock = true;
        Create();
        Samples(-90, 0, 10);
        Assert.Empty(_media.Playing);

        Samples(-50, 11, 20); // no session unlock will ever come

        Assert.Equal(["Edge", "Spotify"], _media.Resumed);
    }

    [Fact]
    public void AScreensaverThatLocksTheSession_TheReturnDoesNotResume_UntilItIsUnlocked()
    {
        _settings.UseScreensaverToLock = true;
        var pauser = Create();
        Samples(-90, 0, 10);
        pauser.SessionLocked(LockKind.Automatic);

        Samples(-50, 11, 20);
        Assert.Empty(_media.Resumed);

        pauser.SessionUnlocked();
        Assert.Equal(["Edge", "Spotify"], _media.Resumed);
    }

    [Fact]
    public void LockScreenNow_WithTheScreensaver_PausesOnceTheSessionIsLocked()
    {
        // Nothing reports the end of a screensaver that locks nothing: media paused for it would stay paused.
        var pauser = Create();
        pauser.ManuallyLocked(LockOutcome.ScreensaverStarted);
        Assert.Equal(2, _media.Playing.Count);

        pauser.SessionLocked(LockKind.Manual);
        Assert.Empty(_media.Playing);

        pauser.SessionUnlocked();
        Assert.Equal(["Edge", "Spotify"], _media.Resumed);
    }

    [Fact]
    public void ALockTheAppDidNotMake_DoesNotPause()
    {
        Create().SessionLocked(LockKind.Other);

        Assert.Equal(2, _media.Playing.Count);
    }
}
