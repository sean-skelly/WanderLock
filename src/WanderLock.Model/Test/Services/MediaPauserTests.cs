namespace WanderLock.Test.Services;

/// <summary>
/// Pause media while locked (macOS "Pause Now Playing while Locked", AppDelegate.pauseNowPlaying /
/// playNowPlaying): pause what is playing when the app locks the PC, and resume only that after unlocking.
/// </summary>
public class MediaPauserTests
{
    private static readonly Guid Phone = Guid.Parse("00000000-0000-0000-0000-000000000001");

    private TimeSpan _now = TimeSpan.FromSeconds(1000);
    private readonly FakeMedia _media = new();
    private readonly Mock<ILog> _log = new();
    private readonly Settings _settings = new() { AwayAfter = 2000, PauseMediaWhileLocked = true };
    private readonly ProximityMonitor _monitor;
    private int _waits; // between two looks for media that isn't back yet
    private Action<int> _duringWait = _ => { }; // what happens meanwhile, given which wait it is

    public MediaPauserTests()
    {
        _monitor = new ProximityMonitor(() => _now, _settings);
        _monitor.SetMonitoredDevices([Phone]);
    }

    private sealed class FakeMedia : IMediaSessions
    {
        public readonly HashSet<string> Playing = ["Spotify", "Edge"];
        public readonly List<string> Resumed = [];

        /// <summary>What Windows doesn't list at the moment, as a browser's paused video while the PC is locked.</summary>
        public readonly HashSet<string> Hidden = [];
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

        public Task<MediaResume> ResumeAsync(IReadOnlyCollection<string> sessions)
        {
            if (Throw || ThrowOnResume)
                throw new InvalidOperationException("SMTC unavailable");
            string[] resumed = [.. sessions.Except(Hidden).Order()];
            Resumed.AddRange(resumed);
            return Task.FromResult(new MediaResume(resumed, [.. sessions.Intersect(Hidden)]));
        }
    }

    /// <summary>The pauser, with an engine that reports its locks and returns to it.</summary>
    private MediaPauser Create(bool isDryRun = false)
    {
        var pauser = new MediaPauser(_media, () => _settings, _log.Object, delay: Wait);
        _ = new ProximityAutomationEngine(_monitor, Mock.Of<IIdleTimeSource>(i => i.GetIdleTime() == TimeSpan.FromHours(1)),
            Mock.Of<IWorkstation>(w => w.IsSimulated == isDryRun && w.Lock()), _settings, pauser);
        return pauser;
    }

    private Task Wait(TimeSpan time)
    {
        _duringWait(++_waits);
        return Task.CompletedTask;
    }

    private IEnumerable<string> Logged => _log.Invocations.Select(i => (string)i.Arguments[1]!);

    private void Samples(int rssi, int from, int to)
    {
        for (var t = from; t <= to; t++)
        {
            _now = TimeSpan.FromSeconds(1000 + t);
            _monitor.OnSample(Phone, rssi);
        }
    }

    [Fact]
    public void WhatIsPausedAndResumed_IsLogged_ByNumberOnly()
    {
        var pauser = Create();
        Samples(-90, 0, 10);

        pauser.SessionUnlocked();

        Assert.Equal(["Paused media in 2 app(s)", "Resumed media in 2 app(s)"], _log.Invocations.Select(i => (string)i.Arguments[1]!));
    }

