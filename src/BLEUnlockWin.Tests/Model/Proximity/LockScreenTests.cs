using BLEUnlockWin.Model;
using BLEUnlockWin.Model.Proximity;
using BLEUnlockWin.Platform;
using Moq;
using Xunit;

namespace BLEUnlockWin.Tests.Model.Proximity;

/// <summary>
/// How the PC is locked, shared by automatic locks and Lock Screen Now (macOS AppDelegate.lockOrSaveScreen):
/// the screensaver instead of locking, or a lock followed by turning the screen off.
/// </summary>
public class LockScreenTests
{
    private readonly RecordingWorkstation _workstation = new();

    [Fact]
    public void Default_LocksOnly()
    {
        LockScreen.Perform(_workstation, new Settings());

        Assert.Equal(["lock"], _workstation.Actions);
    }

    [Fact]
    public void TurnOffScreenOnLock_LocksThenTurnsTheScreenOff()
    {
        LockScreen.Perform(_workstation, new Settings { TurnOffScreenOnLock = true });

        Assert.Equal(["lock", "off"], _workstation.Actions);
    }

    [Fact]
    public void UseScreensaver_StartsTheScreensaverInsteadOfLocking()
    {
        // As on macOS, the screen-off option only applies to a real lock.
        LockScreen.Perform(_workstation, new Settings { UseScreensaverToLock = true, TurnOffScreenOnLock = true });

        Assert.Equal(["screensaver"], _workstation.Actions);
    }

    [Fact]
    public void DryRun_ReportsTheScreensaver()
    {
        var dryRun = new DryRunWorkstation();
        var reported = new List<string>();
        dryRun.ActionSimulated += (_, action) => reported.Add(action);

        LockScreen.Perform(dryRun, new Settings { UseScreensaverToLock = true });

        Assert.Equal(["Start screensaver"], reported);
    }

    [Fact]
    public void Engine_LocksWithTheConfiguredOptions()
    {
        var now = TimeSpan.FromSeconds(1000);
        var settings = new Settings { DelayToLock = 2000, TurnOffScreenOnLock = true };
        var monitor = new ProximityMonitor(() => now, settings);
        using var engine = new ProximityAutomationEngine(monitor, Mock.Of<IIdleTimeSource>(i => i.GetIdleTime() == TimeSpan.FromHours(1)), _workstation, settings);
        var phone = Guid.NewGuid();
        monitor.SetMonitoredDevices([phone]);

        for (var t = 0; t <= 10; t++)
        {
            now = TimeSpan.FromSeconds(1000 + t);
            monitor.OnSample(phone, -90);
        }

        Assert.Equal(["lock", "off"], _workstation.Actions);
    }

    [Fact]
    public void Engine_ConfigureChangesTheLockOptions()
    {
        var now = TimeSpan.FromSeconds(1000);
        var settings = new Settings { DelayToLock = 2000 };
        var monitor = new ProximityMonitor(() => now, settings);
        using var engine = new ProximityAutomationEngine(monitor, Mock.Of<IIdleTimeSource>(i => i.GetIdleTime() == TimeSpan.FromHours(1)), _workstation, settings);
        engine.Configure(new Settings { DelayToLock = 2000, UseScreensaverToLock = true });
        var phone = Guid.NewGuid();
        monitor.SetMonitoredDevices([phone]);

        for (var t = 0; t <= 10; t++)
        {
            now = TimeSpan.FromSeconds(1000 + t);
            monitor.OnSample(phone, -90);
        }

        Assert.Equal(["screensaver"], _workstation.Actions);
    }

    // ----- Lock Screen Now (macOS AppDelegate.lockNow) -----

    [Fact]
    public void ManualLock_LocksWithTheCurrentOptions_AndRaisesLocked()
    {
        var settings = new Settings();
        var manual = new ManualLock(_workstation, () => settings);
        var raised = 0;
        manual.Locked += (_, _) => raised++;
        settings = new Settings { TurnOffScreenOnLock = true }; // read when locking, not when created

        manual.LockNow();

        Assert.Equal(["lock", "off"], _workstation.Actions);
        Assert.Equal(1, raised);
    }

    [Fact]
    public void OnlyTheDryRunWorkstation_IsSimulated()
    {
        Assert.True(new DryRunWorkstation().IsSimulated);
        Assert.False(((IWorkstation)_workstation).IsSimulated);
    }
}
