namespace WanderLock.Test.Proximity;

/// <summary>
/// Tests for the automation loop ported from the macOS AppDelegate (updatePresence, evaluateAutomaticLock),
/// with the Windows unlock strategy from DECISIONS.md 8.
/// </summary>
public class ProximityAutomationEngineTests
{
    private static readonly Guid Phone = Guid.Parse("00000000-0000-0000-0000-000000000001");

    private TimeSpan _now = TimeSpan.FromSeconds(1000);
    private readonly FakeIdle _idle = new();
    private readonly FakeWorkstation _workstation = new();
    private readonly ProximityMonitor _monitor;
    private readonly ProximityAutomationEngine _engine;
    private readonly Mock<IAutomationReaction> _reactions = new();
    private readonly List<AwayAction> _locks = [];
    private readonly List<PresenceUpdate> _returns = [];
    private readonly List<AwayAction> _returnedFrom = [];

    public ProximityAutomationEngineTests()
    {
        var settings = new Settings { AwayAfter = 10_000, SignalTimeout = 60_000 };
        _monitor = new ProximityMonitor(() => _now, settings);
        _reactions.Setup(r => r.AutomaticallyLocked(It.IsAny<AwayAction>())).Callback((AwayAction locked) => _locks.Add(locked));
        _reactions.Setup(r => r.UserReturned(It.IsAny<PresenceUpdate>(), It.IsAny<AwayAction>(), It.IsAny<bool>()))
            .Callback((PresenceUpdate u, AwayAction from, bool _) => { _returns.Add(u); _returnedFrom.Add(from); });
        _engine = new ProximityAutomationEngine(_monitor, _idle, _workstation, settings, _reactions.Object);
        _monitor.SetMonitoredDevices([Phone]);
    }

    private sealed class FakeIdle : IIdleTimeSource
    {
        public TimeSpan Idle { get; set; } = TimeSpan.FromHours(1);
        public TimeSpan GetIdleTime() => Idle;
    }

    private sealed class FakeWorkstation : IWorkstation
    {
        public int LockCount, DisplayOffCount, DisplayOnCount;
        public bool LockWorks { get; set; } = true;
        public bool IsSimulated { get; set; }
        public bool IsLocked { get; set; }
        public LockProgress Progress { get; set; }
        public bool Lock() { LockCount++; IsLocked = LockWorks; Progress = LockWorks ? LockProgress.Started : LockProgress.None; return LockWorks; }
        public LockProgress CheckLock() => Progress;

        /// <summary>Windows accepted the lock, but the session stays open.</summary>
        public void TheLockCameToNothing() => (IsLocked, Progress) = (false, LockProgress.Failed);
        public void TurnOffDisplay() => DisplayOffCount++;
        public void WakeDisplay() => DisplayOnCount++;
    }

    private void At(double seconds) => _now = TimeSpan.FromSeconds(1000 + seconds);

    private void Samples(int rssi, int from, int to)
    {
        for (var t = from; t <= to; t++)
        {
            At(t);
            _monitor.OnSample(Phone, rssi);
        }
    }

    private void TickAt(double seconds)
    {
        At(seconds);
        _engine.Tick();
    }

    // ----- Locking -----

    [Fact]
    public void DeviceAway_LocksOnce_WithReasonAndDevice() // LOCK-1, LOCK-13
    {
        Samples(-90, 0, 10);

        Assert.Equal(1, _workstation.LockCount);
        var lockEvent = Assert.Single(_locks);
        Assert.Equal(AwayReason.Away, lockEvent.Reason);
        Assert.Equal(Phone, lockEvent.Device);
        Assert.Equal(-90, lockEvent.Rssi);
        Assert.Equal(AwayOutcome.SessionLocked, lockEvent.Outcome);
        Assert.False(lockEvent.IsSimulated);

        Samples(-90, 11, 20);
        TickAt(21);
        Assert.Equal(1, _workstation.LockCount);
    }

    [Fact]
    public void SimulatedWorkstation_MarksTheLockSimulated() // LOCK-28
    {
        _workstation.IsSimulated = true; // the dry run: listeners must not act as if the PC locked

        Samples(-90, 0, 10);

        Assert.True(Assert.Single(_locks).IsSimulated);
    }

    [Fact]
    public void SignalLost_LocksWithLostReason() // LOCK-4
    {
        Samples(-70, 0, 0);

        TickAt(60);

        Assert.Equal(1, _workstation.LockCount);
        Assert.Equal(AwayReason.Lost, Assert.Single(_locks).Reason);
    }

    [Fact]
    public void LockOnSignalLossOff_SignalLossDoesNotLock() // LOCK-4
    {
        _engine.Configure(new Settings { AwayAfter = 10_000, SignalTimeout = 60_000, LockOnSignalLoss = false });

        TickAt(60);
        TickAt(61);
        TickAt(200);

        Assert.Equal(0, _workstation.LockCount);
    }

    [Fact]
    public void AlreadyLocked_DoesNotLockAgain() // LOCK-16
    {
        _workstation.IsLocked = true;

        Samples(-90, 0, 10);
        TickAt(11);

        Assert.Equal(0, _workstation.LockCount);
        Assert.Empty(_locks);
    }

    [Fact]
    public void AlreadyLocked_LeavesTheDisplayAlone() // LOCK-16
    {
        _engine.Configure(new Settings { AwayAfter = 10_000, SignalTimeout = 60_000, TurnOffDisplayWhenAway = true });
        _workstation.IsLocked = true;

        Samples(-90, 0, 10);
        TickAt(11);

        Assert.Equal(0, _workstation.DisplayOffCount);
        Assert.Empty(_locks);
    }