    [Fact]
    public void WithNothingPlaying_TheDetailedLogSaysSo()
    {
        _media.Playing.Clear();
        Create();

        Samples(-90, 0, 10);

        _log.Verify(l => l.Write(LogDetail.Detailed, "No media was playing, so none was paused"), Times.Once);
        _log.VerifyNoOtherCalls();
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
    public void MediaThatIsBackOnlyAfterTheUnlock_IsResumedThen()
    {
        // Browsers take a paused video out of Windows' media controls while the PC is locked, and notice the unlock
        // up to a second late.
        var pauser = Create();
        Samples(-90, 0, 10);
        _media.Hidden.Add("Edge");
        _duringWait = wait =>
        {
            Assert.Equal(["Spotify"], _media.Resumed); // what is there doesn't wait for the rest
            if (wait == 3)
                _media.Hidden.Clear();
        };

        pauser.SessionUnlocked();

        Assert.Equal(["Spotify", "Edge"], _media.Resumed);
        Assert.Equal(3, _waits);
        Assert.Equal(["Paused media in 2 app(s)", "Resumed media in 1 app(s)", "Resumed media in 1 app(s)"], Logged);
    }

    [Fact]
    public void MediaThatDoesNotComeBack_IsGivenUp_AndTheLogSaysSo()
    {
        var pauser = Create();
        Samples(-90, 0, 10);
        _media.Hidden.UnionWith(["Edge", "Spotify"]); // closed meanwhile

        pauser.SessionUnlocked();

        Assert.Equal(MediaPauser.ResumeWindow / MediaPauser.ResumeInterval, _waits);
        Assert.Equal(["Paused media in 2 app(s)", "Media in 2 app(s) didn't resume"], Logged);

        _media.Hidden.Clear();
        pauser.SessionUnlocked(); // much later, for another lock
        Assert.Empty(_media.Resumed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LockedAgainBeforeTheMediaIsBack_ResumesItAtTheNextUnlock(bool byApp)
    {
        var pauser = Create();
        Samples(-90, 0, 10);
        _media.Hidden.Add("Edge");
        _duringWait = wait =>
        {
            pauser.SessionLocked(byApp, userHadLeft: false);
            _media.Hidden.Clear(); // even if it is back now: nothing plays on a locked PC
        };

        pauser.SessionUnlocked();
        Assert.Equal(["Spotify"], _media.Resumed);
        Assert.Equal(1, _waits);

        pauser.SessionUnlocked();
        Assert.Equal(["Spotify", "Edge"], _media.Resumed);
    }

    [Fact]
    public void OnlyTheDisplay_AwayAgainBeforeTheMediaIsBack_ResumesItAtTheNextReturn()
    {
        (_settings.LockWhenAway, _settings.TurnOffDisplayWhenAway) = (false, true);
        var pauser = Create();
        var left = new AwayAction(AwayReason.Away, AwayOutcome.DisplayOff, Phone, -90);
        Samples(-90, 0, 10); // display off, media paused
        _media.Hidden.Add("Edge");
        _duringWait = wait =>
        {
            pauser.AutomaticallyLocked(left);
            _media.Hidden.Clear();
        };
        var back = new PresenceUpdate(true, false, Phone, -50);

        pauser.UserReturned(back, left, wokeDisplay: true);
        Assert.Equal(["Spotify"], _media.Resumed);

        pauser.UserReturned(back, left, wokeDisplay: true);
        Assert.Equal(["Spotify", "Edge"], _media.Resumed);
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
    public void OnlyTheDisplay_ReturningResumes()
    {
        (_settings.LockWhenAway, _settings.TurnOffDisplayWhenAway) = (false, true);
        Create();

        Samples(-90, 0, 10); // display off, media paused
        Assert.Empty(_media.Playing);

        Samples(-50, 11, 20); // back: no session unlock, the display just comes back on
        Assert.Equal(["Edge", "Spotify"], _media.Resumed);
    }

    [Fact]
    public void Locked_TheReturn_DoesNotResume_UntilTheSessionIsUnlocked()
    {
        var pauser = Create();
        Samples(-90, 0, 10); // locked, media paused

        Samples(-50, 11, 20); // back, but the PC is still locked
        Assert.Empty(_media.Resumed);

        pauser.SessionUnlocked();
        Assert.Equal(["Edge", "Spotify"], _media.Resumed);
    }

    [Fact]
    public void OnlyTheDisplay_ThenWinL_TheReturnDoesNotResume_UntilTheSessionIsUnlocked()
    {
        (_settings.LockWhenAway, _settings.TurnOffDisplayWhenAway) = (false, true);
        var pauser = Create();
        Samples(-90, 0, 10); // display off, media paused
        pauser.SessionLocked(byApp: false, userHadLeft: false); // then the session is locked as well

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
        Samples(-90, 0, 10);

        pauser.SessionUnlocked(); // unlocked again before Windows has answered the pause
        _media.PauseGate.SetResult();

        Assert.Equal(["Edge", "Spotify"], _media.Resumed);
    }, TestContext.Current.CancellationToken);

    [Fact]
    public void MediaErrors_AreSwallowed() // LOCK-30
    {
        _media.Throw = true;
        var pauser = Create();

        Samples(-90, 0, 10);
        pauser.SessionUnlocked();

        Assert.Empty(_media.Resumed);
    }

    [Fact]
    public void APauseThatFailed_DoesNotStopLaterLocksFromResuming() // LOCK-30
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
    public void AResumeThatFails_IsSwallowed_AndTheNextLockPausesAgain() // LOCK-30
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

    [Fact]
    public void ALockTheAppDidNotMake_DoesNotPause()
    {
        Create().SessionLocked(byApp: true, userHadLeft: false);

        Assert.Equal(2, _media.Playing.Count);
    }
}
