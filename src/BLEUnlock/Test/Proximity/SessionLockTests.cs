namespace BLEUnlock.Test.Proximity;

/// <summary>
/// What the unlocker knows about one lock (<see cref="SessionLock"/>): whether presence may undo it, how often the
/// plug-in was asked, and whether an unlock was the app's. <see cref="ProximityUnlockerTests"/> covers the whole path.
/// </summary>
public class SessionLockTests
{
    private static readonly TimeSpan LockedAt = TimeSpan.FromSeconds(1000);
    private static readonly UnlockRequest Request = new(Device: null, Rssi: -55, IsSimulated: false);

    private static TimeSpan After(double seconds) => LockedAt + TimeSpan.FromSeconds(seconds);

    [Theory]
    [InlineData(LockKind.Automatic, true)]
    [InlineData(LockKind.Simulated, true)]
    [InlineData(LockKind.Manual, false)]
    [InlineData(LockKind.Other, false)]
    [InlineData((LockKind)99, false)] // a kind added later fails closed
    public void OnlyTheAppsAutomaticLocks_MayBeUndoneAtOnce(LockKind kind, bool mayUndo)
    {
        Assert.Equal(mayUndo, new SessionLock(kind, LockedAt).MayBeUndone(OtherLockUnlock.AwayAndBack, LockedAt));
    }

    [Theory]
    [InlineData(LockKind.Manual, true)]
    [InlineData(LockKind.Other, true)]
    [InlineData((LockKind)99, false)]
    public void GoingAway_LetsTheReturnUndoIt(LockKind kind, bool mayUndo)
    {
        var sessionLock = new SessionLock(kind, LockedAt);

        sessionLock.DeviceWentAway();

        Assert.Equal(mayUndo, sessionLock.MayBeUndone(OtherLockUnlock.AwayAndBack, LockedAt));
    }

    [Theory]
    [InlineData(OtherLockUnlock.AwayAndBack, false, false)]
    [InlineData(OtherLockUnlock.ScreenWake, true, false)]
    [InlineData(OtherLockUnlock.AfterDelay, false, true)]
    [InlineData((OtherLockUnlock)99, false, false)] // a hand-edited settings file fails closed
    public void AnotherLock_FollowsTheSetting(OtherLockUnlock choice, bool afterScreenWake, bool afterDelay)
    {
        var woken = new SessionLock(LockKind.Other, LockedAt);
        woken.UserWokeTheScreen();
        var waited = new SessionLock(LockKind.Other, LockedAt);

        Assert.Equal(afterScreenWake, woken.MayBeUndone(choice, LockedAt));
        Assert.False(waited.MayBeUndone(choice, LockedAt + ProximityUnlocker.OtherLockGrace - TimeSpan.FromSeconds(1)));
        Assert.Equal(afterDelay, waited.MayBeUndone(choice, LockedAt + ProximityUnlocker.OtherLockGrace));
    }

    [Theory]
    [InlineData(OtherLockUnlock.ScreenWake)]
    [InlineData(OtherLockUnlock.AfterDelay)]
    public void LockScreenNow_IgnoresThatSetting(OtherLockUnlock choice)
    {
        var sessionLock = new SessionLock(LockKind.Manual, LockedAt);
        sessionLock.UserWokeTheScreen();

        Assert.False(sessionLock.MayBeUndone(choice, After(3600)));
    }

    [Fact]
    public void Attempts_AreSpacedOut_AndLimited_UntilTheDeviceGoesAway()
    {
        var sessionLock = new SessionLock(LockKind.Automatic, LockedAt);
        var retry = ProximityUnlocker.RetryInterval;
        var now = LockedAt;
        for (var i = 0; i < ProximityUnlocker.MaxAttempts; i++)
        {
            Assert.True(sessionLock.MayAttempt(now));
            sessionLock.AttemptMade(now);
            Assert.False(sessionLock.MayAttempt(now + retry - TimeSpan.FromSeconds(1)));
            now += retry;
        }
        Assert.False(sessionLock.MayAttempt(now));

        sessionLock.DeviceWentAway();

        Assert.True(sessionLock.MayAttempt(now));
    }

    [Fact]
    public void ARejectedPassword_EndsTheAttempts_EvenAfterGoingAway()
    {
        var sessionLock = new SessionLock(LockKind.Automatic, LockedAt);

        sessionLock.PasswordWasRejected();
        sessionLock.DeviceWentAway();

        Assert.False(sessionLock.MayAttempt(After(3600)));
    }

    [Fact]
    public void AnUnlock_IsTheApps_OnlySoonAfterARequest()
    {
        var sessionLock = new SessionLock(LockKind.Automatic, LockedAt);
        Assert.Null(sessionLock.RequestBehindUnlockAt(LockedAt));

        sessionLock.Requested(Request, LockedAt);

        Assert.Same(Request, sessionLock.RequestBehindUnlockAt(LockedAt + ProximityUnlocker.UnlockAttribution));
        Assert.Null(sessionLock.RequestBehindUnlockAt(LockedAt + ProximityUnlocker.UnlockAttribution + TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void AMissingPassword_IsWorthOneWarning()
    {
        var sessionLock = new SessionLock(LockKind.Automatic, LockedAt);

        Assert.True(sessionLock.ShouldWarnAboutMissingPassword());
        Assert.False(sessionLock.ShouldWarnAboutMissingPassword());
    }
}
