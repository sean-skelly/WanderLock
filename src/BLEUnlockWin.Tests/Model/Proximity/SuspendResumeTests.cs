using BLEUnlockWin.Model;
using BLEUnlockWin.Model.Proximity;
using BLEUnlockWin.Model.Services;
using BLEUnlockWin.Platform;
using Microsoft.Win32;
using Xunit;

namespace BLEUnlockWin.Tests.Model.Proximity;

/// <summary>
/// System sleep (and, from Phase 5, Bluetooth off) suspends monitoring, as in the macOS app's
/// suspendMonitoringForSystemSleep / resumeMonitoringAfterSystemWake: evidence is discarded and
/// a device must be seen close again before anything can lock.
/// </summary>
public class SuspendResumeTests
{
    private static readonly Guid Phone = Guid.Parse("00000000-0000-0000-0000-000000000001");

    private TimeSpan _now = TimeSpan.FromSeconds(1000);
    private readonly FakeWorkstation _workstation = new();
    private readonly ProximityMonitor _monitor;
    private readonly ProximityAutomationEngine _engine;
    private readonly List<PresenceUpdate> _updates = new();

    public SuspendResumeTests()
    {
        var settings = new Settings(); // 5 s delay, 60 s signal timeout
        _monitor = new ProximityMonitor(() => _now, settings);
        _engine = new ProximityAutomationEngine(_monitor, new FakeIdle(), _workstation, settings);
        _monitor.SetMonitoredDevices([Phone]);
        _monitor.PresenceUpdated += (_, u) => _updates.Add(u);
    }

    private sealed class FakeIdle : IIdleTimeSource
    {
        public TimeSpan Idle { get; set; } = TimeSpan.FromHours(1);
        public TimeSpan GetIdleTime() => Idle;
    }

    private sealed class FakeWorkstation : IWorkstation
    {
        public int LockCount;
        public bool IsLocked => false;
        public void Lock() => LockCount++;
        public void StartScreensaver() { }
        public void TurnOffDisplay() { }
        public void WakeDisplay() { }
    }

    private sealed class FakePowerEvents : ISystemPowerEvents
    {
        public event EventHandler? Suspending;
        public event EventHandler? Resumed;
        public void RaiseSuspending() => Suspending?.Invoke(this, EventArgs.Empty);
        public void RaiseResumed() => Resumed?.Invoke(this, EventArgs.Empty);
    }

    private void Samples(int rssi, int seconds)
    {
        for (var i = 0; i < seconds; i++)
        {
            _now += TimeSpan.FromSeconds(1);
            _monitor.OnSample(Phone, rssi);
            _engine.Tick();
        }
    }

    private void Wait(int seconds)
    {
        for (var i = 0; i < seconds; i++)
        {
            _now += TimeSpan.FromSeconds(1);
            _engine.Tick();
        }
    }

    // ----- Monitor -----

    [Fact]
    public void Suspend_ClearsPresenceAndReadings_Silently()
    {
        Samples(-55, 3);
        _updates.Clear();

        _monitor.Suspend();

        Assert.True(_monitor.IsSuspended);
        Assert.False(_monitor.Presence);
        Assert.False(_monitor.ShouldLock);
        Assert.Null(_monitor.BestRssi);
        Assert.False(_monitor.HasStableUnlockEvidence());
        Assert.Empty(_updates);
    }

    [Fact]
    public void WhileSuspended_SamplesAreIgnored_AndNothingTimesOut()
    {
        _monitor.Suspend();

        Samples(-55, 3);
        Wait(300);

        Assert.Null(_monitor.BestRssi);
        Assert.Empty(_updates);
    }

    [Fact]
    public void AfterResume_SilentDeviceIsNeverLost()
    {
        _monitor.Suspend();
        _monitor.Resume();

        Wait(600);

        Assert.False(_monitor.IsSuspended);
        Assert.Empty(_updates);
        Assert.Null(_monitor.AutomaticLockReason(TimeSpan.FromHours(1), protectWhileActive: false));
    }

    [Fact]
    public void AfterResume_CloseDeviceBecomesPresent()
    {
        _monitor.Suspend();
        _monitor.Resume();

        Samples(-55, 2);

        Assert.True(_monitor.Presence);
        Assert.Equal(PresenceReason.Close, Assert.Single(_updates).Reason);
    }

