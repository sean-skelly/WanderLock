namespace BLEUnlock.Test.Proximity;

/// <summary>
/// When to unlock (U1, U3, U4, C8, C9, O11), ported from the macOS AppDelegate (<c>updatePresence</c>,
/// <c>tryUnlockScreen</c>, <c>onDisplayWake</c>, <c>onUnlock</c>, <c>lockNow</c>), with PLAN §6 decision 10 for
/// locks the app didn't make. The sign-in plug-in is faked: these tests only decide when it is asked.
/// </summary>
public class ProximityUnlockerTests
{
    private static readonly Guid Phone = Guid.Parse("00000000-0000-0000-0000-000000000001");

    private TimeSpan _now = TimeSpan.FromSeconds(1000);
    private readonly Settings _settings = new() { DelayToLock = 10_000, SignalTimeout = 60_000 };
    private readonly FakeWorkstation _workstation = new();
    private readonly FakeSession _session = new();
    private readonly FakeDisplay _display = new();
    private readonly Mock<IUnlockRequester> _requester = new();
    private readonly List<string> _sentPasswords = [];
    private readonly Queue<UnlockRequestResult> _replies = new(); // then Sent
    private readonly Mock<IUnlockSupport> _support = new();
    private readonly Mock<IPasswordStore> _passwords = new();
    private readonly ProximityMonitor _monitor;
    private readonly ProximityAutomationEngine _engine;
    private readonly ManualLock _manualLock;
    private readonly ProximityUnlocker _unlocker;
    private readonly Mock<IAutomationReaction> _reactions = new();
    private readonly List<UnlockRequest> _requested = [];
    private readonly List<UnlockRequest> _unlocked = [];
    private int _intruded, _passwordMissing, _passwordRejected;

    public ProximityUnlockerTests()
    {
        _requester.Setup(r => r.RequestUnlock(It.IsAny<string>())).Callback((string password) => _sentPasswords.Add(password))
            .Returns(() => _replies.Count > 0 ? _replies.Dequeue() : UnlockRequestResult.Sent);
        _support.SetupGet(s => s.IsInstalled).Returns(true);
        _passwords.Setup(p => p.Read()).Returns("pw");
        _passwords.SetupGet(p => p.HasPassword).Returns(true);
        _reactions.Setup(r => r.UnlockRequested(It.IsAny<UnlockRequest>())).Callback((UnlockRequest request) => _requested.Add(request));
        _reactions.Setup(r => r.Unlocked(It.IsAny<UnlockRequest>())).Callback((UnlockRequest request) => _unlocked.Add(request));
        _reactions.Setup(r => r.Intruded()).Callback(() => _intruded++);
        _reactions.Setup(r => r.PasswordMissing()).Callback(() => _passwordMissing++);
        _reactions.Setup(r => r.PasswordRejected()).Callback(() => _passwordRejected++);
        _monitor = new ProximityMonitor(() => _now, _settings);
        _engine = new ProximityAutomationEngine(_monitor, Mock.Of<IIdleTimeSource>(i => i.GetIdleTime() == TimeSpan.FromHours(1)),
            _workstation, _settings, AutomationReactions.None);
        _manualLock = new ManualLock(_workstation, () => _settings);
        _unlocker = new ProximityUnlocker(_monitor, _engine, _manualLock, _workstation, _session, _display, _requester.Object,
            _support.Object, _passwords.Object, () => _now, () => _settings, _reactions.Object);
        _monitor.SetMonitoredDevices([Phone]);
    }

    private sealed class FakeWorkstation : IWorkstation
    {
        public FakeSession? Session;
        public int WakeCount;
        public bool IsSimulated { get; set; }
        public bool IsLocked { get; set; }
        public bool Lock()
        {
            if (IsSimulated)
                return true;
            IsLocked = true;
            Session?.RaiseLocked();
            return true;
        }
        public bool StartScreensaver() => true; // Windows may lock the session with it, later: WindowsLockAt
        public void TurnOffDisplay() { }
        public void WakeDisplay() => WakeCount++;
    }

    private sealed class FakeSession : ISessionEvents
    {
        private readonly SingleListener<(Action Locked, Action Unlocked)> _listener = new();
        public IDisposable Listen(Action locked, Action unlocked) => _listener.Listen((locked, unlocked));
        public void RaiseLocked() => _listener.Current.Locked?.Invoke();
        public void RaiseUnlocked() => _listener.Current.Unlocked?.Invoke();
    }

    private sealed class FakeDisplay : IDisplayEvents
    {
        private readonly SingleListener<Action> _listener = new();
        public bool IsDisplayOn { get; private set; } = true;
        public IDisposable Listen(Action displayOn) => _listener.Listen(displayOn);
        public void TurnOff() => IsDisplayOn = false;
        public void TurnOn() { IsDisplayOn = true; _listener.Current?.Invoke(); }
    }

