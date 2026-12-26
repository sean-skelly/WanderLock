namespace BLEUnlock.Test.Proximity;

/// <summary>
/// Tests for the automation loop ported from the macOS AppDelegate (updatePresence, evaluateAutomaticLock),
/// with the Windows unlock strategy from PLAN §4 Risk 1.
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
    private readonly List<AutomaticLock> _locks = [];
    private readonly List<PresenceUpdate> _returns = [];

    public ProximityAutomationEngineTests()
    {
        var settings = new Settings { DelayToLock = 10_000, SignalTimeout = 60_000 };
        _monitor = new ProximityMonitor(() => _now, settings);
        _reactions.Setup(r => r.AutomaticallyLocked(It.IsAny<AutomaticLock>())).Callback((AutomaticLock locked) => _locks.Add(locked));
        _reactions.Setup(r => r.UserReturned(It.IsAny<PresenceUpdate>())).Callback((PresenceUpdate u) => _returns.Add(u));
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
        public int LockCount, ScreensaverCount, DisplayOffCount, DisplayOnCount;
        public bool LockWorks { get; set; } = true;
        public bool HasScreensaver { get; set; } = true;
        public bool IsSimulated { get; set; }
        public bool IsLocked { get; set; }
        public bool Lock() { LockCount++; IsLocked = LockWorks; return LockWorks; }
        public bool StartScreensaver() { ScreensaverCount++; return HasScreensaver; }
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
    public void DeviceAway_LocksOnce_WithReasonAndDevice()
    {
        Samples(-90, 0, 10);

        Assert.Equal(1, _workstation.LockCount);
        var lockEvent = Assert.Single(_locks);
        Assert.Equal(ProximityLockReason.Away, lockEvent.Reason);
        Assert.Equal(Phone, lockEvent.Device);
        Assert.Equal(-90, lockEvent.Rssi);
        Assert.Equal(LockOutcome.SessionLocked, lockEvent.Outcome);
        Assert.False(lockEvent.IsSimulated);

        Samples(-90, 11, 20);
        TickAt(21);
        Assert.Equal(1, _workstation.LockCount);
    }

    [Fact]
    public void SimulatedWorkstation_MarksTheLockSimulated()
    {
        _workstation.IsSimulated = true; // the dry run: listeners must not act as if the PC locked

        Samples(-90, 0, 10);

        Assert.True(Assert.Single(_locks).IsSimulated);
    }

    [Fact]
    public void SignalLost_LocksWithLostReason()
    {
        Samples(-70, 0, 0);

        TickAt(60);

        Assert.Equal(1, _workstation.LockCount);
        Assert.Equal(ProximityLockReason.Lost, Assert.Single(_locks).Reason);
    }

    [Fact]
    public void LockOnSignalLossOff_SignalLossDoesNotLock()
    {
        _engine.Configure(new Settings { DelayToLock = 10_000, SignalTimeout = 60_000, LockOnSignalLoss = false });

        TickAt(60);
        TickAt(61);
        TickAt(200);

        Assert.Equal(0, _workstation.LockCount);
    }

    [Fact]
    public void AlreadyLocked_DoesNotLockAgain()
    {
        _workstation.IsLocked = true;

        Samples(-90, 0, 10);
        TickAt(11);

        Assert.Equal(0, _workstation.LockCount);
        Assert.Empty(_locks);
    }

    [Fact]
    public void PreventLockWhileActive_WaitsForIdle_ThenLocks()
    {
        _engine.Configure(new Settings { DelayToLock = 10_000, SignalTimeout = 60_000, PreventLockWhileActive = true });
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
    public void DeviceReturnsBeforeDelay_DoesNotLock()
    {
        Samples(-90, 0, 5);
        Samples(-55, 6, 15);
        TickAt(16);

        Assert.Equal(0, _workstation.LockCount);
    }

    [Fact]
    public void LeavingAgainAfterReturn_LocksAgain()
    {
        Samples(-90, 0, 10);
        _workstation.IsLocked = false; // the user unlocked the PC after returning
        Samples(-55, 11, 15);

        Samples(-90, 16, 30);

        Assert.Equal(2, _workstation.LockCount);
    }

    [Fact]
    public void TurningLockingOff_CancelsALockThatIsWaitingForIdle()
    {
        var settings = new Settings { DelayToLock = 10_000, SignalTimeout = 60_000, PreventLockWhileActive = true };
        _engine.Configure(settings);
        _idle.Idle = TimeSpan.FromSeconds(1);
        Samples(-90, 0, 10);
        TickAt(10.5);
        Assert.Equal(0, _workstation.LockCount); // waiting for the user to stop typing

        settings.LockEnabled = false;
        _engine.Configure(settings);
        _idle.Idle = TimeSpan.FromHours(1);
        TickAt(11);
        TickAt(12);

        Assert.Equal(0, _workstation.LockCount);
    }

    // ----- Turning locking back on while the device is already away -----

    private static Settings LockingOn(bool enabled = true) =>
        new() { DelayToLock = 10_000, SignalTimeout = 60_000, LockEnabled = enabled };

    [Fact]
    public void TurningLockingOn_WhileTheDeviceIsAway_LocksAfterOneSecond()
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
        Assert.Equal(ProximityLockReason.Away, locked.Reason);
        Assert.Equal(Phone, locked.Device);
        Assert.Equal(-90, locked.Rssi);
    }

    [Fact]
    public void TurningLockingOn_AfterTheSignalWasLost_LocksAfterOneSecond()
    {
        _engine.Configure(LockingOn(false));
        Samples(-70, 0, 0);
        TickAt(61); // lost
        Assert.Equal(0, _workstation.LockCount);

        _engine.Configure(LockingOn());
        TickAt(62);

        Assert.Equal(ProximityLockReason.Lost, Assert.Single(_locks).Reason);
    }

    [Fact]
    public void TurningLockingOffAgain_WithinTheSecond_DoesNotLock()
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
    public void TurningLockingOn_WhileTheDeviceIsClose_DoesNotLock()
    {
        _engine.Configure(LockingOn(false));
        Samples(-55, 0, 5);

        _engine.Configure(LockingOn());
        Samples(-55, 6, 10);
        TickAt(10);

        Assert.Equal(0, _workstation.LockCount);
    }

    [Fact]
    public void TurningLockingOn_KeepsActivityProtection()
    {
        _engine.Configure(LockingOn(false));
        Samples(-90, 0, 12);
        _idle.Idle = TimeSpan.FromSeconds(1); // still at the keyboard

        _engine.Configure(new Settings { DelayToLock = 10_000, SignalTimeout = 60_000, PreventLockWhileActive = true });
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
        settings.LockDeviceLogic = LockDeviceLogic.AnyAway;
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
            new Settings { DelayToLock = 10_000, SignalTimeout = 60_000, PreventLockWhileActive = true });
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
            new Settings { DelayToLock = 10_000, SignalTimeout = 60_000, LockEnabled = false });

        _engine.Configure(new Settings { DelayToLock = 10_000, SignalTimeout = 60_000, LockDeviceLogic = LockDeviceLogic.AnyAway });
        _monitor.OnSample(Phone, -90);
        TickAt(23);

        Assert.Equal(Phone, Assert.Single(_locks).Device);
    }

    [Fact]
    public void AnyAway_WithAnotherDeviceClose_StillLocks()
    {
        // Both rules hold (one device away, one close): the lock takes precedence, as on macOS.
        var watch = Guid.NewGuid();
        _engine.Configure(new Settings { DelayToLock = 10_000, SignalTimeout = 60_000, LockDeviceLogic = LockDeviceLogic.AnyAway });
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

    // ----- What locking came to -----

    [Fact]
    public void ALockWindowsRefuses_IsNotReported_AndIsTriedAgainUntilItWorks()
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
        Assert.Equal((ProximityLockReason.Away, Phone, -90), (locked.Reason, locked.Device, locked.Rssi)); // as the first try
    }

    [Fact]
    public void ALockWindowsRefuses_IsNotTriedAgain_OnceTheDeviceIsBack()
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

    [Fact]
    public void AStartedScreensaver_IsReportedAsThat_Once()
    {
        _engine.Configure(new Settings { DelayToLock = 10_000, SignalTimeout = 60_000, UseScreensaverToLock = true });

        Samples(-90, 0, 20);
        TickAt(21);

        Assert.Equal(1, _workstation.ScreensaverCount);
        Assert.Equal(LockOutcome.ScreensaverStarted, Assert.Single(_locks).Outcome);
        Samples(-55, 22, 26);
        Assert.Single(_returns);
    }

    [Fact]
    public void WithoutAScreensaverToStart_ALockIsReported()
    {
        _workstation.HasScreensaver = false;
        _engine.Configure(new Settings { DelayToLock = 10_000, SignalTimeout = 60_000, UseScreensaverToLock = true });

        Samples(-90, 0, 20);

        Assert.Equal(LockOutcome.SessionLocked, Assert.Single(_locks).Outcome);
    }

    // ----- Unlock strategy -----

    [Fact]
    public void TheReturn_UndoesWhatWasDoneAtTheLock_EvenIfTheStrategyChangedSince()
    {
        _engine.Configure(new Settings { DelayToLock = 10_000, SignalTimeout = 60_000, UnlockStrategy = UnlockStrategy.BlankScreen });
        Samples(-90, 0, 10); // display off

        _engine.Configure(new Settings { DelayToLock = 10_000, SignalTimeout = 60_000, UnlockStrategy = UnlockStrategy.LockWorkstation });
        Samples(-55, 11, 14);

        Assert.Equal(1, _workstation.DisplayOnCount);
    }

    [Fact]
    public void BlankScreenStrategy_TurnsDisplayOffInsteadOfLocking_AndWakesItOnReturn()
    {
        _engine.Configure(new Settings { DelayToLock = 10_000, SignalTimeout = 60_000, UnlockStrategy = UnlockStrategy.BlankScreen });

        Samples(-90, 0, 10);

        Assert.Equal(0, _workstation.LockCount);
        Assert.Equal(1, _workstation.DisplayOffCount);
        Assert.Equal(LockOutcome.DisplayOff, Assert.Single(_locks).Outcome);

        Samples(-55, 11, 14);

        Assert.Equal(1, _workstation.DisplayOnCount);
        Assert.Single(_returns);
    }

    [Fact]
    public void BlankScreenStrategy_ADeviceFollowedByNameThatOnlyLocks_StillWakesTheDisplayOnReturn()
    {
        // Decision 16 keeps such a device from unlocking; turning back on a display the app turned off unlocks nothing.
        var settings = new Settings { DelayToLock = 10_000, SignalTimeout = 60_000, UnlockStrategy = UnlockStrategy.BlankScreen };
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
    public void BlankScreenStrategy_DoesNotWakeDisplayItNeverTurnedOff()
    {
        _engine.Configure(new Settings { DelayToLock = 10_000, SignalTimeout = 60_000, UnlockStrategy = UnlockStrategy.BlankScreen });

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
    public void LockStrategy_ReturnRaisesEvent_WithoutWakingDisplay()
    {
        Samples(-90, 0, 10);

        Samples(-55, 11, 14);

        var update = Assert.Single(_returns);
        Assert.Equal(Phone, update.Device);
        Assert.Equal(0, _workstation.DisplayOnCount);
    }

    [Fact]
    public void PresenceWithoutStableEvidence_IsNotAReturn()
    {
        // Removing an away device leaves only a device that is present on the benefit of the doubt.
        var watch = Guid.NewGuid();
        _engine.Configure(new Settings { DelayToLock = 10_000, SignalTimeout = 60_000, UnlockDeviceLogic = UnlockDeviceLogic.AllClose, LockDeviceLogic = LockDeviceLogic.AnyAway });
        _monitor.SetMonitoredDevices([Phone, watch]);
        Samples(-90, 0, 10);
        Assert.Equal(1, _workstation.LockCount);

        _monitor.SetMonitoredDevices([watch]);

        Assert.True(_monitor.Presence);
        Assert.Empty(_returns);
    }

    // ----- Lifetime -----

    [Fact]
    public void Tick_FiresMonitorDeadlines()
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
        var updates = new List<(bool ShouldLock, int LocksSoFar)>();
        using var listening = _engine.Listen(u => updates.Add((u.ShouldLock, _workstation.LockCount)), _ => { });

        Samples(-55, 0, 3);
        Samples(-90, 4, 20);

        Assert.Contains((false, 0), updates); // close
        Assert.Contains((true, 1), updates);  // away: the engine had already locked
    }

    [Fact]
    public void ALock_ReachesTheNextStep_BeforeTheUpdateThatCausedIt()
    {
        var steps = new List<string>();
        using var listening = _engine.Listen(u => steps.Add(u.ShouldLock ? "away" : "close"), _ => steps.Add("locked"));

        Samples(-90, 0, 10);

        var locked = steps.IndexOf("locked");
        Assert.True(locked >= 0, string.Join(", ", steps));
        Assert.Equal("away", steps[locked + 1]);
    }

    [Fact]
    public void ALock_ReachesTheNextStep_WithItsDetails()
    {
        var locks = new List<AutomaticLock>();
        using var listening = _engine.Listen(_ => { }, locks.Add);

        Samples(-90, 0, 10);

        Assert.Equal(Assert.Single(_locks), Assert.Single(locks));
    }

    [Fact]
    public void ALock_ReachesTheReactions_AfterTheDecisionPath()
    {
        var steps = new List<string>();
        _reactions.Setup(r => r.AutomaticallyLocked(It.IsAny<AutomaticLock>())).Callback(() => steps.Add("reactions"));
        using var listening = _engine.Listen(_ => { }, _ => steps.Add("unlocker"));

        Samples(-90, 0, 10);

        Assert.Equal(["unlocker", "reactions"], steps);
    }

    [Fact]
    public void WithoutReactions_LockingStillWorks()
    {
        var settings = new Settings { DelayToLock = 10_000 };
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

    [Fact]
    public void Configure_RejectsInvalidSettings()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _engine.Configure(new Settings { DelayToLock = -1 }));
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
            new AutomaticLock(ProximityLockReason.None, LockOutcome.SessionLocked, Device: null, Rssi: null));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new AutomaticLock(ProximityLockReason.Away, LockOutcome.None, Device: null, Rssi: null));
        Assert.Equal(ProximityLockReason.None, default);
    }
}
