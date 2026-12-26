using Microsoft.Win32;

namespace BLEUnlock.Windows.Test;

/// <summary>
/// <see cref="WindowsWorkstation"/> tracks whether the session is locked. Lock, display-off and display-wake are not
/// exercised: they would lock the test machine or turn off its screen.
/// </summary>
public class WindowsWorkstationTests
{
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

    // ----- Whether there is a screensaver to start -----

    [Theory]
    [InlineData(null, null, false)] // as on a new Windows 11: starting it would silently do nothing
    [InlineData("", null, false)]
    [InlineData(@"C:\Windows\system32\Bubbles.scr", null, true)]
    [InlineData(null, @"C:\Windows\system32\Bubbles.scr", true)] // set by policy
    public void HasScreensaver_WhenTheUserOrAPolicyNamesOne(string? user, string? policy, bool expected)
    {
        var root = $@"Software\BLEUnlockWinTests\{Guid.NewGuid():N}";
        try
        {
            string[] keys = [$@"{root}\User", $@"{root}\Policy"];
            foreach (var (path, value) in keys.Zip([user, policy]))
            {
                if (value is null)
                    continue;
                using var key = Registry.CurrentUser.CreateSubKey(path);
                key.SetValue("SCRNSAVE.EXE", value);
            }

            Assert.Equal(expected, WindowsWorkstation.HasScreensaver(keys));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(root, throwOnMissingSubKey: false);
        }
    }
}
