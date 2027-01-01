namespace WanderLock.Test.Proximity;

/// <summary>
/// System sleep (and Bluetooth off) suspends monitoring, as in the macOS app's
/// suspendMonitoringForSystemSleep / resumeMonitoringAfterSystemWake: evidence is discarded, and the times start again.
/// Unlike there, a device that is weak or lost after that locks the PC even if it hasn't been close since.
/// </summary>
public class SuspendResumeTests
{
    private static readonly Guid Phone = Guid.Parse("00000000-0000-0000-0000-000000000001");

    private TimeSpan _now = TimeSpan.FromSeconds(1000);
    private readonly Mock<IWorkstation> _workstation = new();
    private readonly ProximityMonitor _monitor;
    private readonly ProximityAutomationEngine _engine;
    private readonly List<PresenceUpdate> _updates = [];
    private TimeSpan _idle = TimeSpan.FromHours(1); // since the last keyboard or mouse input

    public SuspendResumeTests()
    {
        var settings = new Settings { AwayAfter = 5_000 }; // 5 s delay, 60 s signal timeout
        _workstation.Setup(w => w.Lock()).Returns(true);
        var idle = new Mock<IIdleTimeSource>();
        idle.Setup(i => i.GetIdleTime()).Returns(() => _idle);
        _monitor = new ProximityMonitor(() => _now, settings);
        _engine = new ProximityAutomationEngine(_monitor, idle.Object, _workstation.Object, settings, AutomationReactions.None);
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
    public void AfterResume_ASilentDeviceIsLost_AfterTheWholeSignalTimeout() // LOCK-23
    {
        Samples(-55, 3);
        Wait(50); // silent before the suspension too, which doesn't count
        _monitor.Suspend();
        Wait(300);
        _monitor.Resume();
        _updates.Clear();

        Wait(59);
        Assert.False(_monitor.IsAway);
        Assert.Empty(_updates);

        Wait(1);
        Assert.True(_monitor.IsAway);
        Assert.Equal(AwayReason.Lost, _monitor.AutomaticLockReason(_idle, protectWhileActive: true));
    }

    [Fact]
    public void AfterResume_AWeakDeviceIsAway_AfterTheWholeAwayTime() // LOCK-23
    {
        Samples(-90, 4); // weak before the suspension too, which doesn't count
        _monitor.Suspend();
        Wait(300);
        _monitor.Resume();

        Samples(-90, 5); // since the first of them: 4 seconds
        Assert.False(_monitor.IsAway);

        Samples(-90, 1);
        Assert.True(_monitor.IsAway);
        Assert.Equal(AwayReason.Away, _monitor.AutomaticLockReason(_idle, protectWhileActive: true));
    }

    [Fact]
    public void Resume_WithoutASuspension_DoesNotStartTheTimesAgain()
    {
        Samples(-55, 3);
        Wait(50);

        _monitor.Resume();

        Wait(10);
        Assert.True(_monitor.IsAway);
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

    // After a suspend, a device is unknown, neither close nor away, until it is seen close or counts as away.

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
    public void HasUnseenDevices_FromTheSuspend_UntilEveryDeviceIsCloseOrAway()
    {
        MonitorPhoneAndWatch(AwayDeviceRule.AllAway);
        Assert.False(_monitor.HasUnseenDevices); // newly monitored devices start present

        _monitor.Suspend();
        Assert.True(_monitor.HasUnseenDevices);
        _monitor.Resume();

        BothSamples(-55, -90, 5); // the phone is close; the watch is weak, but not yet for long enough
        Assert.True(_monitor.HasUnseenDevices);

        BothSamples(-55, -90, 1);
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
    public void AfterResume_AllAway_NeedsEveryDeviceAway() // LOCK-6, LOCK-23
    {
        MonitorPhoneAndWatch(AwayDeviceRule.AllAway);
        _monitor.Suspend();
        _monitor.Resume();

        Samples(-55, 3);
        Samples(-90, 10); // the phone leaves; the watch was never heard
        Assert.False(_monitor.IsAway);

        Samples(-90, 47); // a minute after waking, the watch is lost
        Assert.True(_monitor.IsAway);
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

    private void VerifyLocks(int count) => _workstation.Verify(w => w.Lock(), Times.Exactly(count));

    private void Sleep()
    {
        _engine.Suspend();
        _now += TimeSpan.FromHours(8);
        _engine.Resume();
    }

    [Fact]
    public void AfterWake_AWeakDevice_Locks_AlthoughItHasNotBeenClose() // LOCK-23
    {
        Samples(-55, 3);
        Sleep();

        Samples(-90, 5);
        VerifyLocks(0);

        Samples(-90, 1);
        VerifyLocks(1);
    }

    [Fact]
    public void AfterWake_ASilentDevice_Locks_AfterTheSignalTimeout() // LOCK-23
    {
        Samples(-55, 3);
        Sleep();

        Wait(59);
        VerifyLocks(0);

        Wait(1);
        VerifyLocks(1);
    }

    [Fact]
    public void AfterWake_ASilentDevice_NeverLocks_WithDoNotLock() // LOCK-4, LOCK-23
    {
        _engine.Configure(new Settings { AwayAfter = 5_000, LockOnSignalLoss = false });
        Sleep();

        Wait(600);

        VerifyLocks(0);
    }

    [Fact]
    public void AfterWake_ThePcInUse_DoesNotLock_UntilItIsUnused() // LOCK-8, LOCK-11, LOCK-23
    {
        Samples(-55, 3);
        Sleep();
        _idle = TimeSpan.FromSeconds(1);

        Samples(-90, 30);
        Wait(60);
        VerifyLocks(0);

        _idle = TimeSpan.FromSeconds(59); // the signal is lost by now, so this takes the No-Signal Timeout
        Wait(1);
        VerifyLocks(0);

        _idle = TimeSpan.FromSeconds(60);
        Wait(1);
        VerifyLocks(1);
    }

    [Fact]
    public void AfterWake_ALockThatWaitedBefore_StillComes() // LOCK-22, LOCK-23
    {
        _idle = TimeSpan.Zero;
        Samples(-90, 10); // away, but the PC is in use
        Sleep();
        _idle = TimeSpan.FromHours(1);

        Samples(-90, 5);
        VerifyLocks(0);

        Samples(-90, 1);
        VerifyLocks(1);
    }

    // ----- One lock for each time the user leaves, also with a sleep in between -----

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void AfterALock_AndASignInByHand_SleepDoesNotMakeItLockAgain(int sleeps) // LOCK-13, LOCK-23
    {
        Samples(-55, 3);
        Samples(-90, 10);
        VerifyLocks(1); // and the user signs in without the phone

        for (var i = 0; i < sleeps; i++)
        {
            Sleep();
            Samples(-90, 30);
            Wait(100);
        }

        VerifyLocks(1);
    }

    [Fact]
    public void AfterALockSinceWaking_TheNextSleepDoesNotMakeItLockAgain() // LOCK-13, LOCK-23
    {
        Sleep();
        Wait(60);
        VerifyLocks(1);

        Sleep();
        Wait(600);

        VerifyLocks(1);
    }

    [Fact]
    public void AfterALock_AndAShortWake_TheAbsenceGoesOn() // LOCK-13, LOCK-23
    {
        Samples(-90, 10);
        VerifyLocks(1);

        Sleep();
        Wait(3); // too short to tell where the phone is
        Sleep();
        Wait(600);

        VerifyLocks(1);
    }

    [Fact]
    public void AfterALock_ADeviceCloseSinceWaking_LocksWhenItLeavesAgain() // LOCK-13
    {
        Samples(-90, 10);
        Sleep();
        Samples(-55, 3);

        Samples(-90, 10);

        VerifyLocks(2);
    }

    [Fact]
    public void AfterALock_AndAReturn_ADeviceThatIsGoneAfterTheNextSleep_Locks() // LOCK-13, LOCK-23
    {
        Samples(-90, 10);
        Samples(-55, 10); // back
        Sleep();

        Wait(60);

        VerifyLocks(2);
    }

    [Fact]
    public void AReturnThatAllCloseDoesNotReport_EndsTheAbsenceToo() // LOCK-6, LOCK-13, LOCK-23
    {
        MonitorPhoneAndWatch(AwayDeviceRule.AllAway, BackDeviceRule.AllClose);
        BothSamples(-90, -90, 10);
        VerifyLocks(1);
        Sleep();
        Samples(-55, 5); // the phone is close, the watch not heard: not "all close", but not away either
        Sleep();

        Wait(60);

        VerifyLocks(2);
    }

    [Fact]
    public void AnyAway_TheDeviceThatWasAwayBefore_DoesNotLockAgain_ButAnotherThatLeavesDoes() // LOCK-6, LOCK-13, LOCK-23
    {
        MonitorPhoneAndWatch(AwayDeviceRule.AnyAway, BackDeviceRule.AllClose);
        BothSamples(-55, -90, 10);
        VerifyLocks(1); // for the watch; the user signs in by hand
        Sleep();

        Samples(-55, 100); // the watch is still gone
        VerifyLocks(1);

        Samples(-90, 10); // now the phone leaves too
        VerifyLocks(2);
    }

    [Fact]
    public void AfterALockThatCameToNothing_TheLockIsStillDueAfterWaking() // LOCK-14, LOCK-23
    {
        var progress = LockProgress.None;
        _workstation.Setup(w => w.Lock()).Callback(() => progress = LockProgress.Started).Returns(true);
        _workstation.Setup(w => w.CheckLock()).Returns(() => progress);
        Samples(-90, 8);
        VerifyLocks(1);
        Sleep(); // before the system said whether the PC is locked
        progress = LockProgress.Failed;

        Samples(-90, 6);

        VerifyLocks(2);
    }

    [Fact]
    public void TurningOnLock_WhileBluetoothIsOff_LocksAfterOnlyTheDisplayWasTurnedOff() // LOCK-20, LOCK-23
    {
        _engine.Configure(new Settings { AwayAfter = 5_000, LockWhenAway = false, TurnOffDisplayWhenAway = true });
        Samples(-90, 10);
        _workstation.Verify(w => w.TurnOffDisplay(), Times.Once());

        _engine.Suspend();
        _engine.Configure(new Settings { AwayAfter = 5_000, TurnOffDisplayWhenAway = true });
        Wait(5);
        _engine.Resume();
        Samples(-90, 6);

        VerifyLocks(1);
    }

    [Fact]
    public void AfterTheDisplayWasTurnedOff_SleepDoesNotTurnItOffAgain() // LOCK-13, LOCK-17, LOCK-23
    {
        _engine.Configure(new Settings { AwayAfter = 5_000, LockWhenAway = false, TurnOffDisplayWhenAway = true });
        Samples(-90, 10);
        Sleep();

        Wait(600);

        _workstation.Verify(w => w.TurnOffDisplay(), Times.Once());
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