    [Fact]
    public void PreventLockWhileInUse_WaitsForIdle_ThenLocks() // LOCK-8, LOCK-11
    {
        _engine.Configure(new Settings { AwayAfter = 10_000, SignalTimeout = 60_000, PreventLockWhileInUse = true, InUseFor = 10_000 });
        _idle.Idle = TimeSpan.FromSeconds(1);

        Samples(-90, 0, 10);
        TickAt(10.5);
        Assert.Equal(0, _workstation.LockCount);

        // Weak readings continue; the lock checks keep running until the user is idle long enough.
        Samples(-90, 11, 14);
        _idle.Idle = TimeSpan.FromSeconds(10);
        TickAt(15);

        Assert.Equal(1, _workstation.LockCount);
    }

    [Fact]
    public void ReadingWithAWeakSignal_DoesNotLock_BeforeTheInUseTime() // LOCK-8
    {
        _engine.Configure(new Settings { AwayAfter = 5_000, SignalTimeout = 60_000, InUseFor = 30_000 });
        for (var t = 0; t <= 29; t++)
        {
            _idle.Idle = TimeSpan.FromSeconds(t); // the last key was pressed at 0
            Samples(-90, t, t);
            TickAt(t);
        }
        Assert.Equal(0, _workstation.LockCount);

        _idle.Idle = TimeSpan.FromSeconds(30);
        TickAt(30);

        Assert.Equal(1, _workstation.LockCount);
    }

    [Fact]
    public void WalkingAway_LocksAfterAwayAfter_WithTheDefaultTimes() // LOCK-2, LOCK-9
    {
        _engine.Configure(new Settings());
        for (var t = 0; t <= 19; t++)
        {
            _idle.Idle = TimeSpan.FromSeconds(t); // the last key was pressed at 0
            Samples(t < 5 ? -50 : -90, t, t);
            TickAt(t);
        }
        Assert.Equal(0, _workstation.LockCount);

        for (var t = 20; t <= 23; t++) // the signal counts as weak from 7: it is smoothed
        {
            _idle.Idle = TimeSpan.FromSeconds(t);
            Samples(-90, t, t);
            TickAt(t);
        }

        Assert.Equal(1, _workstation.LockCount);
    }

    [Fact]
    public void ALockHeldBackByUse_IsReportedOnce_UntilTheDeviceIsBack()
    {
        _engine.Configure(new Settings { AwayAfter = 10_000, SignalTimeout = 60_000, PreventLockWhileInUse = true, InUseFor = 10_000 });
        _idle.Idle = TimeSpan.FromSeconds(1);

        for (var t = 0; t <= 20; t++)
        {
            Samples(-90, t, t);
            TickAt(t);
        }
        _reactions.Verify(r => r.LockDelayed(new DelayedAwayAction(LockDelay.PcInUse, AwayReason.Away, AwayOutcome.SessionLocked, Phone, -90)), Times.Once);

        for (var t = 21; t <= 50; t++)
        {
            Samples(t < 30 ? -50 : -90, t, t);
            TickAt(t);
        }
        _reactions.Verify(r => r.LockDelayed(It.IsAny<DelayedAwayAction>()), Times.Exactly(2));
        Assert.Empty(_locks);
    }

    [Theory]
    [InlineData(true, AwayOutcome.SessionLocked)]
    [InlineData(false, AwayOutcome.DisplayOff)]
    public void ALostSignalWhileInUse_IsReportedWithItsReason_AndWhatIsHeldBack(bool lockEnabled, AwayOutcome held)
    {
        _engine.Configure(new Settings
        {
            AwayAfter = 10_000,
            SignalTimeout = 60_000,
            PreventLockWhileInUse = true,
            LockWhenAway = lockEnabled,
            TurnOffDisplayWhenAway = true,
        });
        _idle.Idle = TimeSpan.FromSeconds(1);

        Samples(-50, 0, 5);
        for (var t = 6; t <= 70; t++)
            TickAt(t);

        _reactions.Verify(r => r.LockDelayed(It.Is<DelayedAwayAction>(d => d.Reason == AwayReason.Lost && d.Outcome == held)), Times.Once);
    }

    [Fact]
    public void ALockThatWindowsRefuses_IsReportedOnce()
    {
        _workstation.LockWorks = false;

        for (var t = 0; t <= 20; t++)
        {
            Samples(-90, t, t);
            TickAt(t);
        }

        Assert.True(_workstation.LockCount > 1);
        _reactions.Verify(r => r.LockDelayed(new DelayedAwayAction(LockDelay.Refused, AwayReason.Away, AwayOutcome.SessionLocked, Phone, -90)), Times.Once);
    }

    [Fact]
    public void ALockThatWorksAtOnce_WasNotDelayed()
    {
        Samples(-90, 0, 10);

        Assert.Single(_locks);
        _reactions.Verify(r => r.LockDelayed(It.IsAny<DelayedAwayAction>()), Times.Never);
    }

    [Fact]
    public void ALockWaitingForIdle_SurvivesAGapInTheSignal() // LOCK-11
    {
        _engine.Configure(new Settings { AwayAfter = 10_000, SignalTimeout = 60_000, PreventLockWhileInUse = true, InUseFor = 10_000 });
        _idle.Idle = TimeSpan.FromSeconds(1);
        Samples(-90, 0, 10);
        for (var t = 11; t <= 20; t++)
            TickAt(t); // no samples, still typing
        Assert.Equal(0, _workstation.LockCount);

        _idle.Idle = TimeSpan.FromSeconds(10);
        TickAt(21);

        Assert.Equal(1, _workstation.LockCount);
    }

