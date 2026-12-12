using BLEUnlockWin.Platform;
using Microsoft.Win32;
using Xunit;

namespace BLEUnlockWin.Tests.Platform;

/// <summary>
/// Tests for the Win32-backed implementations. Lock, display-off and display-wake are not exercised:
/// they would lock the test machine or turn off its screen.
/// </summary>
public class WindowsPlatformTests
{
    [Fact]
    public void IdleTime_IsNonNegative()
    {
        var idle = new WindowsIdleTimeSource().GetIdleTime();

        Assert.True(idle >= TimeSpan.Zero);
    }

    [Fact]
    public void MonotonicClock_NeverGoesBackwards()
    {
        var first = MonotonicClock.Now();
        var second = MonotonicClock.Now();

        Assert.True(second >= first);
        Assert.True(first > TimeSpan.Zero);
    }

    [Fact]
    public void Workstation_StartsUnlocked()
    {
        using var workstation = new WindowsWorkstation();

        Assert.False(workstation.IsLocked);
    }

    [Theory]
    [InlineData(SessionSwitchReason.SessionLock, true)]
    [InlineData(SessionSwitchReason.SessionUnlock, false)]
    [InlineData(SessionSwitchReason.ConsoleDisconnect, false)]
    public void Workstation_TracksSessionLockState(SessionSwitchReason reason, bool expectedLocked)
    {
        using var workstation = new WindowsWorkstation();

        workstation.HandleSessionSwitch(reason);

        Assert.Equal(expectedLocked, workstation.IsLocked);
    }

    [Fact]
    public void Workstation_UnlockAfterLock_ClearsLockedState()
    {
        using var workstation = new WindowsWorkstation();

        workstation.HandleSessionSwitch(SessionSwitchReason.SessionLock);
        workstation.HandleSessionSwitch(SessionSwitchReason.SessionUnlock);

        Assert.False(workstation.IsLocked);
    }

    [Fact]
    public void Workstation_DisposeTwice_IsHarmless()
    {
        var workstation = new WindowsWorkstation();

        workstation.Dispose();
        workstation.Dispose();
    }
}
