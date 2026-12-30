using Microsoft.Win32;

namespace WanderLock.Windows.Test;

/// <summary>
/// <see cref="WindowsWorkstation"/> tracks whether the session is locked. Lock, display-off and display-wake are not
/// exercised: they would lock the test machine or turn off its screen.
/// </summary>
public class WindowsWorkstationTests
{
    [Theory]
    [InlineData(true)] // the app was started while the PC was locked: it must not lock it again
    [InlineData(false)]
    public void Workstation_StartsWithTheSessionsLockState(bool isLocked)
    {
        using var workstation = new WindowsWorkstation(isLocked, NoLog.Instance);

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
        using var workstation = new WindowsWorkstation(isLocked: false, NoLog.Instance);

        workstation.HandleSessionSwitch(reason);

        Assert.Equal(expectedLocked, workstation.IsLocked);
    }

    [Fact]
    public void Workstation_UnlockAfterLock_ClearsLockedState()
    {
        using var workstation = new WindowsWorkstation(isLocked: false, NoLog.Instance);

        workstation.HandleSessionSwitch(SessionSwitchReason.SessionLock);
        workstation.HandleSessionSwitch(SessionSwitchReason.SessionUnlock);

        Assert.False(workstation.IsLocked);
    }

    [Fact]
    public void Workstation_DisposeTwice_IsHarmless()
    {
        var workstation = new WindowsWorkstation(isLocked: false, NoLog.Instance);

        workstation.Dispose();
        workstation.Dispose();
    }
}