    [Fact]
    public void ALockWaitingForIdle_SurvivesASignalThatIsNeitherWeakNorClose() // LOCK-11
    {
        // At the desk with a poor signal: weak long enough to count as away while typing, then a little better but
        // not close, then the user leaves. The device never counted as back, so its presence doesn't change again.
        _engine.Configure(new Settings { AwayAfter = 10_000, SignalTimeout = 60_000, PreventLockWhileInUse = true, InUseFor = 10_000 });
        _idle.Idle = TimeSpan.FromSeconds(1);
        Samples(-90, 0, 10);
        for (var t = 11; t <= 20; t++)
        {
            Samples(-75, t, t);
            TickAt(t);
        }

        _idle.Idle = TimeSpan.FromHours(1);
        TickAt(21);
        Assert.Equal(0, _workstation.LockCount); // not weak now
        for (var t = 22; t <= 36; t++)
        {
            Samples(-90, t, t);
            TickAt(t);
        }

        Assert.Equal(1, _workstation.LockCount);
    }

    [Fact]
    public void DeviceReturnsBeforeDelay_DoesNotLock() // LOCK-12
    {
        Samples(-90, 0, 5);
        Samples(-55, 6, 15);
        TickAt(16);

        Assert.Equal(0, _workstation.LockCount);
    }

    [Fact]
    public void LeavingAgainAfterReturn_LocksAgain() // LOCK-13
    {
        Samples(-90, 0, 10);
        _workstation.IsLocked = false; // the user unlocked the PC after returning
        Samples(-55, 11, 15);

        Samples(-90, 16, 30);

        Assert.Equal(2, _workstation.LockCount);
    }

    [Fact]
    public void TurningLockingOff_CancelsALockThatIsWaitingForIdle() // LOCK-21
    {
        var settings = new Settings { AwayAfter = 10_000, SignalTimeout = 60_000, PreventLockWhileInUse = true, InUseFor = 10_000 };
        _engine.Configure(settings);
        _idle.Idle = TimeSpan.FromSeconds(1);
        Samples(-90, 0, 10);
        TickAt(10.5);
        Assert.Equal(0, _workstation.LockCount); // waiting for the user to stop typing

        settings.LockWhenAway = false;
        _engine.Configure(settings);
        _idle.Idle = TimeSpan.FromHours(1);
        TickAt(11);
        TickAt(12);

        Assert.Equal(0, _workstation.LockCount);
    }

    // ----- Turning locking back on while the device is already away -----

    private static Settings LockingOn(bool enabled = true) =>
        new() { AwayAfter = 10_000, SignalTimeout = 60_000, LockWhenAway = enabled };

    [Fact]
    public void TurningLockingOn_WhileTheDeviceIsAway_LocksAfterOneSecond() // LOCK-20
    {
        _engine.Configure(LockingOn(false));
        Samples(-90, 0, 12); // away since 10 s, but locking is off
        Assert.Equal(0, _workstation.LockCount);

        _engine.Configure(LockingOn());
        TickAt(12.5);
        Assert.Equal(0, _workstation.LockCount); // not at once: the user has just clicked the menu

        Samples(-90, 13, 13);
        TickAt(13);
        var locked = Assert.Single(_locks);
        Assert.Equal(AwayReason.Away, locked.Reason);
        Assert.Equal(Phone, locked.Device);
        Assert.Equal(-90, locked.Rssi);
    }

    [Fact]
    public void TurningLockingOn_AfterTheSignalWasLost_LocksAfterOneSecond() // LOCK-20
    {
        _engine.Configure(LockingOn(false));
        Samples(-70, 0, 0);
        TickAt(61); // lost
        Assert.Equal(0, _workstation.LockCount);

        _engine.Configure(LockingOn());
        TickAt(62);

        Assert.Equal(AwayReason.Lost, Assert.Single(_locks).Reason);
    }

    [Fact]
    public void TurningLockingOffAgain_WithinTheSecond_DoesNotLock() // LOCK-21
    {
        _engine.Configure(LockingOn(false));
        Samples(-90, 0, 12);

        _engine.Configure(LockingOn());
        At(12.5);
        _engine.Configure(LockingOn(false));
        Samples(-90, 13, 15);
        TickAt(15);

        Assert.Equal(0, _workstation.LockCount);
    }

    [Fact]
    public void TurningLockingOn_WhileTheDeviceIsClose_DoesNotLock() // LOCK-20
    {
        _engine.Configure(LockingOn(false));
        Samples(-55, 0, 5);

        _engine.Configure(LockingOn());
        Samples(-55, 6, 10);
        TickAt(10);

        Assert.Equal(0, _workstation.LockCount);
    }

    [Fact]
    public void TurningLockingOn_KeepsActivityProtection() // LOCK-8, LOCK-20
    {
        _engine.Configure(LockingOn(false));
        Samples(-90, 0, 12);
        _idle.Idle = TimeSpan.FromSeconds(1); // still at the keyboard

        _engine.Configure(new Settings { AwayAfter = 10_000, SignalTimeout = 60_000, PreventLockWhileInUse = true, InUseFor = 10_000 });
        Samples(-90, 13, 14);
        TickAt(14);
        Assert.Equal(0, _workstation.LockCount);

        _idle.Idle = TimeSpan.FromSeconds(10);
        Samples(-90, 15, 15);
        TickAt(15);
        Assert.Equal(1, _workstation.LockCount);
    }

    /// <summary>
    /// "Any away" with phone and watch: the phone leaves at 10 s while the watch stays, then the watch drops out for
    /// 6 s (13–18 s, longer than the sample gap) and is seen close again, a fresh-close report for a device that was
    /// already present.
    /// </summary>
    private Guid PhoneLeaves_ThenTheWatchDropsOutAndIsBack(Settings settings)
    {
        var watch = Guid.NewGuid();
        settings.AwayDeviceRule = AwayDeviceRule.AnyAway;
        _engine.Configure(settings);
        _monitor.SetMonitoredDevices([Phone, watch]);
        for (var t = 0; t <= 22; t++)
        {
            At(t);
            _monitor.OnSample(Phone, -90);
            if (t is < 13 or > 18)
                _monitor.OnSample(watch, -55);
            _engine.Tick();
        }
        return watch;
    }

