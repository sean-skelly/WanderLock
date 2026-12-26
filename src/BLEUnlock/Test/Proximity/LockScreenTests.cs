namespace BLEUnlock.Test.Proximity;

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
        var outcome = _workstation.LockAsConfigured(new Settings());

        Assert.Equal(LockOutcome.SessionLocked, outcome);

        Assert.Equal(["lock"], _workstation.Actions);
    }

    [Fact]
    public void TurnOffScreenOnLock_LocksThenTurnsTheScreenOff()
    {
        _workstation.LockAsConfigured(new Settings { TurnOffScreenOnLock = true });

        Assert.Equal(["lock", "off"], _workstation.Actions);
    }

    [Fact]
    public void UseScreensaver_StartsTheScreensaverInsteadOfLocking()
    {
        // As on macOS, the screen-off option only applies to a real lock.
        var outcome = _workstation.LockAsConfigured(new Settings { UseScreensaverToLock = true, TurnOffScreenOnLock = true });

        Assert.Equal(["screensaver"], _workstation.Actions);
        Assert.Equal(LockOutcome.ScreensaverStarted, outcome);
    }

    [Fact]
    public void ALockWindowsRefuses_LeavesTheScreenOn_AndSaysSo()
    {
        _workstation.LockWorks = false;

        var outcome = _workstation.LockAsConfigured(new Settings { TurnOffScreenOnLock = true });

        Assert.Equal(["lock"], _workstation.Actions); // a dark screen would look locked
        Assert.Equal(LockOutcome.None, outcome);
    }

    [Fact]
    public void WithoutAScreensaverToStart_LocksNormally()
    {
        // Nothing would happen otherwise, and the PC would stay open.
        _workstation.HasScreensaver = false;

        var outcome = _workstation.LockAsConfigured(new Settings { UseScreensaverToLock = true, TurnOffScreenOnLock = true });

        Assert.Equal(["screensaver", "lock", "off"], _workstation.Actions);
        Assert.Equal(LockOutcome.SessionLocked, outcome);
    }

    [Fact]
    public void DryRun_ReportsTheScreensaver()
    {
        var dryRun = new DryRunWorkstation(() => true);

        var outcome = dryRun.LockAsConfigured(new Settings { UseScreensaverToLock = true });

        Assert.Equal(["Start screensaver"], dryRun.Actions);
        Assert.Equal(LockOutcome.ScreensaverStarted, outcome);
        Assert.Equal(LockOutcome.SessionLocked, dryRun.LockAsConfigured(new Settings()));
    }

    [Fact]
    public void DryRun_WithoutAScreensaver_ReportsTheLock_AsTheRealAppWouldLock()
    {
        var dryRun = new DryRunWorkstation(() => false);

        var outcome = dryRun.LockAsConfigured(new Settings { UseScreensaverToLock = true, TurnOffScreenOnLock = true });

        Assert.Equal(["Lock workstation", "Turn display off"], dryRun.Actions);
        Assert.Equal(LockOutcome.SessionLocked, outcome);
    }

    [Fact]
    public void Engine_LocksWithTheConfiguredOptions()
    {
        var now = TimeSpan.FromSeconds(1000);
        var settings = new Settings { DelayToLock = 2000, TurnOffScreenOnLock = true };
        var monitor = new ProximityMonitor(() => now, settings);
        using var engine = new ProximityAutomationEngine(monitor, Mock.Of<IIdleTimeSource>(i => i.GetIdleTime() == TimeSpan.FromHours(1)), _workstation, settings, AutomationReactions.None);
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
        using var engine = new ProximityAutomationEngine(monitor, Mock.Of<IIdleTimeSource>(i => i.GetIdleTime() == TimeSpan.FromHours(1)), _workstation, settings, AutomationReactions.None);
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
    public void ManualLock_LocksWithTheCurrentOptions_AndReportsIt()
    {
        var settings = new Settings();
        var manual = new ManualLock(_workstation, () => settings);
        var reported = new List<LockOutcome>();
        using var listening = manual.Listen(reported.Add);
        settings = new Settings { TurnOffScreenOnLock = true }; // read when locking, not when created

        manual.LockNow();

        Assert.Equal(["lock", "off"], _workstation.Actions);
        Assert.Equal([LockOutcome.SessionLocked], reported);
    }

    [Fact]
    public void ManualLock_ThatWindowsRefuses_IsNotReported()
    {
        _workstation.LockWorks = false;
        var manual = new ManualLock(_workstation, () => new Settings());
        var reported = new List<LockOutcome>();
        using var listening = manual.Listen(reported.Add);

        manual.LockNow();

        Assert.Empty(reported);
    }

    [Fact]
    public void ManualLock_WithoutAListener_StillLocks()
    {
        var manual = new ManualLock(_workstation, () => new Settings());

        manual.LockNow();

        Assert.Equal(["lock"], _workstation.Actions);
    }

    [Fact]
    public void OnlyTheDryRunWorkstation_IsSimulated()
    {
        Assert.True(new DryRunWorkstation(() => true).IsSimulated);
        Assert.False(((IWorkstation)_workstation).IsSimulated);
    }
}