    [Fact]
    public void SuspendAndResume_AreIdempotent()
    {
        _monitor.Resume();
        _monitor.Suspend();
        _monitor.Suspend();
        _monitor.Resume();
        _monitor.Resume();

        Assert.False(_monitor.IsSuspended);
    }

    // ----- Engine -----

    [Fact]
    public void Suspend_CancelsAPendingLock()
    {
        _engine.Dispose(); // replaced by an engine that waits for the user to be idle
        var idle = new FakeIdle { Idle = TimeSpan.Zero };
        using var engine = new ProximityAutomationEngine(_monitor, idle, _workstation, new Settings { PreventLockWhileActive = true });
        for (var i = 0; i < 6; i++)
        {
            _now += TimeSpan.FromSeconds(1);
            _monitor.OnSample(Phone, -90);
            engine.Tick();
        }
        Assert.Equal(0, _workstation.LockCount); // away, but the lock waits for idle

        engine.Suspend();
        idle.Idle = TimeSpan.FromHours(1);
        for (var i = 0; i < 10; i++)
        {
            _now += TimeSpan.FromSeconds(1);
            engine.Tick();
        }

        Assert.Equal(0, _workstation.LockCount);
    }

    [Fact]
    public void AfterWake_WeakOrSilentDevice_NeverLocks()
    {
        _engine.Suspend();
        _engine.Resume();

        Samples(-90, 30);
        Wait(600);

        Assert.Equal(0, _workstation.LockCount);
    }

    [Fact]
    public void AfterWake_DeviceSeenCloseThenLeaving_Locks()
    {
        _engine.Suspend();
        _engine.Resume();

        Samples(-55, 3);
        Samples(-90, 10);

        Assert.Equal(1, _workstation.LockCount);
    }

    // ----- Host -----

    [Fact]
    public void Host_SuspendsAndResumesEngine_OnPowerEvents()
    {
        var power = new FakePowerEvents();
        using var host = new ProximityAutomationHost(new BleService(TimeSpan.Zero), _monitor, _engine, power);
        host.Start();

        power.RaiseSuspending();
        Assert.True(_monitor.IsSuspended);

        power.RaiseResumed();
        Assert.False(_monitor.IsSuspended);
    }

    [Fact]
    public void Host_StopsFollowingPowerEvents_WhenDisposed()
    {
        var power = new FakePowerEvents();
        var host = new ProximityAutomationHost(new BleService(TimeSpan.Zero), _monitor, _engine, power);
        host.Start();
        host.Dispose();

        power.RaiseSuspending();

        Assert.False(_monitor.IsSuspended);
    }

    // ----- Windows power events -----

    [Theory]
    [InlineData(PowerModes.Suspend, 1, 0)]
    [InlineData(PowerModes.Resume, 0, 1)]
    [InlineData(PowerModes.StatusChange, 0, 0)]
    public void WindowsPowerEvents_MapsPowerModes(PowerModes mode, int expectedSuspends, int expectedResumes)
    {
        using var power = new WindowsPowerEvents(context: null);
        int suspends = 0, resumes = 0;
        power.Suspending += (_, _) => suspends++;
        power.Resumed += (_, _) => resumes++;

        power.HandlePowerModeChanged(mode);

        Assert.Equal(expectedSuspends, suspends);
        Assert.Equal(expectedResumes, resumes);
    }

    [Fact]
    public void WindowsPowerEvents_PostsToTheGivenContext()
    {
        var context = new RecordingContext();
        using var power = new WindowsPowerEvents(context);
        var raised = false;
        power.Suspending += (_, _) => raised = true;

        power.HandlePowerModeChanged(PowerModes.Suspend);
        Assert.False(raised);

        context.RunAll();
        Assert.True(raised);
    }

    private sealed class RecordingContext : SynchronizationContext
    {
        private readonly List<(SendOrPostCallback Callback, object? State)> _posted = new();
        public override void Post(SendOrPostCallback d, object? state) => _posted.Add((d, state));
        public void RunAll() { foreach (var (callback, state) in _posted) callback(state); }
    }
}
