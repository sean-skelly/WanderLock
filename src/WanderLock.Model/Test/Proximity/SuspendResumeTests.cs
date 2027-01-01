namespace WanderLock.Test.Proximity;

/// <summary>
/// System sleep (and Bluetooth off) suspends monitoring, as in the macOS app's
/// suspendMonitoringForSystemSleep / resumeMonitoringAfterSystemWake: evidence is discarded and
/// a device must be seen close again before anything can lock.
/// </summary>
public class SuspendResumeTests
{
    private static readonly Guid Phone = Guid.Parse("00000000-0000-0000-0000-000000000001");

    private TimeSpan _now = TimeSpan.FromSeconds(1000);
    private readonly Mock<IWorkstation> _workstation = new();
    private readonly ProximityMonitor _monitor;
    private readonly ProximityAutomationEngine _engine;
    private readonly List<PresenceUpdate> _updates = [];

    public SuspendResumeTests()
    {
        var settings = new Settings { AwayAfter = 5_000 }; // 5 s delay, 60 s signal timeout
        _workstation.Setup(w => w.Lock()).Returns(true);
        _monitor = new ProximityMonitor(() => _now, settings);
        _engine = new ProximityAutomationEngine(_monitor,
            Mock.Of<IIdleTimeSource>(i => i.GetIdleTime() == TimeSpan.FromHours(1)), _workstation.Object, settings, AutomationReactions.None);
        _monitor.SetMonitoredDevices([Phone]);
        _engine.Listen(_updates.Add, _ => { }); // the engine passes on every update the monitor reports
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
        Assert.False(_monitor.IsAway);
        Assert.Null(_monitor.BestRssi);
        Assert.False(_monitor.HasStableUnlockEvidence());
        Assert.Empty(_updates);
    }

    [Fact]
    public void WhileSuspended_SamplesAreIgnored_AndNothingTimesOut() // LOCK-22
    {
        _monitor.Suspend();

        Samples(-55, 3);
        Wait(300);

        Assert.Null(_monitor.BestRssi);
        Assert.Empty(_updates);
    }

    [Fact]
    public void AfterResume_SilentDeviceIsNeverLost() // issue 95 changes this
    {
        _monitor.Suspend();
        _monitor.Resume();

        Wait(600);

        Assert.False(_monitor.IsSuspended);
        Assert.Empty(_updates);
        Assert.Equal(AwayReason.None, _monitor.AutomaticLockReason(TimeSpan.FromHours(1), protectWhileActive: false));
    }