    [Fact]
    public void ALockWaitingForIdle_StillNamesTheDeviceThatLeft()
    {
        _idle.Idle = TimeSpan.FromSeconds(1); // the lock waits while the user types
        PhoneLeaves_ThenTheWatchDropsOutAndIsBack(
            new Settings { AwayAfter = 10_000, SignalTimeout = 60_000, PreventLockWhileInUse = true, InUseFor = 10_000 });
        Assert.Equal(0, _workstation.LockCount);

        _idle.Idle = TimeSpan.FromSeconds(30);
        TickAt(22.5);

        var locked = Assert.Single(_locks);
        Assert.Equal(Phone, locked.Device);
        Assert.Equal(-90, locked.Rssi);
    }

    [Fact]
    public void TurningLockingOn_NamesTheDeviceThatLeft_NotOneSeenCloseSince()
    {
        PhoneLeaves_ThenTheWatchDropsOutAndIsBack(
            new Settings { AwayAfter = 10_000, SignalTimeout = 60_000, LockWhenAway = false });

        _engine.Configure(new Settings { AwayAfter = 10_000, SignalTimeout = 60_000, AwayDeviceRule = AwayDeviceRule.AnyAway });
        _monitor.OnSample(Phone, -90);
        TickAt(23);

        Assert.Equal(Phone, Assert.Single(_locks).Device);
    }

    [Fact]
    public void AnyAway_WithAnotherDeviceClose_StillLocks() // LOCK-6
    {
        // Both rules hold (one device away, one close): the lock takes precedence, as on macOS.
        var watch = Guid.NewGuid();
        _engine.Configure(new Settings { AwayAfter = 10_000, SignalTimeout = 60_000, AwayDeviceRule = AwayDeviceRule.AnyAway });
        _monitor.SetMonitoredDevices([Phone, watch]);

        for (var t = 0; t <= 12; t++)
        {
            At(t);
            _monitor.OnSample(Phone, -90);
            _monitor.OnSample(watch, -55);
            _engine.Tick();
        }

        Assert.True(_monitor.Presence);
        Assert.Equal(1, _workstation.LockCount);
        Assert.Empty(_returns);
    }

    private static readonly Guid Watch = Guid.Parse("00000000-0000-0000-0000-000000000002");

    private void MonitorPhoneAndWatch_AnyAway()
    {
        _engine.Configure(new Settings { AwayAfter = 10_000, SignalTimeout = 60_000, AwayDeviceRule = AwayDeviceRule.AnyAway });
        _monitor.SetMonitoredDevices([Phone, Watch]);
    }

    /// <summary>One sample of each device a second; null: it isn't heard.</summary>
    private void Both(int? phone, int? watch, int from, int to)
    {
        for (var t = from; t <= to; t++)
        {
            At(t);
            if (phone is { } phoneRssi)
                _monitor.OnSample(Phone, phoneRssi);
            if (watch is { } watchRssi)
                _monitor.OnSample(Watch, watchRssi);
            _engine.Tick();
        }
    }

    private void TheUserSignsInByHand()
    {
        Assert.True(_workstation.IsLocked);
        _workstation.Progress = LockProgress.Locked;
        _engine.Tick();
        _workstation.IsLocked = false;
    }

    [Fact]
    public void AnyAway_AfterASignInByHand_ADropoutOfTheDeviceThatIsClose_DoesNotLockAgain() // LOCK-6, LOCK-13
    {
        MonitorPhoneAndWatch_AnyAway();
        Both(-55, -90, 0, 12); // the watch is gone, the phone is still close
        TheUserSignsInByHand();

        for (var t = 13; t < 100; t += 20)
        {
            Both(-55, -90, t, t + 9);
            Both(null, -90, t + 10, t + 19); // longer than the sample gap
        }
        Both(-55, -90, 113, 120);

        Assert.Equal(1, _workstation.LockCount);
    }

    [Fact]
    public void AnyAway_AfterASignInByHand_LocksAgain_WhenTheDeviceThatWasAwayHasBeenClose_AndLeaves() // LOCK-6, LOCK-13
    {
        MonitorPhoneAndWatch_AnyAway();
        Both(-55, -90, 0, 12);
        TheUserSignsInByHand();

        Both(-55, -55, 13, 20);
        Assert.Equal(1, _workstation.LockCount);

        Both(-55, -90, 21, 40);
        Assert.Equal(2, _workstation.LockCount);
    }

    [Fact]
    public void AnyAway_AfterASignInByHand_TheOtherDeviceLocksWhenItLeaves_ButNotWhenItComesBack() // LOCK-6, LOCK-13
    {
        MonitorPhoneAndWatch_AnyAway();
        Both(-55, -90, 0, 12);
        TheUserSignsInByHand();

        Both(-90, -90, 13, 30); // now the phone leaves too
        Assert.Equal(2, _workstation.LockCount);
        Assert.Equal(Phone, _locks[^1].Device);
        TheUserSignsInByHand();

        Both(-55, -90, 31, 50);
        Assert.Equal(2, _workstation.LockCount);
    }

    [Fact]
    public void AnyAway_ADeviceThatLeftWhileThePcWasLocked_DoesNotLockItLater_WhenTheOtherDropsOut() // LOCK-13, LOCK-16
    {
        MonitorPhoneAndWatch_AnyAway();
        Both(-55, -55, 0, 5);
        _workstation.IsLocked = true; // by the user
        Both(-55, -90, 6, 25);
        _workstation.IsLocked = false;

        Both(null, -90, 26, 35);
        Both(-55, -90, 36, 45);

        Assert.Equal(0, _workstation.LockCount);
    }