    private void At(double seconds) => _now = TimeSpan.FromSeconds(1000 + seconds);

    private void Samples(int rssi, int from, int to)
    {
        for (var t = from; t <= to; t++)
        {
            At(t);
            _monitor.OnSample(Phone, rssi);
            _engine.Tick();
            _unlocker.Tick();
        }
    }

    private void TicksUntil(int from, int to)
    {
        for (var t = from; t <= to; t++)
        {
            At(t);
            _unlocker.Tick();
        }
    }

    private void LockByAutomation()
    {
        _workstation.Session = _session;
        Samples(-90, 0, 10);
        Assert.True(_workstation.IsLocked);
    }

    private void UserUnlocks()
    {
        _workstation.IsLocked = false;
        _session.RaiseUnlocked();
    }

    // ----- After an automatic lock -----

    [Fact]
    public void AutomaticLock_ThenReturn_AsksThePlugInWithThePassword()
    {
        LockByAutomation();

        Samples(-55, 11, 15);

        Assert.Equal(["pw"], _sentPasswords);
        var request = Assert.Single(_requested);
        Assert.Equal(Phone, request.Device);
        Assert.False(request.IsSimulated);
    }

    [Fact]
    public void ALockWithAStrategyThisVersionDoesNotKnow_IsUndoneLikeAnyOtherLock()
    {
        // A hand-edited settings file: the engine locks with it, so the unlocker must treat it as the app's lock.
        // The dry run shows it: there Windows reports no session lock, only the engine does.
        _settings.UnlockStrategy = (UnlockStrategy)99;
        _engine.Configure(_settings);
        _workstation.IsSimulated = true;
        Samples(-90, 0, 10); // "would lock"

        Samples(-55, 11, 30);

        Assert.True(Assert.Single(_requested).IsSimulated);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // dry run: no "would unlock" either
    public void TurningOnlyTheDisplayOff_IsNotUndoneByAnUnlock(bool dryRun)
    {
        // The session was never locked: the engine wakes the display on return, and the plug-in has nothing to do.
        _settings.UnlockStrategy = UnlockStrategy.BlankScreen;
        _engine.Configure(_settings);
        _workstation.IsSimulated = dryRun;
        _workstation.Session = _session;
        Samples(-90, 0, 10);
        Assert.False(_workstation.IsLocked);

        Samples(-55, 11, 30);

        Assert.Empty(_sentPasswords);
        Assert.Empty(_requested);
    }

    [Fact]
    public void NoUnlock_WhileTheDeviceIsAway()
    {
        LockByAutomation();

        Samples(-90, 11, 40);

        Assert.Empty(_sentPasswords);
    }

    [Fact]
    public void Unlocked_IsRaised_WhenTheSessionUnlocksSoonAfterTheRequest()
    {
        LockByAutomation();
        Samples(-55, 11, 15);

        At(17);
        UserUnlocks();

        Assert.Equal(Phone, Assert.Single(_unlocked).Device);
        Assert.Equal(0, _intruded);
    }

    [Fact]
    public void Retries_WhileStillLocked_ThenGivesUp()
    {
        // The plug-in may not be ready yet right after the lock screen appears (macOS: retries after wake).
        LockByAutomation();
        Samples(-55, 11, 15);

        Samples(-55, 16, 40);

        Assert.Equal(ProximityUnlocker.MaxAttempts, _sentPasswords.Count);
    }

    [Fact]
    public void NoPassword_WarnsOncePerLock_AndAsksNothing()
    {
        _passwords.Setup(p => p.Read()).Returns((string?)null);
        LockByAutomation();

        Samples(-55, 11, 30);

        Assert.Empty(_sentPasswords);
        Assert.Equal(1, _passwordMissing);
    }

    [Fact]
    public void WithoutThePlugIn_NothingIsAsked_AndNoWarning()
    {
        _support.SetupGet(s => s.IsInstalled).Returns(false);
        LockByAutomation();

        Samples(-55, 11, 20);

        Assert.Empty(_sentPasswords);
        Assert.Empty(_requested);
        Assert.Equal(0, _passwordMissing);
    }

    [Fact]
    public void UnlockingDisabled_AsksNothing()
    {
        _settings.UnlockEnabled = false;
        LockByAutomation();

        Samples(-55, 11, 20);

        Assert.Empty(_sentPasswords);
    }

    [Fact]
    public void NotLocked_AsksNothing()
    {
        Samples(-55, 0, 20);

        Assert.Empty(_sentPasswords);
    }

    // ----- Display -----

    [Fact]
    public void DisplayOff_WithoutWakeOnProximity_StaysLocked()
    {
        LockByAutomation();
        _display.TurnOff();

        Samples(-55, 11, 20);

        Assert.Equal(0, _workstation.WakeCount);
        Assert.Empty(_sentPasswords);
    }

    [Fact]
    public void WakeOnProximity_WakesTheDisplay_ThenUnlocksOnceItIsOn()
    {
        _settings.WakeOnProximity = true;
        LockByAutomation();
        _display.TurnOff();

        Samples(-55, 11, 15);
        Assert.Equal(1, _workstation.WakeCount);
        Assert.Empty(_sentPasswords);

        At(16);
        _display.TurnOn();
        TicksUntil(16, 17);

        Assert.Equal(["pw"], _sentPasswords);
    }

    [Fact]
    public void WakeRequests_AreSpacedOut()
    {
        _settings.WakeOnProximity = true;
        LockByAutomation();
        _display.TurnOff();

        Samples(-55, 11, 11 + (int)ProximityUnlocker.MinimumWakeInterval.TotalSeconds - 1);
        Assert.Equal(1, _workstation.WakeCount);

        Samples(-55, 11 + (int)ProximityUnlocker.MinimumWakeInterval.TotalSeconds, 40);
        Assert.Equal(2, _workstation.WakeCount);
    }

    [Fact]
    public void WakeWithoutUnlocking_WakesButNeverAsks()
    {
        _settings.WakeOnProximity = true;
        _settings.WakeWithoutUnlocking = true;
        LockByAutomation();
        _display.TurnOff();

        Samples(-55, 11, 15);
        _display.TurnOn();
        Samples(-55, 16, 30);

        Assert.Equal(1, _workstation.WakeCount);
        Assert.Empty(_sentPasswords);
    }

    // ----- Lock Screen Now (macOS manualLock) -----

    [Fact]
    public void LockScreenNow_StaysLocked_WhileTheDeviceStaysClose()
    {
        _workstation.Session = _session;
        Samples(-55, 0, 5);
        _manualLock.LockNow();

        Samples(-55, 6, 120);

        Assert.Empty(_sentPasswords);
    }

    [Fact]
    public void LockScreenNow_UnlocksAfterTheDeviceWentAwayAndCameBack()
    {
        _workstation.Session = _session;
        Samples(-55, 0, 5);
        _manualLock.LockNow();

        Samples(-90, 6, 20);
        Samples(-55, 21, 26);

        Assert.Equal(["pw"], _sentPasswords);
    }

    [Fact]
    public void WakeOnProximity_DoesNotWake_ForLockScreenNow_WhileTheDeviceStaysClose()
    {
        // Waking is only useful when an unlock may follow; otherwise it just keeps the screen on.
        _settings.WakeOnProximity = true;
        _workstation.Session = _session;
        Samples(-55, 0, 5);
        _manualLock.LockNow();
        _display.TurnOff();

        Samples(-55, 6, 60);

        Assert.Equal(0, _workstation.WakeCount);
    }

    // ----- Locks the app didn't make (Win+L, idle lock): PLAN §6 decisions 10 and 15 -----

    private void WindowsLock()
    {
        Samples(-55, 0, 5);
        _workstation.IsLocked = true;
        _session.RaiseLocked();
    }

    [Fact]
    public void WindowsLock_ByDefault_StaysLocked_WhileTheDeviceStaysClose()
    {
        // A phone left on the desk must not undo Win+L or Windows' idle lock.
        Assert.Equal(OtherLockUnlock.AwayAndBack, new Settings().OtherLockUnlock);
        _settings.WakeOnProximity = true;
        WindowsLock();
        _display.TurnOff();
        Samples(-55, 6, 60);
        _display.TurnOn();

        Samples(-55, 61, 120);

        Assert.Empty(_sentPasswords);
        Assert.Equal(0, _workstation.WakeCount);
    }

    [Fact]
    public void WindowsLock_WhenScreenWoken_UnlocksOnceSomeoneWakesTheScreen()
    {
        _settings.OtherLockUnlock = OtherLockUnlock.ScreenWake;
        WindowsLock();
        Samples(-55, 6, 9);
        _display.TurnOff();
        Samples(-55, 10, 60);
        Assert.Empty(_sentPasswords);

        At(61);
        _display.TurnOn(); // someone touched the keyboard or mouse
        TicksUntil(61, 62);

        Assert.Equal(["pw"], _sentPasswords);
    }

    [Fact]
    public void WindowsLock_WhenScreenWoken_TheAppsOwnWakeDoesNotCount()
    {
        _settings.OtherLockUnlock = OtherLockUnlock.ScreenWake;
        _settings.WakeOnProximity = true;
        WindowsLock();
        _display.TurnOff();

        Samples(-55, 6, 60);

        Assert.Equal(0, _workstation.WakeCount);
        Assert.Empty(_sentPasswords);
    }

    [Fact]
    public void WindowsLock_WhenScreenWoken_AScreenStillOnDoesNotCount()
    {
        _settings.OtherLockUnlock = OtherLockUnlock.ScreenWake;
        WindowsLock();

        Samples(-55, 6, 120);

        Assert.Empty(_sentPasswords);
    }

    [Fact]
    public void WindowsLock_AfterDelay_UnlocksOnlyAfterTheGraceDelay_WhenTheDeviceStaysClose()
    {
        _settings.OtherLockUnlock = OtherLockUnlock.AfterDelay;
        WindowsLock();
        var grace = (int)ProximityUnlocker.OtherLockGrace.TotalSeconds;

        Samples(-55, 6, 5 + grace - 1);
        Assert.Empty(_sentPasswords);

        Samples(-55, 5 + grace, 5 + grace + 1);
        Assert.Equal(["pw"], _sentPasswords);
    }

    [Theory]
    [InlineData(OtherLockUnlock.AwayAndBack)]
    [InlineData(OtherLockUnlock.ScreenWake)]
    [InlineData(OtherLockUnlock.AfterDelay)]
    public void WindowsLock_ThenAwayAndBack_UnlocksOnReturn(OtherLockUnlock choice)
    {
        _settings.OtherLockUnlock = choice;
        Samples(-55, 0, 5);
        _workstation.IsLocked = true;
        _session.RaiseLocked();

        Samples(-90, 6, 24);
        Samples(-55, 25, 29);

        Assert.Equal(["pw"], _sentPasswords);
    }

    // ----- Sleep and Bluetooth off (the monitor is suspended) -----

    private static readonly Guid Watch = Guid.Parse("00000000-0000-0000-0000-000000000002");

    /// <summary>Phone and watch with "any away": after a suspend, one is seen before the other.</summary>
    private void MonitorPhoneAndWatch_AnyAway()
    {
        _settings.LockDeviceLogic = LockDeviceLogic.AnyAway;
        _engine.Configure(_settings);
        _monitor.SetMonitoredDevices([Phone, Watch]);
    }

    private void BothSamples(int phoneRssi, int watchRssi, int from, int to)
    {
        for (var t = from; t <= to; t++)
        {
            At(t);
            _monitor.OnSample(Phone, phoneRssi);
            _monitor.OnSample(Watch, watchRssi);
            _engine.Tick();
            _unlocker.Tick();
        }
    }

    private void SleepAndWake(int asleepFor)
    {
        _engine.Suspend();
        At(asleepFor);
        _engine.Resume();
    }

    [Fact]
    public void WindowsLock_ThenSleep_IsNotUndone_WhenTheDevicesNeverLeft()
    {
        // Win+L, lid closed, lid opened: waking is not the device going away and coming back.
        MonitorPhoneAndWatch_AnyAway();
        BothSamples(-55, -55, 0, 5);
        _workstation.IsLocked = true;
        _session.RaiseLocked();

        SleepAndWake(1800);
        BothSamples(-55, -55, 1801, 1900);

        Assert.Empty(_sentPasswords);
    }

    [Fact]
    public void LockScreenNow_ThenSleep_IsNotUndone_WhenTheDevicesNeverLeft()
    {
        MonitorPhoneAndWatch_AnyAway();
        _workstation.Session = _session;
        BothSamples(-55, -55, 0, 5);
        _manualLock.LockNow();

        SleepAndWake(1800);
        BothSamples(-55, -55, 1801, 1900);

        Assert.Empty(_sentPasswords);
    }

    [Fact]
    public void WindowsLock_ThenSleep_IsUndone_WhenTheDevicesLeaveAndComeBackAfterWaking()
    {
        MonitorPhoneAndWatch_AnyAway();
        BothSamples(-55, -55, 0, 5);
        _workstation.IsLocked = true;
        _session.RaiseLocked();
        SleepAndWake(1800);
        BothSamples(-55, -55, 1801, 1810);

        BothSamples(-90, -90, 1811, 1830);
        BothSamples(-55, -55, 1831, 1836);

        Assert.Equal(["pw"], _sentPasswords);
    }

    // ----- Any away with any close: while one device is away and another close, the lock rule wins (macOS updatePresence) -----

    [Fact]
    public void AnyAway_AnAutomaticLock_HoldsWhileADeviceIsAway_AndIsUndoneWhenItIsBack()
    {
        MonitorPhoneAndWatch_AnyAway();
        _workstation.Session = _session;
        BothSamples(-55, -55, 0, 5);

        BothSamples(-90, -55, 6, 40); // the phone leaves; the watch stays at the desk
        Assert.True(_workstation.IsLocked);
        Assert.Empty(_sentPasswords);

        BothSamples(-55, -55, 41, 46);
        Assert.Equal(["pw"], _sentPasswords);
    }

    [Fact]
    public void AnyAway_WindowsLock_IsNotUndone_UntilTheDeviceThatLeftIsBack()
    {
        MonitorPhoneAndWatch_AnyAway();
        BothSamples(-55, -55, 0, 5);
        _workstation.IsLocked = true;
        _session.RaiseLocked();

        BothSamples(-90, -55, 6, 40);
        Assert.Empty(_sentPasswords);

        BothSamples(-55, -55, 41, 46);
        Assert.Equal(["pw"], _sentPasswords);
    }

    [Fact]
    public void AnyAway_WakeOnProximity_DoesNotWake_WhileADeviceIsAway()
    {
        _settings.WakeOnProximity = true;
        MonitorPhoneAndWatch_AnyAway();
        _workstation.Session = _session;
        BothSamples(-55, -55, 0, 5);
        _display.TurnOff();

        BothSamples(-90, -55, 6, 40);
        Assert.Equal(0, _workstation.WakeCount);

        BothSamples(-55, -55, 41, 46);
        Assert.Equal(1, _workstation.WakeCount);
    }

    // ----- A request that doesn't reach the plug-in -----

    [Fact]
    public void ARequestThatWasNotSent_IsNotReported_AndDoesNotExplainAnUnlock()
    {
        for (var i = 0; i < ProximityUnlocker.MaxAttempts; i++)
            _replies.Enqueue(UnlockRequestResult.NotSent);
        LockByAutomation();
        Samples(-55, 11, 15);
        Assert.Single(_sentPasswords);

        At(17);
        UserUnlocks(); // by hand: the plug-in never got the password

        Assert.Empty(_requested);
        Assert.Empty(_unlocked);
        Assert.Equal(1, _intruded);
    }

    [Fact]
    public void ARequestThatWasNotSent_IsTriedAgain_AndReportedOnceItIs()
    {
        _replies.Enqueue(UnlockRequestResult.NotSent); // the plug-in isn't ready yet
        _replies.Enqueue(UnlockRequestResult.Sent);
        LockByAutomation();

        Samples(-55, 11, 19);

        Assert.Equal(2, _sentPasswords.Count);
        Assert.Single(_requested);
        UserUnlocks();
        Assert.Single(_unlocked);
        Assert.Equal(0, _intruded);
    }

    [Fact]
    public void ARetryThatWasNotSent_KeepsTheRequestBeforeIt()
    {
        _replies.Enqueue(UnlockRequestResult.Sent); // the plug-in is signing in…
        _replies.Enqueue(UnlockRequestResult.NotSent); // …and has closed its pipe by the retry
        LockByAutomation();
        Samples(-55, 11, 19);
        Assert.Equal(2, _sentPasswords.Count);

        UserUnlocks();

        Assert.Single(_requested);
        Assert.Single(_unlocked);
        Assert.Equal(0, _intruded);
    }

    // ----- A stored password that doesn't work -----

    [Fact]
    public void ARejectedPassword_StopsAsking_AndSaysSoOnce()
    {
        // The plug-in signed in and failed after the first request; it refuses the next one.
        _replies.Enqueue(UnlockRequestResult.Sent);
        _replies.Enqueue(UnlockRequestResult.PasswordRejected);
        LockByAutomation();

        Samples(-55, 11, 60);

        Assert.Equal(2, _sentPasswords.Count);
        Assert.Equal(1, _passwordRejected);
    }

    [Fact]
    public void ARejectedPassword_AsksAgain_AfterTheNextLock()
    {
        _replies.Enqueue(UnlockRequestResult.PasswordRejected);
        LockByAutomation();
        Samples(-55, 11, 30);
        Assert.Single(_sentPasswords);

        At(31);
        UserUnlocks(); // signed in by hand, perhaps after Set Password…
        Samples(-90, 32, 50);
        Assert.True(_workstation.IsLocked);
        Samples(-55, 51, 60);

        Assert.True(_sentPasswords.Count >= 2, "asks again after the next lock");
        Assert.Equal(1, _passwordRejected);
    }

    // ----- Unlocked by hand (macOS "intruded") -----

    [Fact]
    public void UnlockByHand_WithoutARequest_IsIntruded()
    {
        LockByAutomation();

        At(12);
        UserUnlocks();

        Assert.Equal(1, _intruded);
        Assert.Empty(_unlocked);
    }

    [Fact]
    public void UnlockByHand_LongAfterARequest_IsIntruded()
    {
        LockByAutomation();
        Samples(-55, 11, 15);

        At(15 + ProximityUnlocker.UnlockAttribution.TotalSeconds + 1);
        UserUnlocks();

        Assert.Equal(1, _intruded);
    }

    [Fact]
    public void UnlockByHand_IsNotIntruded_WhenUnlockingIsDisabled()
    {
        _settings.UnlockEnabled = false;
        LockByAutomation();

        UserUnlocks();

        Assert.Equal(0, _intruded);
    }

    // ----- What the reactions hear (status line, notifications, media, script, update checks) -----

    [Fact]
    public void ASessionUnlock_IsReported_AfterWhatTheUnlockerMadeOfIt()
    {
        var steps = new List<string>();
        _reactions.Setup(r => r.Intruded()).Callback(() => steps.Add("intruded"));
        _reactions.Setup(r => r.SessionUnlocked()).Callback(() => steps.Add("session unlocked"));
        LockByAutomation();

        UserUnlocks();

        Assert.Equal(["intruded", "session unlocked"], steps);
    }

    [Fact]
    public void ASessionUnlock_IsReported_EvenWithUnlockingOff()
    {
        _settings.UnlockEnabled = false;
        LockByAutomation();

        UserUnlocks();

        _reactions.Verify(r => r.SessionUnlocked(), Times.Once);
    }

    [Fact]
    public void LockScreenNow_IsReported()
    {
        _workstation.Session = _session;

        _manualLock.LockNow();

        _reactions.Verify(r => r.ManuallyLocked(LockOutcome.SessionLocked), Times.Once);
    }

    // ----- Each lock starts afresh -----

    /// <summary>A Win+L or idle lock at a given second, with the device close before and after.</summary>
    private void WindowsLockAt(int second)
    {
        At(second);
        _workstation.IsLocked = true;
        _session.RaiseLocked();
    }

    [Fact]
    public void ANewLock_GetsItsOwnAttempts()
    {
        _settings.OtherLockUnlock = OtherLockUnlock.AfterDelay;
        WindowsLock();
        Samples(-55, 6, 80);
        Assert.Equal(ProximityUnlocker.MaxAttempts, _sentPasswords.Count);
        UserUnlocks();

        WindowsLockAt(81);
        Samples(-55, 82, 160);

        Assert.Equal(2 * ProximityUnlocker.MaxAttempts, _sentPasswords.Count);
    }

    [Fact]
    public void ANewLock_WarnsAboutAMissingPasswordAgain()
    {
        _settings.OtherLockUnlock = OtherLockUnlock.AfterDelay;
        _passwords.Setup(p => p.Read()).Returns((string?)null);
        WindowsLock();
        Samples(-55, 6, 80);
        Assert.Equal(1, _passwordMissing);
        UserUnlocks();

        WindowsLockAt(81);
        Samples(-55, 82, 160);

        Assert.Equal(2, _passwordMissing);
    }

    [Fact]
    public void ANewLock_DoesNotInheritThatTheDeviceWentAway()
    {
        WindowsLock();
        Samples(-90, 6, 24);
        Samples(-55, 25, 29);
        Assert.Equal(["pw"], _sentPasswords); // away and back undid the first lock
        UserUnlocks();

        WindowsLockAt(30);
        Samples(-55, 31, 120);

        Assert.Equal(["pw"], _sentPasswords);
    }

    [Fact]
    public void ANewLock_DoesNotInheritThatSomeoneWokeTheScreen()
    {
        _settings.OtherLockUnlock = OtherLockUnlock.ScreenWake;
        WindowsLock();
        _display.TurnOff();
        Samples(-55, 6, 9);
        _display.TurnOn();
        TicksUntil(10, 10);
        Assert.Equal(["pw"], _sentPasswords);
        UserUnlocks();

        WindowsLockAt(11);
        Samples(-55, 12, 120);

        Assert.Equal(["pw"], _sentPasswords);
    }

    [Fact]
    public void ANewLock_StartsItsOwnGraceDelay()
    {
        _settings.OtherLockUnlock = OtherLockUnlock.AfterDelay;
        WindowsLock();
        Samples(-55, 6, 10);
        UserUnlocks();
        var grace = (int)ProximityUnlocker.OtherLockGrace.TotalSeconds;

        WindowsLockAt(20);
        Samples(-55, 21, 20 + grace - 1);
        Assert.Empty(_sentPasswords);

        Samples(-55, 20 + grace, 20 + grace);
        Assert.Equal(["pw"], _sentPasswords);
    }

    [Fact]
    public void ARequestDuringTheLastLock_DoesNotExplainTheNextUnlock()
    {
        LockByAutomation();
        Samples(-55, 11, 15);
        UserUnlocks();
        Assert.Single(_unlocked);

        // Locked and unlocked again by hand, within the time a request counts for.
        WindowsLockAt(16);
        At(17);
        UserUnlocks();

        Assert.Single(_unlocked);
        Assert.Equal(1, _intruded);
    }

    // ----- The screensaver instead of a lock: Windows locks the session with it later, or not at all -----

    private void ScreensaverByAutomation()
    {
        _settings.UseScreensaverToLock = true;
        _engine.Configure(_settings);
        Samples(-90, 0, 10);
        Assert.False(_workstation.IsLocked);
    }

    [Theory]
    [InlineData(11)]
    [InlineData(300)] // Windows' own grace period, or a slow PC: still the app's screensaver
    public void ASessionLockedByTheAppsScreensaver_IsUndoneOnReturn_HoweverLateWindowsLocks(int lockedAt)
    {
        ScreensaverByAutomation();
        Samples(-90, 11, lockedAt);
        WindowsLockAt(lockedAt);

        Samples(-55, lockedAt + 1, lockedAt + 5);

        Assert.Equal(["pw"], _sentPasswords);
    }

    [Fact]
    public void AScreensaverThatLockedNothing_DoesNotExplainALaterLock()
    {
        ScreensaverByAutomation();
        Samples(-55, 11, 40); // back at the PC, which never locked

        WindowsLockAt(41); // Win+L, with the phone on the desk
        Samples(-55, 42, 120);

        Assert.Empty(_sentPasswords);
    }

    [Fact]
    public void DryRun_AScreensaver_IsUndoneOnReturn_LikeALock()
    {
        _workstation.IsSimulated = true;
        ScreensaverByAutomation();

        Samples(-55, 11, 15);

        Assert.True(Assert.Single(_requested).IsSimulated);
    }

    [Fact]
    public void ASessionLock_IsReported_WithWhoseItIs()
    {
        var kinds = new List<LockKind>();
        _reactions.Setup(r => r.SessionLocked(It.IsAny<LockKind>())).Callback((LockKind kind) => kinds.Add(kind));
        ScreensaverByAutomation();
        WindowsLockAt(11);
        UserUnlocks();

        WindowsLockAt(12);

        Assert.Equal([LockKind.Automatic, LockKind.Other], kinds);
    }

    // ----- Whose lock it is -----

    [Fact]
    public void LockScreenNow_IsRecognised_WhenWindowsReportsTheLockFirst()
    {
        _settings.OtherLockUnlock = OtherLockUnlock.AfterDelay; // would undo a Win+L lock, but not this one
        Samples(-55, 0, 5);
        _workstation.IsLocked = true;
        _session.RaiseLocked();
        _manualLock.LockNow();

        Samples(-55, 6, 120);

        Assert.Empty(_sentPasswords);
    }

    [Fact]
    public void ALockLongAfterLockScreenNow_IsNotTakenForIt()
    {
        _settings.OtherLockUnlock = OtherLockUnlock.AfterDelay;
        Samples(-55, 0, 5);
        _manualLock.LockNow(); // Windows reports no lock this time
        _workstation.IsLocked = false;
        Samples(-55, 6, 20);

        WindowsLockAt(21);
        Samples(-55, 22, 60);

        Assert.NotEmpty(_sentPasswords);
    }

    [Fact]
    public void ASessionLockedBeforeTheAppStarted_IsTreatedLikeWinL()
    {
        _settings.OtherLockUnlock = OtherLockUnlock.AfterDelay;
        _workstation.IsLocked = true; // no report: it happened before
        var grace = (int)ProximityUnlocker.OtherLockGrace.TotalSeconds;

        Samples(-55, 0, grace - 1);
        Assert.Empty(_sentPasswords);

        Samples(-55, grace, grace + 1);
        Assert.Equal(["pw"], _sentPasswords);
    }

    // ----- Devices followed by name: they lock, but unlock only if the user allows it (PLAN §6 decision 16) -----

    private static readonly FollowedDevice FollowedPhone = new("MyPhone", 0x004C);

    private void MonitorFollowedPhone(params Guid[] others)
    {
        _settings.Follow(FollowedPhone.Name, FollowedPhone.CompanyId);
        _monitor.SetMonitoredDevices([FollowedPhone.Id, .. others]);
        _workstation.Session = _session;
    }

    private void SamplesOf((Guid Device, int Rssi)[] samples, int from, int to)
    {
        for (var t = from; t <= to; t++)
        {
            At(t);
            foreach (var (device, rssi) in samples)
                _monitor.OnSample(device, rssi);
            _engine.Tick();
            _unlocker.Tick();
        }
    }

    [Fact]
    public void ADeviceFollowedByName_ByDefault_LocksThePC_ButDoesNotUnlockIt()
    {
        MonitorFollowedPhone();
        SamplesOf([(FollowedPhone.Id, -90)], 0, 10);
        Assert.True(_workstation.IsLocked);

        SamplesOf([(FollowedPhone.Id, -55)], 25, 40);

        Assert.Empty(_sentPasswords);
        Assert.Empty(_requested);
    }

    [Fact]
    public void ADeviceFollowedByName_UnlocksOnceTheUserAllowsIt()
    {
        _settings.UnlockWithDevicesFollowedByName = true;
        MonitorFollowedPhone();
        SamplesOf([(FollowedPhone.Id, -90)], 0, 10);

        SamplesOf([(FollowedPhone.Id, -55)], 25, 29);

        Assert.Equal(["pw"], _sentPasswords);
        Assert.Equal(FollowedPhone.Id, Assert.Single(_requested).Device);
    }

    [Fact]
    public void AllowingDevicesFollowedByName_TakesEffectWhileLocked()
    {
        MonitorFollowedPhone();
        SamplesOf([(FollowedPhone.Id, -90)], 0, 10);
        SamplesOf([(FollowedPhone.Id, -55)], 25, 30);
        Assert.Empty(_requested);

        _settings.UnlockWithDevicesFollowedByName = true;
        SamplesOf([(FollowedPhone.Id, -55)], 31, 32);

        Assert.Equal(FollowedPhone.Id, Assert.Single(_requested).Device);
    }

    [Fact]
    public void ADeviceFollowedByName_DoesNotStandInForOneThatMayUnlock_NorIsItNamed()
    {
        MonitorFollowedPhone(Watch); // any close unlocks, all away locks
        SamplesOf([(FollowedPhone.Id, -90), (Watch, -90)], 0, 10);
        Assert.True(_workstation.IsLocked);

        SamplesOf([(FollowedPhone.Id, -55), (Watch, -90)], 25, 40); // only the phone is back
        Assert.Empty(_requested);

        SamplesOf([(FollowedPhone.Id, -50), (Watch, -58)], 41, 48); // then the watch, weaker than the phone

        Assert.NotEmpty(_requested);
        Assert.All(_requested, request => Assert.Equal((Watch, -58), (request.Device!.Value, request.Rssi!.Value)));
    }

    [Fact]
    public void WithAllClose_ADeviceFollowedByName_NeedNotBeClose_ForTheOthersToUnlock()
    {
        _settings.UnlockDeviceLogic = UnlockDeviceLogic.AllClose;
        _monitor.Configure(_settings);
        MonitorFollowedPhone(Watch);
        SamplesOf([(FollowedPhone.Id, -90), (Watch, -90)], 0, 10);
        Assert.True(_workstation.IsLocked);

        SamplesOf([(FollowedPhone.Id, -90), (Watch, -55)], 25, 35); // the phone stays away

        Assert.NotEmpty(_requested);
        Assert.All(_requested, request => Assert.Equal(Watch, request.Device));
    }

    [Fact]
    public void ADeviceFollowedByName_ThatMayNotUnlock_DoesNotWakeTheDisplay()
    {
        _settings.WakeOnProximity = true;
        MonitorFollowedPhone();
        SamplesOf([(FollowedPhone.Id, -90)], 0, 10);
        _display.TurnOff();

        SamplesOf([(FollowedPhone.Id, -55)], 25, 40);

        Assert.Equal(0, _workstation.WakeCount);
    }

    // ----- Dry run -----

    [Fact]
    public void DryRun_ReportsWhatItWouldDo_Once_WithoutAskingThePlugIn()
    {
        _workstation.IsSimulated = true;
        Samples(-90, 0, 10); // "would lock"

        Samples(-55, 11, 30);

        Assert.Empty(_sentPasswords);
        var request = Assert.Single(_requested);
        Assert.True(request.IsSimulated);
        Assert.Equal(Phone, request.Device);
    }

    [Fact]
    public void Dispose_StopsListening()
    {
        _unlocker.Dispose();

        // Each source's one listener is free again.
        using var engine = _engine.Listen(_ => { }, _ => { });
        using var manualLock = _manualLock.Listen(_ => { });
        using var session = _session.Listen(() => { }, () => { });
    }

    [Fact]
    public void Constructor_RequiresItsDependencies()
    {
        Assert.Throws<ArgumentNullException>(() => new ProximityUnlocker(null!, _engine, _manualLock, _workstation, _session,
            _display, _requester.Object, _support.Object, _passwords.Object, () => _now, () => _settings, _reactions.Object));
        Assert.Throws<ArgumentNullException>(() => new ProximityUnlocker(_monitor, _engine, _manualLock, _workstation, _session,
            _display, null!, _support.Object, _passwords.Object, () => _now, () => _settings, _reactions.Object));
        Assert.Throws<ArgumentNullException>(() => new ProximityUnlocker(_monitor, _engine, _manualLock, _workstation, _session,
            _display, _requester.Object, null!, _passwords.Object, () => _now, () => _settings, _reactions.Object));
        Assert.Throws<ArgumentNullException>(() => new ProximityUnlocker(_monitor, _engine, _manualLock, _workstation, _session,
            _display, _requester.Object, _support.Object, _passwords.Object, () => _now, null!, _reactions.Object));
        Assert.Throws<ArgumentNullException>(() => new ProximityUnlocker(_monitor, _engine, _manualLock, _workstation, _session,
            _display, _requester.Object, _support.Object, _passwords.Object, () => _now, () => _settings, null!));
    }
}