    [Fact]
    public void AfterResume_CloseDeviceBecomesPresent()
    {
        _monitor.Suspend();
        _monitor.Resume();

        Samples(-55, 2);

        Assert.True(_monitor.Presence);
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

    // A device not seen close since a suspend is unknown: neither close nor away. Only being seen close ends that.

    private static readonly Guid Watch = Guid.Parse("00000000-0000-0000-0000-000000000002");

    private void MonitorPhoneAndWatch(AwayDeviceRule lockLogic, BackDeviceRule unlockLogic = BackDeviceRule.AnyClose)
    {
        _engine.Configure(new Settings { AwayAfter = 5_000, AwayDeviceRule = lockLogic, BackDeviceRule = unlockLogic });
        _monitor.SetMonitoredDevices([Phone, Watch]);
    }

    private void BothSamples(int phoneRssi, int watchRssi, int seconds)
    {
        for (var i = 0; i < seconds; i++)
        {
            _now += TimeSpan.FromSeconds(1);
            _monitor.OnSample(Phone, phoneRssi);
            _monitor.OnSample(Watch, watchRssi);
            _engine.Tick();
        }
    }

    [Fact]
    public void HasUnseenDevices_FromTheSuspend_UntilEveryDeviceIsSeenClose()
    {
        MonitorPhoneAndWatch(AwayDeviceRule.AllAway);
        Assert.False(_monitor.HasUnseenDevices); // newly monitored devices start present

        _monitor.Suspend();
        Assert.True(_monitor.HasUnseenDevices);
        _monitor.Resume();

        BothSamples(-55, -90, 10); // the phone is close; the watch is heard, but only weak
        Assert.True(_monitor.HasUnseenDevices);

        BothSamples(-55, -55, 5); // long enough for the watch's median to leave the weak samples behind
        Assert.False(_monitor.HasUnseenDevices);
    }

    [Fact]
    public void AfterResume_ADeviceNotSeenYet_IsNotAway()
    {
        MonitorPhoneAndWatch(AwayDeviceRule.AnyAway);
        _monitor.Suspend();
        _monitor.Resume();
        _updates.Clear();

        Samples(-55, 3); // the phone is back; the watch hasn't been heard yet

        Assert.True(_monitor.Presence);
        Assert.False(_monitor.IsAway);
        Assert.DoesNotContain(_updates, u => u.IsAway);
    }

    [Fact]
    public void AfterResume_ADeviceNotSeenYet_IsNotClose()
    {
        MonitorPhoneAndWatch(AwayDeviceRule.AllAway, BackDeviceRule.AllClose);
        _monitor.Suspend();
        _monitor.Resume();

        Samples(-55, 3);

        Assert.False(_monitor.Presence);
        Assert.False(_monitor.IsAway);
    }

    [Fact]
    public void AfterResume_AllAway_NeedsEveryDeviceSeenAndAway()
    {
        MonitorPhoneAndWatch(AwayDeviceRule.AllAway);
        _monitor.Suspend();
        _monitor.Resume();

        Samples(-55, 3);
        Samples(-90, 10); // the phone leaves; the watch was never heard

        Assert.False(_monitor.IsAway);
    }

    [Fact]
    public void AfterResume_ADeviceSeenCloseThenLeaving_IsAway()
    {
        MonitorPhoneAndWatch(AwayDeviceRule.AnyAway);
        _monitor.Suspend();
        _monitor.Resume();
        BothSamples(-55, -55, 3);

        BothSamples(-55, -90, 10);

        Assert.True(_monitor.IsAway);
    }

    [Fact]
    public void ADeviceAddedWhileSuspended_IsNotAway()
    {
        _engine.Configure(new Settings { AwayAfter = 5_000, AwayDeviceRule = AwayDeviceRule.AnyAway });
        _monitor.Suspend();
        _monitor.SetMonitoredDevices([Phone, Watch]);
        _monitor.Resume();

        Samples(-55, 3);

        Assert.False(_monitor.IsAway);
    }

    [Fact]
    public void RemovingADeviceWhileSuspended_DoesNotReportTheOthersAway()
    {
        MonitorPhoneAndWatch(AwayDeviceRule.AllAway);
        _monitor.Suspend();
        _updates.Clear();

        _monitor.SetMonitoredDevices([Phone]);

        Assert.False(_monitor.IsAway);
        Assert.DoesNotContain(_updates, u => u.IsAway);
    }

    // ----- Engine -----

    [Fact]
    public void Suspend_CancelsAPendingLock() // LOCK-22
    {
        _engine.Dispose(); // replaced by an engine that waits for the user to be idle
        var idleTime = TimeSpan.Zero;
        var idle = new Mock<IIdleTimeSource>();
        idle.Setup(i => i.GetIdleTime()).Returns(() => idleTime);
        using var engine = new ProximityAutomationEngine(_monitor, idle.Object, _workstation.Object, new Settings { AwayAfter = 5_000, PreventLockWhileInUse = true },
            AutomationReactions.None);
        for (var i = 0; i < 6; i++)
        {
            _now += TimeSpan.FromSeconds(1);
            _monitor.OnSample(Phone, -90);
            engine.Tick();
        }
        _workstation.Verify(w => w.Lock(), Times.Never()); // away, but the lock waits for idle

        engine.Suspend();
        idleTime = TimeSpan.FromHours(1);
        for (var i = 0; i < 10; i++)
        {
            _now += TimeSpan.FromSeconds(1);
            engine.Tick();
        }

        _workstation.Verify(w => w.Lock(), Times.Never());
    }

    [Fact]
    public void AfterWake_WeakOrSilentDevice_NeverLocks() // issue 95 changes this
    {
        _engine.Suspend();
        _engine.Resume();

        Samples(-90, 30);
        Wait(600);

        _workstation.Verify(w => w.Lock(), Times.Never());
    }

    [Fact]
    public void AfterWake_DeviceSeenCloseThenLeaving_Locks()
    {
        _engine.Suspend();
        _engine.Resume();

        Samples(-55, 3);
        Samples(-90, 10);

        _workstation.Verify(w => w.Lock(), Times.Once());
    }

    // ----- Host -----

    [Fact]
    public void Host_SuspendsAndResumesEngine_OnPowerEvents() // LOCK-22
    {
        var power = new Mock<ISystemPowerEvents>();
        Action suspending = () => { }, resumed = () => { };
        power.Setup(p => p.Listen(It.IsAny<Action>(), It.IsAny<Action>()))
            .Callback((Action s, Action r) => (suspending, resumed) = (s, r))
            .Returns(Mock.Of<IDisposable>());
        using var host = new ProximityAutomationHost(new BleService(new SimulatedAdvertisementSource(), NoLog.Instance), _monitor, _engine, TestSignalLog.For(_monitor), power.Object, NoLog.Instance);
        host.Start();

        suspending();
        Assert.True(_monitor.IsSuspended);

        resumed();
        Assert.False(_monitor.IsSuspended);
    }

    [Fact]
    public void Host_StopsListeningToPowerEvents_WhenDisposed()
    {
        var power = new Mock<ISystemPowerEvents>();
        var listening = new Mock<IDisposable>();
        power.Setup(p => p.Listen(It.IsAny<Action>(), It.IsAny<Action>())).Returns(listening.Object);
        var host = new ProximityAutomationHost(new BleService(new SimulatedAdvertisementSource(), NoLog.Instance), _monitor, _engine, TestSignalLog.For(_monitor), power.Object, NoLog.Instance);
        host.Start();

        host.Dispose();

        listening.Verify(l => l.Dispose(), Times.Once());
    }
}