    // ----- What locking came to -----

    [Fact]
    public void ALockWindowsRefuses_IsNotReported_AndIsTriedAgainUntilItWorks() // LOCK-14, LOCK-15
    {
        _workstation.LockWorks = false;
        Samples(-90, 0, 10);
        TickAt(11);
        TickAt(12);
        Assert.Equal(3, _workstation.LockCount); // at once, then with each tick
        Assert.Empty(_locks);

        _workstation.LockWorks = true;
        TickAt(13);
        TickAt(14);

        Assert.Equal(4, _workstation.LockCount);
        var locked = Assert.Single(_locks);
        Assert.Equal((AwayReason.Away, Phone, -90), (locked.Reason, locked.Device, locked.Rssi)); // as the first try
    }

    [Fact]
    public void ALockWindowsRefuses_IsNotTriedAgain_OnceTheDeviceIsBack() // LOCK-12, LOCK-14
    {
        _workstation.LockWorks = false;
        Samples(-90, 0, 10);
        Samples(-55, 11, 15);
        var tries = _workstation.LockCount;

        TickAt(16);
        TickAt(17);

        Assert.Equal(tries, _workstation.LockCount);
        Assert.Empty(_returns); // nothing was locked, so there is nothing to return to
    }

    // ----- A lock that Windows accepts, but doesn't finish -----

    [Fact]
    public void ALockThatCameToNothing_IsTriedAgain_UntilThePcIsLocked() // LOCK-14
    {
        Samples(-90, 0, 10);
        TickAt(11);
        Assert.Equal(1, _workstation.LockCount); // Windows still has time

        _workstation.TheLockCameToNothing();
        TickAt(15);
        Assert.Equal(2, _workstation.LockCount);
        _workstation.TheLockCameToNothing();
        TickAt(20);
        Assert.Equal(3, _workstation.LockCount);

        _workstation.Progress = LockProgress.Locked;
        TickAt(21);
        TickAt(60);
        Assert.Equal(3, _workstation.LockCount);
    }

    [Fact]
    public void ALockThatCameToNothing_IsSaidOnce_AndReportedAgainOnceThePcIsLocked() // LOCK-15
    {
        Samples(-90, 0, 10);
        var first = Assert.Single(_locks);
        Assert.False(first.IsRepeat);

        for (var t = 15; t <= 30; t += 5)
        {
            _workstation.TheLockCameToNothing();
            TickAt(t);
        }
        _reactions.Verify(r => r.LockDelayed(new DelayedAwayAction(LockDelay.Unfinished, AwayReason.Away, AwayOutcome.SessionLocked, Phone, -90)), Times.Once);
        Assert.Single(_locks); // a further try is no news until it works

        _workstation.Progress = LockProgress.Locked;
        TickAt(31);
        TickAt(32);
        Assert.Equal([first, first with { IsRepeat = true }], _locks);
    }

    [Theory]
    [InlineData(false)] // back before the PC is locked after all
    [InlineData(true)]
    public void AfterALockThatCameToNothing_TheReturnIsReportedOnce(bool locksInTheEnd)
    {
        Samples(-90, 0, 10);
        _workstation.TheLockCameToNothing();
        TickAt(15);
        if (locksInTheEnd)
            _workstation.Progress = LockProgress.Locked;
        TickAt(16);

        Samples(-55, 17, 30);

        Assert.Single(_returns);
    }

    [Fact]
    public void ALockThatWorks_IsReportedOnce()
    {
        Samples(-90, 0, 10);

        _workstation.Progress = LockProgress.Locked;
        TickAt(11);
        TickAt(12);

        Assert.Single(_locks);
        _reactions.Verify(r => r.LockDelayed(It.IsAny<DelayedAwayAction>()), Times.Never);
    }

    [Fact]
    public void EachTry_ReachesTheNextStep_SoThatTheUnlockerKnowsWhoseLockItIs()
    {
        var locks = 0;
        using var listening = _engine.Listen(_ => { }, _ => locks++);
        Samples(-90, 0, 10);

        _workstation.TheLockCameToNothing();
        TickAt(15);

        Assert.Equal(2, locks);
    }

    [Fact]
    public void ALockThatCameToNothing_IsNotTriedAgain_OnceTheDeviceIsBack() // LOCK-14
    {
        Samples(-90, 0, 10);
        Samples(-55, 11, 14);
        _workstation.TheLockCameToNothing();

        TickAt(15);
        TickAt(16);

        Assert.Equal(1, _workstation.LockCount);
    }

    [Fact]
    public void ALockThatCameToNothing_IsNotTriedAgain_WithLockingTurnedOff() // LOCK-14
    {
        Samples(-90, 0, 10);
        _engine.Configure(LockingOn(false));
        _workstation.TheLockCameToNothing();

        TickAt(15);
        TickAt(16);

        Assert.Equal(1, _workstation.LockCount);
    }

    [Fact]
    public void ALockThatCameToNothing_WaitsWhileThePcIsInUse() // LOCK-8, LOCK-14
    {
        _engine.Configure(new Settings { AwayAfter = 10_000, SignalTimeout = 60_000, PreventLockWhileInUse = true, InUseFor = 10_000 });
        Samples(-90, 0, 10);
        Assert.Equal(1, _workstation.LockCount);

        _idle.Idle = TimeSpan.FromSeconds(1); // someone is there after all
        _workstation.TheLockCameToNothing();
        TickAt(15);
        TickAt(16);
        Assert.Equal(1, _workstation.LockCount);

        _idle.Idle = TimeSpan.FromSeconds(10);
        TickAt(17);
        Assert.Equal(2, _workstation.LockCount);
    }

