using Microsoft.Win32;

namespace WanderLock.Windows.Test;

/// <summary>
/// <see cref="WindowsWorkstation"/> tracks whether the session is locked. Windows' part of a lock is passed in, so
/// nothing here locks the test machine; display-off and display-wake are not exercised.
/// </summary>
public class WindowsWorkstationTests
{
    private TimeSpan _now = TimeSpan.FromSeconds(1000);
    private bool _windowsAcceptsTheLock = true;
    private bool _windowsSaysLocked;
    private int _asked; // how often Windows was asked whether the session is locked

    private WindowsWorkstation Create(bool isLocked = false)
    {
        _windowsSaysLocked = isLocked;
        var workstation = new WindowsWorkstation(NoLog.Instance, () => _windowsAcceptsTheLock,
            () => { _asked++; return _windowsSaysLocked; }, () => _now);
        _asked = 0;
        return workstation;
    }

    private void Wait(double seconds) => _now += TimeSpan.FromSeconds(seconds);

    // ----- Whether a lock that Windows accepted really happened -----

    [Fact]
    public void ALockThatWindowsRefuses_LeavesNothingToCheck()
    {
        using var workstation = Create();
        _windowsAcceptsTheLock = false;

        Assert.False(workstation.Lock());

        Assert.False(workstation.IsLocked);
        Assert.Equal(LockProgress.None, workstation.CheckLock());
    }

    [Fact]
    public void ALockThatWindowsAccepts_CountsAtOnce_ButIsNotConfirmedYet() // LOCK-29
    {
        using var workstation = Create();

        Assert.True(workstation.Lock());
        Wait(4.9);

        Assert.True(workstation.IsLocked); // so that nothing locks a second time meanwhile
        Assert.Equal(LockProgress.Started, workstation.CheckLock());
        Assert.Equal(0, _asked);
    }

    [Fact]
    public void ALockThatWindowsReports_IsConfirmed_AlsoAfterTheUnlock() // LOCK-29
    {
        using var workstation = Create();
        workstation.Lock();

        workstation.HandleSessionSwitch(SessionSwitchReason.SessionLock);
        Assert.Equal(LockProgress.Locked, workstation.CheckLock());

        workstation.HandleSessionSwitch(SessionSwitchReason.SessionUnlock);
        Wait(60);
        Assert.Equal(LockProgress.Locked, workstation.CheckLock()); // it did happen: not a reason to lock again
        Assert.False(workstation.IsLocked);
        Assert.Equal(0, _asked);
    }

    [Fact]
    public void ALockThatNeverCame_HasFailed_AndThePcCountsAsOpen() // LOCK-29
    {
        using var workstation = Create();
        workstation.Lock();

        Wait(5);

        Assert.Equal(LockProgress.Failed, workstation.CheckLock());
        Assert.False(workstation.IsLocked);
    }

    [Fact]
    public void ALockThatWindowsDidNotReport_IsConfirmed_IfTheSessionIsLocked() // LOCK-29
    {
        using var workstation = Create();
        workstation.Lock();
        _windowsSaysLocked = true;

        Wait(5);

        Assert.Equal(LockProgress.Locked, workstation.CheckLock());
        Assert.True(workstation.IsLocked);
    }

    [Fact]
    public void WindowsIsAskedOnce_ForEachLock()
    {
        using var workstation = Create();
        workstation.Lock();
        Wait(5);
        workstation.CheckLock();
        workstation.CheckLock();
        Assert.Equal(1, _asked);

        workstation.Lock(); // the next try, with its own time
        Wait(4);
        Assert.Equal(LockProgress.Started, workstation.CheckLock());
        workstation.HandleSessionSwitch(SessionSwitchReason.SessionLock);

        Assert.Equal(LockProgress.Locked, workstation.CheckLock());
        Assert.True(workstation.IsLocked);
        Assert.Equal(1, _asked);
    }

    [Fact]
    public void ALockReportedWhileWindowsIsAsked_IsNotOverruled()
    {
        // Windows' report comes on another thread, so it can arrive between the question and its use.
        WindowsWorkstation? workstation = null;
        workstation = new WindowsWorkstation(NoLog.Instance, () => true, () =>
        {
            workstation?.HandleSessionSwitch(SessionSwitchReason.SessionLock);
            return false; // the answer from just before
        }, () => _now);
        using (workstation)
        {
            workstation.Lock();
            Wait(5);

            Assert.Equal(LockProgress.Locked, workstation.CheckLock());
            Assert.True(workstation.IsLocked);
        }
    }

    [Fact]
    public void Constructor_RequiresItsDependencies()
    {
        Assert.Throws<ArgumentNullException>(() => new WindowsWorkstation(null!, () => true, () => false, () => _now));
        Assert.Throws<ArgumentNullException>(() => new WindowsWorkstation(NoLog.Instance, null!, () => false, () => _now));
        Assert.Throws<ArgumentNullException>(() => new WindowsWorkstation(NoLog.Instance, () => true, null!, () => _now));
        Assert.Throws<ArgumentNullException>(() => new WindowsWorkstation(NoLog.Instance, () => true, () => false, null!));
    }

    // ----- Windows' reports -----

    [Theory]
    [InlineData(true)] // the app was started while the PC was locked: it must not lock it again
    [InlineData(false)]
    public void Workstation_StartsWithTheSessionsLockState(bool isLocked) // LOCK-16
    {
        using var workstation = Create(isLocked);

        Assert.Equal(isLocked, workstation.IsLocked);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(-1, false)] // Windows doesn't know
    public void TheSessionFlags_SayWhetherItIsLocked(int sessionFlags, bool isLocked)
    {
        Assert.Equal(isLocked, WindowsWorkstation.SaysLocked(sessionFlags));
    }

    [Theory]
    [InlineData(SessionSwitchReason.SessionLock, true)]
    [InlineData(SessionSwitchReason.SessionUnlock, false)]
    [InlineData(SessionSwitchReason.ConsoleDisconnect, false)]
    public void Workstation_TracksSessionLockState(SessionSwitchReason reason, bool expectedLocked)
    {
        using var workstation = Create();

        workstation.HandleSessionSwitch(reason);

        Assert.Equal(expectedLocked, workstation.IsLocked);
    }

    [Fact]
    public void Workstation_UnlockAfterLock_ClearsLockedState()
    {
        using var workstation = Create();

        workstation.HandleSessionSwitch(SessionSwitchReason.SessionLock);
        workstation.HandleSessionSwitch(SessionSwitchReason.SessionUnlock);

        Assert.False(workstation.IsLocked);
    }

    [Fact]
    public void Workstation_DisposeTwice_IsHarmless()
    {
        var workstation = Create();

        workstation.Dispose();
        workstation.Dispose();
    }
}
