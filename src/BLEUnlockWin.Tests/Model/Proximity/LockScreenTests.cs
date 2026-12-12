using BLEUnlockWin.Model;
using BLEUnlockWin.Model.Proximity;
using BLEUnlockWin.Platform;
using Xunit;

namespace BLEUnlockWin.Tests.Model.Proximity;

/// <summary>
/// How the PC is locked, shared by automatic locks and Lock Screen Now (macOS AppDelegate.lockOrSaveScreen):
/// the screensaver instead of locking, or a lock followed by turning the screen off.
/// </summary>
public class LockScreenTests
{
    private sealed class RecordingWorkstation : IWorkstation
    {
        public readonly List<string> Actions = new();
        public bool IsLocked => false;
        public void Lock() => Actions.Add("lock");
        public void StartScreensaver() => Actions.Add("screensaver");
        public void TurnOffDisplay() => Actions.Add("off");
        public void WakeDisplay() => Actions.Add("wake");
    }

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
        using var engine = new ProximityAutomationEngine(monitor, new LongIdle(), _workstation, settings);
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
        using var engine = new ProximityAutomationEngine(monitor, new LongIdle(), _workstation, settings);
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

    private sealed class LongIdle : IIdleTimeSource
    {
        public TimeSpan GetIdleTime() => TimeSpan.FromHours(1);
    }
}