    [Fact]
    public void AnUnlockByHand_WhileTheDeviceIsStillAway_DoesNotLockAgain() // LOCK-13
    {
        Samples(-90, 0, 10);
        _workstation.Progress = LockProgress.Locked;
        TickAt(11);

        _workstation.IsLocked = false; // the phone's battery is empty: the user signs in by hand
        Samples(-90, 12, 60);
        TickAt(61);

        Assert.Equal(1, _workstation.LockCount);
    }

    [Fact]
    public void TheNextTimeTheUserLeaves_ItIsANewLock_NotARepeat()
    {
        Samples(-90, 0, 10);
        _workstation.TheLockCameToNothing();
        TickAt(15);                           // tried again…
        Samples(-55, 16, 20);                 // …but the user is back before Windows reports it
        _workstation.IsLocked = false;
        _locks.Clear();

        Samples(-90, 21, 40);
        _workstation.Progress = LockProgress.Locked;
        TickAt(41);

        Assert.False(Assert.Single(_locks).IsRepeat);
    }

    // ----- Locking, and turning the display off -----

    private static Settings LockAndDisplayOff() => new() { AwayAfter = 10_000, SignalTimeout = 60_000, TurnOffDisplayWhenAway = true };

    [Fact]
    public void TheDisplay_GoesOff_OnceThePcIsReallyLocked() // LOCK-17
    {
        _engine.Configure(LockAndDisplayOff());
        Samples(-90, 0, 10);
        TickAt(11);
        Assert.Equal(1, _workstation.LockCount);
        Assert.Equal(0, _workstation.DisplayOffCount); // Windows has only started the lock

        _workstation.Progress = LockProgress.Locked;
        TickAt(12);
        TickAt(13);

        Assert.Equal(1, _workstation.DisplayOffCount);
    }

    [Fact]
    public void ALockThatCameToNothing_LeavesTheDisplayOn_UntilOneWorks() // LOCK-18
    {
        _engine.Configure(LockAndDisplayOff());
        Samples(-90, 0, 10);
        for (var t = 15; t <= 25; t += 5)
        {
            _workstation.TheLockCameToNothing();
            TickAt(t);
        }
        Assert.Equal(4, _workstation.LockCount);
        Assert.Equal(0, _workstation.DisplayOffCount);

        _workstation.Progress = LockProgress.Locked;
        TickAt(26);

        Assert.Equal(1, _workstation.DisplayOffCount);
    }

    [Fact]
    public void BackBeforeTheLockIsConfirmed_TheDisplayStaysOn() // LOCK-32
    {
        _engine.Configure(LockAndDisplayOff());
        Samples(-90, 0, 10);
        Samples(-55, 11, 14);

        _workstation.Progress = LockProgress.Locked;
        TickAt(15);
        TickAt(16);

        Assert.Equal(1, _workstation.LockCount);
        Assert.Equal(0, _workstation.DisplayOffCount);
        _reactions.Verify(r => r.DisplayLeftOn(), Times.Once);
    }

    [Fact]
    public void SignedInByHandBeforeTheLockIsConfirmed_TheDisplayStaysOn() // LOCK-32
    {
        _engine.Configure(LockAndDisplayOff());
        Samples(-90, 0, 10);

        (_workstation.Progress, _workstation.IsLocked) = (LockProgress.Locked, false); // locked and unlocked since the last tick
        TickAt(11);

        Assert.Equal(0, _workstation.DisplayOffCount);
        _reactions.Verify(r => r.DisplayLeftOn(), Times.Once);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ADisplayThatGoesOff_OrMayStayOn_IsNotLeftOn(bool turnsOffDisplay)
    {
        _engine.Configure(new Settings { AwayAfter = 10_000, SignalTimeout = 60_000, TurnOffDisplayWhenAway = turnsOffDisplay });
        Samples(-90, 0, 10);

        _workstation.Progress = LockProgress.Locked;
        TickAt(11);

        _reactions.Verify(r => r.DisplayLeftOn(), Times.Never);
    }

    [Fact]
    public void ASleepBeforeTheLockIsConfirmed_LeavesTheDisplayOn_ForWhoeverWakesThePc()
    {
        _engine.Configure(LockAndDisplayOff());
        Samples(-90, 0, 10);
        _engine.Suspend();
        _workstation.Progress = LockProgress.Locked;

        At(500);
        _engine.Resume();
        TickAt(501);

        Assert.Equal(0, _workstation.DisplayOffCount);
    }

    // ----- Only turning the display off -----

    [Fact]
    public void TheReturn_UndoesWhatWasDoneAtTheLock_EvenIfTheChoicesChangedSince() // LOCK-19
    {
        _engine.Configure(new Settings { AwayAfter = 10_000, SignalTimeout = 60_000, LockWhenAway = false, TurnOffDisplayWhenAway = true, WakeDisplayWhenBack = true });
        Samples(-90, 0, 10); // display off

        _engine.Configure(new Settings { AwayAfter = 10_000, SignalTimeout = 60_000, WakeDisplayWhenBack = true });
        Samples(-55, 11, 14);

        Assert.Equal(1, _workstation.DisplayOnCount);
    }

    [Fact]
    public void OnlyTheDisplay_TurnsDisplayOffInsteadOfLocking_AndWakesItOnReturn() // LOCK-17, LOCK-19
    {
        _engine.Configure(new Settings { AwayAfter = 10_000, SignalTimeout = 60_000, LockWhenAway = false, TurnOffDisplayWhenAway = true, WakeDisplayWhenBack = true });

        Samples(-90, 0, 10);

        Assert.Equal(0, _workstation.LockCount);
        Assert.Equal(1, _workstation.DisplayOffCount);
        Assert.Equal(AwayOutcome.DisplayOff, Assert.Single(_locks).Outcome);

        Samples(-55, 11, 14);

        Assert.Equal(1, _workstation.DisplayOnCount);
        Assert.Single(_returns);
    }

    [Fact]
    public void OnlyTheDisplay_ADeviceFollowedByNameThatOnlyLocks_StillWakesTheDisplayOnReturn() // LOCK-19
    {
        // Decision 16 keeps such a device from unlocking; turning back on a display the app turned off unlocks nothing.
        var settings = new Settings { AwayAfter = 10_000, SignalTimeout = 60_000, LockWhenAway = false, TurnOffDisplayWhenAway = true, WakeDisplayWhenBack = true };
        settings.Follow("MyPhone", 0x004C);
        var phone = settings.FollowedDevices[0].Id;
        _engine.Configure(settings);
        _monitor.SetMonitoredDevices([phone]);

        for (var t = 0; t <= 14; t++)
        {
            At(t);
            _monitor.OnSample(phone, t <= 10 ? -90 : -55);
        }

        Assert.Equal(1, _workstation.DisplayOffCount);
        Assert.Equal(1, _workstation.DisplayOnCount);
    }

    [Fact]
    public void OnlyTheDisplay_DoesNotWakeDisplayItNeverTurnedOff() // LOCK-19
    {
        _engine.Configure(new Settings { AwayAfter = 10_000, SignalTimeout = 60_000, LockWhenAway = false, TurnOffDisplayWhenAway = true, WakeDisplayWhenBack = true });

        Samples(-55, 0, 2);

        Assert.Equal(0, _workstation.DisplayOnCount);
    }

    [Fact]
    public void CloseEvidenceWithoutAnAutomaticLock_IsNotAReturn()
    {
        // A short dropout at the desk followed by fresh close readings.
        Samples(-55, 0, 2);
        Samples(-55, 9, 11);

        Assert.Empty(_returns);
    }

    [Fact]
    public void Locked_ReturnRaisesEvent_WithoutWakingDisplay()
    {
        Samples(-90, 0, 10);

        Samples(-55, 11, 14);

        var update = Assert.Single(_returns);
        Assert.Equal(Phone, update.Device);
        Assert.Equal(0, _workstation.DisplayOnCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheReturn_SaysWhatItEnds(bool isSimulated)
    {
        _workstation.IsSimulated = isSimulated;
        Samples(-90, 0, 10);

        Samples(-55, 11, 14);

        Assert.Equal(Assert.Single(_locks), Assert.Single(_returnedFrom));
        Assert.Equal(isSimulated, _returnedFrom[0].IsSimulated);
    }

    [Fact]
    public void PresenceWithoutStableEvidence_IsNotAReturn()
    {
        // Removing an away device leaves only a device that is present on the benefit of the doubt.
        var watch = Guid.NewGuid();
        _engine.Configure(new Settings { AwayAfter = 10_000, SignalTimeout = 60_000, BackDeviceRule = BackDeviceRule.AllClose, AwayDeviceRule = AwayDeviceRule.AnyAway });
        _monitor.SetMonitoredDevices([Phone, watch]);
        Samples(-90, 0, 10);
        Assert.Equal(1, _workstation.LockCount);

        _monitor.SetMonitoredDevices([watch]);

        Assert.True(_monitor.Presence);
        Assert.Empty(_returns);
    }

    // ----- Lifetime -----

    [Fact]
    public void Tick_FiresMonitorDeadlines() // LOCK-5
    {
        TickAt(60); // never seen → lost → lock

        Assert.Equal(1, _workstation.LockCount);
    }

    [Fact]
    public void Dispose_StopsReactingToPresenceChanges()
    {
        _engine.Dispose();

        Samples(-90, 0, 10);

        Assert.Equal(0, _workstation.LockCount);
    }

    // ----- The next step of the decision path (the unlocker) -----

    [Fact]
    public void PresenceUpdates_ArePassedOn_AfterTheEngineHasActedOnThem()
    {
        var updates = new List<(bool IsAway, int LocksSoFar)>();
        using var listening = _engine.Listen(u => updates.Add((u.IsAway, _workstation.LockCount)), _ => { });

        Samples(-55, 0, 3);
        Samples(-90, 4, 20);

        Assert.Contains((false, 0), updates); // close
        Assert.Contains((true, 1), updates);  // away: the engine had already locked
    }

    [Fact]
    public void ALock_ReachesTheNextStep_BeforeTheUpdateThatCausedIt()
    {
        var steps = new List<string>();
        using var listening = _engine.Listen(u => steps.Add(u.IsAway ? "away" : "close"), _ => steps.Add("locked"));

        Samples(-90, 0, 10);

        var locked = steps.IndexOf("locked");
        Assert.True(locked >= 0, string.Join(", ", steps));
        Assert.Equal("away", steps[locked + 1]);
    }

    [Fact]
    public void ALock_ReachesTheNextStep_WithItsDetails()
    {
        var locks = new List<AwayAction>();
        using var listening = _engine.Listen(_ => { }, locks.Add);

        Samples(-90, 0, 10);

        Assert.Equal(Assert.Single(_locks), Assert.Single(locks));
    }

    [Fact]
    public void ALock_ReachesTheReactions_AfterTheDecisionPath()
    {
        var steps = new List<string>();
        _reactions.Setup(r => r.AutomaticallyLocked(It.IsAny<AwayAction>())).Callback(() => steps.Add("reactions"));
        using var listening = _engine.Listen(_ => { }, _ => steps.Add("unlocker"));

        Samples(-90, 0, 10);

        Assert.Equal(["unlocker", "reactions"], steps);
    }

    [Fact]
    public void WithoutReactions_LockingStillWorks()
    {
        var settings = new Settings { AwayAfter = 10_000 };
        var monitor = new ProximityMonitor(() => _now, settings);
        using var engine = new ProximityAutomationEngine(monitor, _idle, _workstation, settings, AutomationReactions.None);
        monitor.SetMonitoredDevices([Phone]);

        for (var t = 0; t <= 10; t++)
        {
            At(t);
            monitor.OnSample(Phone, -90);
        }

        Assert.Equal(1, _workstation.LockCount);
    }

    [Fact]
    public void Dispose_StopsListeningToTheMonitor()
    {
        _engine.Dispose();

        using var listening = _monitor.Listen(_ => { }); // the monitor's one listener is free again
    }

    // ----- Why nothing is done, for the log -----

    private void Seconds(int? rssi, int from, int to)
    {
        for (var t = from; t <= to; t++)
        {
            if (rssi is { } heard)
                Samples(heard, t, t);
            TickAt(t);
        }
    }

    private List<(NoLockReason Why, Guid? Device)> NotLocked =>
        [.. _reactions.Invocations.Where(i => i.Method.Name == nameof(IAutomationReaction.NotLocked))
            .Select(i => ((NoLockReason)i.Arguments[0]!, (Guid?)i.Arguments[1]))];

    [Fact]
    public void ALostSignal_WithDoNotLock_SaysWhyNothingIsDone_OnceForEachAbsence() // LOCK-4
    {
        _engine.Configure(new Settings { AwayAfter = 10_000, SignalTimeout = 60_000, LockOnSignalLoss = false });
        Seconds(-50, 0, 5);

        Seconds(null, 6, 200);
        Assert.Equal([(NoLockReason.SignalLossIgnored, Phone)], NotLocked);

        Seconds(-50, 201, 205);
        Seconds(null, 206, 400);
        Assert.Equal([NoLockReason.SignalLossIgnored, NoLockReason.SignalLossIgnored], NotLocked.Select(n => n.Why)); // not that it got better on its way back
        Assert.Empty(_locks);
    }

    [Fact]
    public void WithBothActionsOff_ItSaysWhyNothingIsDone()
    {
        _engine.Configure(new Settings { AwayAfter = 10_000, SignalTimeout = 60_000, LockWhenAway = false });

        Seconds(-90, 0, 60);

        Assert.Equal([(NoLockReason.BothActionsOff, Phone)], NotLocked);
    }

    [Fact]
    public void AfterALockAndASignInByHand_ASleepSaysWhyItDoesNotLockAgain() // LOCK-13
    {
        Seconds(-90, 0, 20);
        _workstation.IsLocked = false; // signed in by hand
        _workstation.Progress = LockProgress.None;
        _engine.Suspend();
        _engine.Resume();

        Seconds(-90, 21, 60);

        Assert.Equal([(NoLockReason.AlreadyDone, Phone)], NotLocked);
        Assert.Single(_locks);
    }

    [Fact]
    public void WhileThePcIsLocked_ItNeedsNoReasonForNotLocking() // LOCK-16
    {
        Seconds(-90, 0, 20);
        _workstation.Progress = LockProgress.None;
        _engine.Suspend();
        _engine.Resume();

        Seconds(-90, 21, 60);

        Assert.Empty(NotLocked);
    }

    [Fact]
    public void ASignalThatGetsBetterWhileThePcIsInUse_IsNamedOnce() // LOCK-11
    {
        _engine.Configure(new Settings { AwayAfter = 10_000, SignalTimeout = 60_000, AwayRssiThreshold = -80, BackRssiThreshold = -60 });
        _idle.Idle = TimeSpan.Zero;
        Seconds(-90, 0, 20);

        for (var t = 21; t < 81; t += 20) // between the two limits, and weak again, several times
        {
            Seconds(-70, t, t + 9);
            Seconds(-90, t + 10, t + 19);
        }

        Assert.Equal([(NoLockReason.SignalImproved, Phone)], NotLocked);
        _reactions.Verify(r => r.LockDelayed(It.IsAny<DelayedAwayAction>()), Times.Once);
    }

    [Fact]
    public void ALock_NeedsNoReasonForNotLocking()
    {
        Seconds(-50, 0, 5);
        Seconds(-90, 6, 60);

        Assert.Single(_locks);
        Assert.Empty(NotLocked);
    }

    [Fact]
    public void Configure_RejectsInvalidSettings()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _engine.Configure(new Settings { AwayAfter = -1 }));
    }

    [Fact]
    public void Constructor_RejectsNullArguments()
    {
        var settings = new Settings();
        Assert.Throws<ArgumentNullException>(() => new ProximityAutomationEngine(null!, _idle, _workstation, settings, _reactions.Object));
        Assert.Throws<ArgumentNullException>(() => new ProximityAutomationEngine(_monitor, null!, _workstation, settings, _reactions.Object));
        Assert.Throws<ArgumentNullException>(() => new ProximityAutomationEngine(_monitor, _idle, null!, settings, _reactions.Object));
        Assert.Throws<ArgumentNullException>(() => new ProximityAutomationEngine(_monitor, _idle, _workstation, null!, _reactions.Object));
        Assert.Throws<ArgumentNullException>(() => new ProximityAutomationEngine(_monitor, _idle, _workstation, settings, null!));
    }

    [Fact]
    public void ALock_AlwaysHasAReason()
    {
        // The script, the notification and the menu tell "away" from "lost": a lock with neither would be reported as lost.
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new AwayAction(AwayReason.None, AwayOutcome.SessionLocked, Device: null, Rssi: null));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new AwayAction(AwayReason.Away, AwayOutcome.None, Device: null, Rssi: null));
        Assert.Equal(AwayReason.None, default);
    }
}
