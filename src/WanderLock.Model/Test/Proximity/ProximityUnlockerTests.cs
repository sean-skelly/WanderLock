namespace WanderLock.Test.Proximity;

/// <summary>
/// When to unlock (U1, U3, U4, C9, O11), ported from the macOS AppDelegate (<c>updatePresence</c>,
/// <c>tryUnlockScreen</c>, <c>onDisplayWake</c>, <c>onUnlock</c>), with DECISIONS.md 15 for
/// locks the app didn't make. The sign-in plug-in is faked: these tests only decide when it is asked.
/// </summary>
public class ProximityUnlockerTests
{
    private static readonly Guid Phone = Guid.Parse("00000000-0000-0000-0000-000000000001");

    private TimeSpan _now = TimeSpan.FromSeconds(1000);
    private readonly Settings _settings = new() { AwayAfter = 10_000, SignalTimeout = 60_000 };
    private readonly FakeWorkstation _workstation = new();
    private readonly FakeSession _session = new();
    private readonly FakeDisplay _display = new();
    private readonly Mock<IUnlockRequester> _requester = new();
    private TimeSpan _idle = TimeSpan.FromHours(1); // since the last keyboard or mouse input
    private int _asked; // requests to the plug-in
    private readonly Queue<UnlockRequestResult> _replies = new(); // then Sent
    private readonly Mock<IUnlockSupport> _support = new();
    private readonly Mock<IPasswordStore> _passwords = new();
    private readonly ProximityMonitor _monitor;
    private readonly ProximityAutomationEngine _engine;
    private readonly ProximityUnlocker _unlocker;
    private readonly Mock<IAutomationReaction> _reactions = new();
    private readonly List<UnlockRequest> _requested = [];
    private readonly List<UnlockRequest> _unlocked = [];
    private readonly List<UnlockObstacle> _heldBack = [];
    private readonly List<bool> _lockedByApp = [];
    private bool? _userHadLeft; // as told with the latest lock
    private int _unlockedManually, _passwordMissing, _passwordRejected;

    public ProximityUnlockerTests()
    {
        _requester.Setup(r => r.RequestUnlock()).Callback(() => _asked++)
            .Returns(() => new UnlockAnswer(_replies.Count > 0 ? _replies.Dequeue() : UnlockRequestResult.Sent));
        _support.SetupGet(s => s.IsInstalled).Returns(true);
        _passwords.SetupGet(p => p.HasPassword).Returns(true);
        _reactions.Setup(r => r.UnlockRequested(It.IsAny<UnlockRequest>())).Callback((UnlockRequest request) => _requested.Add(request));
        _reactions.Setup(r => r.Unlocked(It.IsAny<UnlockRequest>())).Callback((UnlockRequest request) => _unlocked.Add(request));
        _reactions.Setup(r => r.UnlockedManually()).Callback(() => _unlockedManually++);
        _reactions.Setup(r => r.UnlockHeldBack(It.IsAny<UnlockObstacle>())).Callback((UnlockObstacle why) => _heldBack.Add(why));
        _reactions.Setup(r => r.SessionLocked(It.IsAny<bool>(), It.IsAny<bool>()))
            .Callback((bool byApp, bool userHadLeft) => { _lockedByApp.Add(byApp); _userHadLeft = userHadLeft; });
        _reactions.Setup(r => r.PasswordMissing()).Callback(() => _passwordMissing++);
        _reactions.Setup(r => r.PasswordRejected(new UnlockAnswer(UnlockRequestResult.PasswordRejected, ""))).Callback(() => _passwordRejected++);
        _monitor = new ProximityMonitor(() => _now, _settings);
        var idle = new Mock<IIdleTimeSource>();
        idle.Setup(i => i.GetIdleTime()).Returns(() => _idle);
        _engine = new ProximityAutomationEngine(_monitor, idle.Object,
            _workstation, _settings, _reactions.Object);
        _unlocker = new ProximityUnlocker(_monitor, _engine, _workstation, _session, _display, idle.Object, _requester.Object,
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
            Progress = LockProgress.Started;
            Session?.RaiseLocked();
            return true;
        }
        public LockProgress Progress { get; set; }
        public LockProgress CheckLock() => Progress;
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

    [Fact]
    public void TheReturn_IsToldBeforeTheUnlock()
    {
        LockByAutomation();
        _reactions.Invocations.Clear();

        Samples(-55, 11, 14);
        UserUnlocks();

        string[] news = [nameof(IAutomationReaction.UserReturned), nameof(IAutomationReaction.UnlockRequested), nameof(IAutomationReaction.Unlocked)];
        Assert.Equal(news, _reactions.Invocations.Select(i => i.Method.Name).Where(news.Contains));
    }

    // ----- Why it stays locked although a device is close: told once per lock for each reason -----

    [Fact]
    public void ADeviceThatComesBackBetweenTwoSamples_IsNotTakenForAnotherOneThatIsAway()
    {
        LockByAutomation();
        foreach (var t in new[] { 11, 11.1, 11.2, 11.3, 11.4 }) // close, but not yet for long enough
        {
            At(t);
            _monitor.OnSample(Phone, -55);
        }

        At(12);
        _engine.Tick();
        _unlocker.Tick();

        Assert.Empty(_heldBack);
        Assert.Equal(1, _asked);
    }

    [Fact]
    public void WhyItStaysLocked_IsToldAgain_ForTheNextLock()
    {
        _settings.UnlockWhenBack = false;
        LockByAutomation();
        Samples(-55, 11, 30);
        Assert.Equal([UnlockObstacle.TurnedOff], _heldBack);

        UserUnlocks();
        Samples(-90, 31, 45);
        Samples(-55, 46, 60);

        Assert.Equal([UnlockObstacle.TurnedOff, UnlockObstacle.TurnedOff], _heldBack);
    }

    [Fact]
    public void SettingsFromANewerVersion_LockThePc_ButNeverUnlockIt() // SET-7
    {
        _settings.MarkAsFromNewerVersion();
        LockByAutomation();

        Samples(-55, 11, 30);

        Assert.Equal(0, _asked);
        Assert.Equal([UnlockObstacle.NewerSettings], _heldBack);
    }

    [Fact]
    public void ADisplayThatStaysOff_IsAReason_UnlessTheAppWakesIt()
    {
        _settings.WakeDisplayWhenBack = false;
        LockByAutomation();
        _display.TurnOff();

        Samples(-55, 11, 20);
        Assert.Equal([UnlockObstacle.DisplayOff], _heldBack);

        _heldBack.Clear();
        _settings.WakeDisplayWhenBack = true;
        Samples(-55, 21, 30);
        Assert.Empty(_heldBack);
    }

    [Fact]
    public void WakingTheDisplay_IsTold_ButNotEachTryAgain()
    {
        _settings.WakeDisplayWhenBack = true;
        LockByAutomation();
        _display.TurnOff();

        Samples(-55, 11, 60); // it stays off: the app tries again
        Assert.True(_workstation.WakeCount > 1);
        _reactions.Verify(r => r.LockedDisplayWoken(false), Times.Once);

        _display.TurnOn();
        _settings.UnlockWhenBack = false;
        _display.TurnOff();
        Samples(-55, 61, 65);
        _reactions.Verify(r => r.LockedDisplayWoken(false), Times.Exactly(2));
    }

    [Fact]
    public void ADryRun_LeavesNothingLocked_SoNothingIsHeldBack()
    {
        _workstation.IsSimulated = true;
        _settings.UnlockWhenBack = false;
        Samples(-90, 0, 10);

        Samples(-55, 11, 30);

        Assert.Empty(_heldBack);
    }

    [Fact]
    public void WhileNoDeviceIsClose_ThereIsNothingToTell()
    {
        _settings.UnlockWhenBack = false;
        LockByAutomation();

        Samples(-90, 11, 60);

        Assert.Empty(_heldBack);
    }

    // ----- After an automatic lock -----

    [Fact]
    public void AutomaticLock_ThenReturn_AsksThePlugIn()
    {
        LockByAutomation();

        Samples(-55, 11, 15);

        Assert.Equal(1, _asked);
        var request = Assert.Single(_requested);
        Assert.Equal(Phone, request.Device);
        Assert.False(request.IsSimulated);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // dry run: no "would unlock" either
    public void TurningOnlyTheDisplayOff_IsNotUndoneByAnUnlock(bool dryRun)
    {
        // The session was never locked: the engine wakes the display on return, and the plug-in has nothing to do.
        (_settings.LockWhenAway, _settings.TurnOffDisplayWhenAway) = (false, true);
        _engine.Configure(_settings);
        _workstation.IsSimulated = dryRun;
        _workstation.Session = _session;
        Samples(-90, 0, 10);
        Assert.False(_workstation.IsLocked);

        Samples(-55, 11, 30);

        Assert.Equal(0, _asked);
        Assert.Empty(_requested);
    }

    [Fact]
    public void NoUnlock_WhileTheDeviceIsAway()
    {
        LockByAutomation();

        Samples(-90, 11, 40);

        Assert.Equal(0, _asked);
    }

    [Fact]
    public void Unlocked_IsRaised_WhenTheSessionUnlocksSoonAfterTheRequest()
    {
        LockByAutomation();
        Samples(-55, 11, 15);

        At(17);
        UserUnlocks();

        Assert.Equal(Phone, Assert.Single(_unlocked).Device);
        Assert.Equal(0, _unlockedManually);
    }

    [Fact]
    public void Retries_WhileStillLocked_ThenGivesUp()
    {
        // The plug-in may not be ready yet right after the lock screen appears (macOS: retries after wake).
        LockByAutomation();
        Samples(-55, 11, 15);

        Samples(-55, 16, 40);

        Assert.Equal(ProximityUnlocker.MaxAttempts, _asked);
        Assert.Equal([UnlockObstacle.GaveUp], _heldBack);
    }

    [Fact]
    public void AnUnlockThatWorks_IsNotHeldBack()
    {
        Samples(-90, 0, 10);
        _session.RaiseLocked(); // Windows' report, after the app's own lock
        Samples(-55, 11, 15);
        UserUnlocks();
        Samples(-55, 16, 40);

        Assert.Empty(_heldBack);
        Assert.Equal([true], _lockedByApp);
    }

    [Fact]
    public void NoPassword_WarnsOncePerLock_AndAsksNothing()
    {
        _passwords.SetupGet(p => p.HasPassword).Returns(false);
        LockByAutomation();

        Samples(-55, 11, 30);

        Assert.Equal(0, _asked);
        Assert.Equal(1, _passwordMissing);
    }

    [Fact]
    public void APasswordThePlugInCannotRead_IsReportedAsMissing_OncePerLock()
    {
        _replies.Enqueue(UnlockRequestResult.NoPassword);
        _replies.Enqueue(UnlockRequestResult.NoPassword);
        LockByAutomation();

        Samples(-55, 11, 19);

        Assert.Equal(2, _asked);
        Assert.Equal(1, _passwordMissing);
        Assert.Empty(_requested);
    }

    [Fact]
    public void WithoutThePlugIn_NothingIsAsked_AndNoWarning()
    {
        _support.SetupGet(s => s.IsInstalled).Returns(false);
        LockByAutomation();

        Samples(-55, 11, 20);

        Assert.Equal(0, _asked);
        Assert.Empty(_requested);
        Assert.Equal(0, _passwordMissing);
        Assert.Equal([UnlockObstacle.NotInstalled], _heldBack);
    }

    [Fact]
    public void APlugInThatDoesNotWorkWithThisApp_IsNotAsked()
    {
        _support.SetupGet(s => s.RequiresUpdate).Returns(true);
        LockByAutomation();

        Samples(-55, 11, 20);

        Assert.Equal(0, _asked);
        Assert.Equal([UnlockObstacle.NeedsUpdate], _heldBack);
    }

    [Fact]
    public void UnlockingDisabled_AsksNothing()
    {
        _settings.UnlockWhenBack = false;
        LockByAutomation();

        Samples(-55, 11, 20);

        Assert.Equal(0, _asked);
    }

    [Fact]
    public void NotLocked_AsksNothing()
    {
        Samples(-55, 0, 20);

        Assert.Equal(0, _asked);
    }

    // ----- Display -----

    [Fact]
    public void DisplayOff_WithoutWakeDisplayWhenBack_StaysLocked()
    {
        _settings.WakeDisplayWhenBack = false;
        LockByAutomation();
        _display.TurnOff();

        Samples(-55, 11, 20);

        Assert.Equal(0, _workstation.WakeCount);
        Assert.Equal(0, _asked);
    }

    [Fact]
    public void WakeDisplayWhenBack_WakesTheDisplay_ThenUnlocksOnceItIsOn()
    {
        _settings.WakeDisplayWhenBack = true;
        LockByAutomation();
        _display.TurnOff();

        Samples(-55, 11, 15);
        Assert.Equal(1, _workstation.WakeCount);
        Assert.Equal(0, _asked);

        At(16);
        _display.TurnOn();
        TicksUntil(16, 17);

        Assert.Equal(1, _asked);
    }

    [Fact]
    public void WakeRequests_AreSpacedOut()
    {
        _settings.WakeDisplayWhenBack = true;
        LockByAutomation();
        _display.TurnOff();

        Samples(-55, 11, 11 + (int)ProximityUnlocker.MinimumWakeInterval.TotalSeconds - 1);
        Assert.Equal(1, _workstation.WakeCount);

        Samples(-55, 11 + (int)ProximityUnlocker.MinimumWakeInterval.TotalSeconds, 40);
        Assert.Equal(2, _workstation.WakeCount);
    }

    [Fact]
    public void WakingWithUnlockingOff_WakesButNeverAsks()
    {
        _settings.WakeDisplayWhenBack = true;
        _settings.UnlockWhenBack = false;
        LockByAutomation();
        _display.TurnOff();

        Samples(-55, 11, 15);
        _display.TurnOn();
        Samples(-55, 16, 30);

        Assert.Equal(1, _workstation.WakeCount);
        Assert.Equal(0, _asked);
    }

    // ----- Locks the app didn't make (Win+L, idle lock): DECISIONS.md 10 and 15 -----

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
        _settings.WakeDisplayWhenBack = true;
        WindowsLock();
        _display.TurnOff();
        Samples(-55, 6, 60);
        _display.TurnOn();

        Samples(-55, 61, 120);

        Assert.Equal(0, _asked);
        Assert.Equal(0, _workstation.WakeCount);
        Assert.Equal([UnlockObstacle.NotLockedByTheApp], _heldBack);
        Assert.Equal([false], _lockedByApp);
    }

    [Fact]
    public void WindowsLock_WhenScreenWoken_UnlocksOnceSomeoneWakesTheScreen()
    {
        _settings.OtherLockUnlock = OtherLockUnlock.ScreenWake;
        WindowsLock();
        Samples(-55, 6, 9);
        _display.TurnOff();
        Samples(-55, 10, 60);
        Assert.Equal(0, _asked);

        At(61);
        _display.TurnOn(); // someone touched the keyboard or mouse
        TicksUntil(61, 62);

        Assert.Equal(1, _asked);
    }

    [Fact]
    public void WindowsLock_WhenScreenWoken_TheAppsOwnWakeDoesNotCount()
    {
        _settings.OtherLockUnlock = OtherLockUnlock.ScreenWake;
        _settings.WakeDisplayWhenBack = true;
        WindowsLock();
        _display.TurnOff();

        Samples(-55, 6, 60);

        Assert.Equal(0, _workstation.WakeCount);
        Assert.Equal(0, _asked);
    }

    [Fact]
    public void WindowsLock_WhenScreenWoken_AScreenStillOnDoesNotCount()
    {
        _settings.OtherLockUnlock = OtherLockUnlock.ScreenWake;
        WindowsLock();

        Samples(-55, 6, 120);

        Assert.Equal(0, _asked);
    }

    [Theory]
    [InlineData(OtherLockUnlock.AwayAndBack)]
    [InlineData(OtherLockUnlock.ScreenWake)]
    public void WindowsLock_ThenAwayAndBack_UnlocksOnReturn(OtherLockUnlock choice)
    {
        _settings.OtherLockUnlock = choice;
        Samples(-55, 0, 5);
        _workstation.IsLocked = true;
        _session.RaiseLocked();

        Samples(-90, 6, 24);
        Samples(-55, 25, 29);

        Assert.Equal(1, _asked);
    }

    [Fact]
    public void WindowsLock_DontUnlock_IsNeverUndone_NorTheScreenWoken()
    {
        _settings.OtherLockUnlock = OtherLockUnlock.Never;
        _settings.WakeDisplayWhenBack = true;
        WindowsLock();
        _display.TurnOff();

        Samples(-90, 6, 24); // away
        Samples(-55, 25, 60); // and back
        _display.TurnOn();
        Samples(-55, 61, 90);

        Assert.Equal(0, _asked);
        Assert.Equal(0, _workstation.WakeCount);
    }

    [Fact]
    public void DontUnlockOtherLocks_StillUndoesTheAppsOwnLock()
    {
        _settings.OtherLockUnlock = OtherLockUnlock.Never;
        LockByAutomation();

        Samples(-55, 11, 15);

        Assert.Equal(1, _asked);
    }

    // ----- Locked by Windows after the device had already gone: DECISIONS.md 15 -----

    /// <summary>Windows locks the session at this moment, with nothing from the app.</summary>
    private void WindowsLocksNow(TimeSpan idle)
    {
        _idle = idle;
        _workstation.IsLocked = true;
        _session.RaiseLocked();
    }

    /// <summary>No signal at all, while the app goes on.</summary>
    private void Silence(int from, int to)
    {
        for (var t = from; t <= to; t++)
        {
            At(t);
            _engine.Tick();
            _unlocker.Tick();
        }
    }

    private void DoNotLockWithoutSignal()
    {
        _settings.LockOnSignalLoss = false;
        _engine.Configure(_settings);
    }

    private void OnlyTurnOffTheDisplay()
    {
        (_settings.LockWhenAway, _settings.TurnOffDisplayWhenAway) = (false, true);
        _engine.Configure(_settings);
    }

    [Theory]
    [InlineData(OtherLockUnlock.AwayAndBack, 1)]
    [InlineData(OtherLockUnlock.ScreenWake, 1)]
    [InlineData(OtherLockUnlock.Never, 0)]
    public void WindowsLock_AfterTheSignalWasLost_UnlocksOnReturn(OtherLockUnlock choice, int asked)
    {
        _settings.OtherLockUnlock = choice;
        DoNotLockWithoutSignal();
        Samples(-55, 0, 5);
        Silence(6, 300);
        Assert.False(_workstation.IsLocked);

        WindowsLocksNow(TimeSpan.FromMinutes(5));
        Silence(301, 400);
        Assert.Equal(0, _asked);
        Samples(-55, 401, 405);

        Assert.Equal(asked, _asked);
    }

    [Fact]
    public void WindowsLock_AfterOnlyTheDisplayWasTurnedOff_UnlocksOnReturn()
    {
        OnlyTurnOffTheDisplay();
        Samples(-90, 0, 60);

        WindowsLocksNow(TimeSpan.FromMinutes(1));
        Samples(-90, 61, 70);
        Samples(-55, 71, 75);

        Assert.Equal(1, _asked);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WinL_WithAWeakSignal_StaysLocked(bool protectWhileInUse)
    {
        _settings.PreventLockWhileInUse = protectWhileInUse;
        OnlyTurnOffTheDisplay();
        Samples(-90, 0, 60);

        WindowsLocksNow(TimeSpan.FromSeconds(1)); // someone at the PC pressed it
        Samples(-90, 61, 70);
        Samples(-55, 71, 100);

        Assert.Equal(0, _asked);
        Assert.Equal([UnlockObstacle.NotLockedByTheApp], _heldBack);
    }

    [Theory]
    [InlineData(14, 0)]
    [InlineData(15, 1)]
    public void WindowsLock_WithAWeakSignal_CountsAsLeft_OnceThePcIsNotInUse(int idleSeconds, int asked)
    {
        _settings.InUseFor = 15_000;
        OnlyTurnOffTheDisplay();
        Samples(-90, 0, 60);

        WindowsLocksNow(TimeSpan.FromSeconds(idleSeconds));
        Samples(-55, 61, 65);

        Assert.Equal(asked, _asked);
    }

    [Theory]
    [InlineData(59, 0)]
    [InlineData(60, 1)]
    public void WindowsLock_WithoutASignal_NeedsThePcUnusedForTheSignalTimeout(int idleSeconds, int asked)
    {
        // A phone can go quiet beside someone who reads for a moment and then closes the lid.
        DoNotLockWithoutSignal();
        Samples(-55, 0, 5);
        Silence(6, 100);

        WindowsLocksNow(TimeSpan.FromSeconds(idleSeconds));
        Samples(-55, 101, 105);

        Assert.Equal(asked, _asked);
    }

    [Fact]
    public void WindowsLock_HeardLateBecauseTheAppHung_StaysLocked()
    {
        // Win+L was pressed at the start of the 60 seconds, so the PC looks unused by the time the app hears of the lock.
        OnlyTurnOffTheDisplay();
        Samples(-90, 0, 60);
        At(120);

        WindowsLocksNow(TimeSpan.FromSeconds(60));
        Samples(-55, 121, 140);

        Assert.Equal(0, _asked);
    }

    [Fact]
    public void WindowsLock_HeardLate_AfterTheFirstTickAgain_StaysLocked()
    {
        OnlyTurnOffTheDisplay();
        Samples(-90, 0, 60);
        At(120);
        _unlocker.Tick();

        WindowsLocksNow(TimeSpan.FromSeconds(60));
        Samples(-55, 121, 140);

        Assert.Equal(0, _asked);
    }

    [Fact]
    public void WindowsLock_AroundSleep_StaysLocked() // LOCK-31
    {
        OnlyTurnOffTheDisplay();
        Samples(-90, 0, 60);
        _engine.Suspend();
        At(3600);
        _engine.Resume();

        WindowsLocksNow(TimeSpan.FromHours(1));
        Samples(-55, 3601, 3630);

        Assert.Equal(0, _asked);
    }

    [Fact]
    public void ALockNoticedWithoutWindowsReport_DoesNotCountAsLeft()
    {
        OnlyTurnOffTheDisplay();
        Samples(-90, 0, 60);
        _workstation.IsLocked = true; // when and how is unknown
        Samples(-90, 61, 65);

        Samples(-55, 66, 90);

        Assert.Equal(0, _asked);
    }

    [Fact]
    public void ALockNoticedBeforeWindowsReportsIt_DoesNotCountAsLeft()
    {
        OnlyTurnOffTheDisplay();
        Samples(-90, 0, 60);
        _workstation.IsLocked = true;
        Samples(-90, 61, 80);

        WindowsLocksNow(TimeSpan.FromSeconds(20)); // late: nobody can use a locked PC, so this says nothing
        Samples(-55, 81, 100);

        Assert.Equal(0, _asked);
    }

    [Fact]
    public void StartedWhileLocked_ThenAwayAndBack_UnlocksOnReturn()
    {
        OnlyTurnOffTheDisplay();
        _workstation.IsLocked = true;
        Samples(-90, 0, 60);

        Samples(-55, 61, 65);

        Assert.Equal(1, _asked);
    }

    // ----- Sleep and Bluetooth off (the monitor is suspended) -----

    private static readonly Guid Watch = Guid.Parse("00000000-0000-0000-0000-000000000002");

    /// <summary>Phone and watch with "any away": after a suspend, one is seen before the other.</summary>
    private void MonitorPhoneAndWatch_AnyAway()
    {
        _settings.AwayDeviceRule = AwayDeviceRule.AnyAway;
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
    public void WindowsLock_ThenSleep_IsNotUndone_WhenTheDevicesNeverLeft() // LOCK-31
    {
        // Win+L, lid closed, lid opened: waking is not the device going away and coming back.
        MonitorPhoneAndWatch_AnyAway();
        BothSamples(-55, -55, 0, 5);
        _workstation.IsLocked = true;
        _session.RaiseLocked();

        SleepAndWake(1800);
        BothSamples(-55, -55, 1801, 1900);

        Assert.Equal(0, _asked);
    }

    [Theory]
    [InlineData(-90)]
    [InlineData(null)]
    public void WindowsLock_ThenSleep_IsNotUndone_ByADeviceThatIsOnlyHeardWellLater(int? rssiAfterWaking) // LOCK-31
    {
        // Win+L, sleep, and the phone beside the PC is weak or quiet for so long that it counts as away.
        Samples(-55, 0, 5);
        _workstation.IsLocked = true;
        _session.RaiseLocked();

        SleepAndWake(1800);
        if (rssiAfterWaking is { } rssi)
            Samples(rssi, 1801, 1900);
        else
            Silence(1801, 1900);
        Assert.True(_monitor.IsAway);
        Samples(-55, 1901, 1930);

        Assert.Equal(0, _asked);
    }

    [Fact]
    public void AnyAway_WindowsLock_ThenSleep_IsNotUndone_WhenOneDeviceIsHeardLater() // LOCK-31
    {
        MonitorPhoneAndWatch_AnyAway();
        BothSamples(-55, -55, 0, 5);
        _workstation.IsLocked = true;
        _session.RaiseLocked();

        SleepAndWake(1800);
        Samples(-55, 1801, 1870); // the watch isn't heard, and counts as lost
        Assert.True(_monitor.IsAway);
        Silence(1871, 1880);
        BothSamples(-55, -55, 1881, 1900); // the phone is heard again after a pause, and then the watch too

        Assert.Equal(0, _asked);
    }

    [Fact]
    public void WindowsLock_AfterLeaving_ThenSleep_IsStillUndoneOnReturn()
    {
        Samples(-55, 0, 5);
        _workstation.IsLocked = true;
        _session.RaiseLocked();
        Samples(-90, 6, 30); // away before the sleep: that counts

        SleepAndWake(1800);
        Samples(-55, 1801, 1805);

        Assert.Equal(1, _asked);
    }

    [Theory]
    [InlineData(100, true)]
    [InlineData(0, false)] // Win+L
    public void WindowsLock_TellsWhetherTheUserCountsAsGone(int idleSeconds, bool expected)
    {
        OnlyTurnOffTheDisplay();
        Samples(-55, 0, 5);
        Samples(-90, 6, 30);

        WindowsLocksNow(TimeSpan.FromSeconds(idleSeconds));

        Assert.Equal(expected, _userHadLeft);
    }

    [Fact]
    public void WindowsLock_WithADeviceNotCloseSinceWaking_DoesNotCountAsLeft() // LOCK-31
    {
        OnlyTurnOffTheDisplay();
        Samples(-55, 0, 5);
        SleepAndWake(1800);
        Silence(1801, 1900);
        Assert.True(_monitor.IsAway);

        WindowsLocksNow(TimeSpan.FromSeconds(100));
        Samples(-55, 1901, 1930);

        Assert.Equal(0, _asked);
    }

    [Fact]
    public void AnAutomaticLock_SoonAfterWaking_IsUndoneOnReturn() // LOCK-23
    {
        _workstation.Session = _session;
        Samples(-55, 0, 5);
        SleepAndWake(1800);
        Samples(-90, 1801, 1820);
        Assert.True(_workstation.IsLocked);

        Samples(-55, 1821, 1825);

        Assert.Equal(1, _asked);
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

        Assert.Equal(1, _asked);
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
        Assert.Equal(0, _asked);
        Assert.Equal([UnlockObstacle.AnotherDeviceAway], _heldBack);

        BothSamples(-55, -55, 41, 46);
        Assert.Equal(1, _asked);
    }

    [Fact]
    public void AllClose_WhileAnotherDeviceIsNotCloseYet_SaysSoOnce()
    {
        _settings.BackDeviceRule = BackDeviceRule.AllClose;
        _engine.Configure(_settings);
        _monitor.SetMonitoredDevices([Phone, Watch]);
        _workstation.Session = _session;
        BothSamples(-90, -90, 0, 15);
        Assert.Empty(_heldBack);

        BothSamples(-55, -90, 16, 40);
        Assert.Equal([UnlockObstacle.AnotherDeviceNotClose], _heldBack);
        Assert.Equal(0, _asked);

        BothSamples(-55, -55, 41, 46);
        Assert.Equal(1, _asked);
    }

    [Fact]
    public void AnyAway_WindowsLock_IsNotUndone_UntilTheDeviceThatLeftIsBack()
    {
        MonitorPhoneAndWatch_AnyAway();
        BothSamples(-55, -55, 0, 5);
        _workstation.IsLocked = true;
        _session.RaiseLocked();

        BothSamples(-90, -55, 6, 40);
        Assert.Equal(0, _asked);

        BothSamples(-55, -55, 41, 46);
        Assert.Equal(1, _asked);
    }

    [Fact]
    public void AnyAway_WakeDisplayWhenBack_DoesNotWake_WhileADeviceIsAway()
    {
        _settings.WakeDisplayWhenBack = true;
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
            _replies.Enqueue(UnlockRequestResult.NotListening);
        LockByAutomation();
        Samples(-55, 11, 15);
        Assert.Equal(1, _asked);

        At(17);
        UserUnlocks(); // by hand: the plug-in never got the password

        Assert.Empty(_requested);
        Assert.Empty(_unlocked);
        Assert.Equal(1, _unlockedManually);
    }

    [Fact]
    public void ARequestThatWasNotSent_IsTriedAgain_AndReportedOnceItIs()
    {
        _replies.Enqueue(UnlockRequestResult.NotListening); // the plug-in isn't ready yet
        _replies.Enqueue(UnlockRequestResult.Sent);
        LockByAutomation();

        Samples(-55, 11, 19);

        Assert.Equal(2, _asked);
        Assert.Single(_requested);
        UserUnlocks();
        Assert.Single(_unlocked);
        Assert.Equal(0, _unlockedManually);
    }

    [Fact]
    public void WhyARequestWasNotSent_IsReportedOncePerLock()
    {
        for (var i = 0; i < 2 * ProximityUnlocker.MaxAttempts; i++)
            _replies.Enqueue(UnlockRequestResult.NotListening);
        LockByAutomation();
        Samples(-55, 11, 30);
        Assert.Equal(ProximityUnlocker.MaxAttempts, _asked);

        _reactions.Verify(r => r.UnlockNotSent(new UnlockAnswer(UnlockRequestResult.NotListening, "")), Times.Once);
    }

    [Fact]
    public void AnotherReason_IsReportedToo()
    {
        _replies.Enqueue(UnlockRequestResult.NotListening);
        _replies.Enqueue(UnlockRequestResult.NoAnswer);
        LockByAutomation();

        Samples(-55, 11, 19);

        _reactions.Verify(r => r.UnlockNotSent(new UnlockAnswer(UnlockRequestResult.NotListening, "")), Times.Once);
        _reactions.Verify(r => r.UnlockNotSent(new UnlockAnswer(UnlockRequestResult.NoAnswer, "")), Times.Once);
    }

    [Fact]
    public void ARetryThatWasNotSent_KeepsTheRequestBeforeIt()
    {
        _replies.Enqueue(UnlockRequestResult.Sent); // the plug-in is signing in…
        _replies.Enqueue(UnlockRequestResult.NotListening); // …and has closed its pipe by the retry
        LockByAutomation();
        Samples(-55, 11, 19);
        Assert.Equal(2, _asked);

        UserUnlocks();

        Assert.Single(_requested);
        Assert.Single(_unlocked);
        Assert.Equal(0, _unlockedManually);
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

        Assert.Equal(2, _asked);
        Assert.Equal(1, _passwordRejected);
    }

    [Fact]
    public void ARejectedPassword_AsksAgain_AfterTheNextLock()
    {
        _replies.Enqueue(UnlockRequestResult.PasswordRejected);
        LockByAutomation();
        Samples(-55, 11, 30);
        Assert.Equal(1, _asked);

        At(31);
        UserUnlocks(); // signed in by hand, perhaps after Set Password…
        Samples(-90, 32, 50);
        Assert.True(_workstation.IsLocked);
        Samples(-55, 51, 60);

        Assert.True(_asked >= 2, "asks again after the next lock");
        Assert.Equal(1, _passwordRejected);
    }

    // ----- Unlocked by hand (macOS "intruded") -----

    [Fact]
    public void UnlockByHand_WithoutARequest_IsReportedAsManual()
    {
        LockByAutomation();

        At(12);
        UserUnlocks();

        Assert.Equal(1, _unlockedManually);
        Assert.Empty(_unlocked);
    }

    [Fact]
    public void UnlockByHand_RightAfterARejectedPassword_IsReportedAsManual()
    {
        _replies.Enqueue(UnlockRequestResult.Sent); // Windows then rejects the password
        _replies.Enqueue(UnlockRequestResult.PasswordRejected);
        LockByAutomation();
        for (var t = 11; _passwordRejected == 0 && t < 60; t++)
            Samples(-55, t, t);
        Assert.Single(_requested);

        UserUnlocks(); // well within the time in which an unlock counts as the app's

        Assert.Equal(1, _unlockedManually);
        Assert.Empty(_unlocked);
    }

    [Fact]
    public void UnlockByHand_LongAfterARequest_IsReportedAsManual()
    {
        LockByAutomation();
        Samples(-55, 11, 15);

        At(15 + ProximityUnlocker.UnlockAttribution.TotalSeconds + 1);
        UserUnlocks();

        Assert.Equal(1, _unlockedManually);
    }

    [Fact]
    public void UnlockByHand_IsNotReportedAsManual_WhenUnlockingIsDisabled()
    {
        _settings.UnlockWhenBack = false;
        LockByAutomation();

        UserUnlocks();

        Assert.Equal(0, _unlockedManually);
    }

    // ----- What the reactions hear (status line, notifications, media, script, update checks) -----

    [Fact]
    public void ASessionUnlock_IsReported_AfterWhatTheUnlockerMadeOfIt()
    {
        var steps = new List<string>();
        _reactions.Setup(r => r.UnlockedManually()).Callback(() => steps.Add("unlocked manually"));
        _reactions.Setup(r => r.SessionUnlocked()).Callback(() => steps.Add("session unlocked"));
        LockByAutomation();

        UserUnlocks();

        Assert.Equal(["unlocked manually", "session unlocked"], steps);
    }

    [Fact]
    public void ASessionUnlock_IsReported_EvenWithUnlockingOff()
    {
        _settings.UnlockWhenBack = false;
        LockByAutomation();

        UserUnlocks();

        _reactions.Verify(r => r.SessionUnlocked(), Times.Once);
    }

    // ----- Each lock starts afresh -----

    /// <summary>A Win+L or idle lock at a given second, with the device close before and after.</summary>
    private void WindowsLockAt(int second)
    {
        At(second);
        _workstation.IsLocked = true;
        _session.RaiseLocked();
    }

    private void SomeoneWakesTheScreen()
    {
        _display.TurnOff();
        _display.TurnOn();
    }

    [Fact]
    public void ANewLock_GetsItsOwnAttempts()
    {
        _settings.OtherLockUnlock = OtherLockUnlock.ScreenWake;
        WindowsLock();
        SomeoneWakesTheScreen();
        Samples(-55, 6, 80);
        Assert.Equal(ProximityUnlocker.MaxAttempts, _asked);
        UserUnlocks();

        WindowsLockAt(81);
        SomeoneWakesTheScreen();
        Samples(-55, 82, 160);

        Assert.Equal(2 * ProximityUnlocker.MaxAttempts, _asked);
    }

    [Fact]
    public void ANewLock_WarnsAboutAMissingPasswordAgain()
    {
        _settings.OtherLockUnlock = OtherLockUnlock.ScreenWake;
        _passwords.SetupGet(p => p.HasPassword).Returns(false);
        WindowsLock();
        SomeoneWakesTheScreen();
        Samples(-55, 6, 80);
        Assert.Equal(1, _passwordMissing);
        UserUnlocks();

        WindowsLockAt(81);
        SomeoneWakesTheScreen();
        Samples(-55, 82, 160);

        Assert.Equal(2, _passwordMissing);
    }

    [Fact]
    public void ANewLock_DoesNotInheritThatTheDeviceWentAway()
    {
        WindowsLock();
        Samples(-90, 6, 24);
        Samples(-55, 25, 29);
        Assert.Equal(1, _asked); // away and back undid the first lock
        UserUnlocks();

        WindowsLockAt(30);
        Samples(-55, 31, 120);

        Assert.Equal(1, _asked);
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
        Assert.Equal(1, _asked);
        UserUnlocks();

        WindowsLockAt(11);
        Samples(-55, 12, 120);

        Assert.Equal(1, _asked);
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
        Assert.Equal(1, _unlockedManually);
    }

    // ----- Whose lock it is -----

    [Fact]
    public void TheAppsLock_IsRecognised_WhenWindowsReportsItLater()
    {
        _settings.OtherLockUnlock = OtherLockUnlock.Never; // holds for a Win+L lock, but not for this one
        Samples(-90, 0, 10);
        WindowsLockAt(11);

        Samples(-55, 12, 17);

        Assert.Equal(1, _asked);
    }

    [Fact]
    public void TheAppsSecondTry_IsRecognised_WhenItsFirstLockCameToNothing()
    {
        _settings.OtherLockUnlock = OtherLockUnlock.Never; // holds for a Win+L lock, but not for this one
        Samples(-90, 0, 14); // Windows accepts the lock at 10, but never reports it
        (_workstation.IsLocked, _workstation.Progress) = (false, LockProgress.Failed);

        Samples(-90, 15, 15); // the app tries again
        WindowsLockAt(16);
        _workstation.Progress = LockProgress.Locked;
        Samples(-55, 17, 22);

        Assert.Equal([true], _lockedByApp);
        Assert.Equal(1, _asked);
    }

    [Fact]
    public void ALockLongAfterTheApps_IsNotTakenForIt()
    {
        Samples(-90, 0, 10); // locks; Windows reports nothing this time
        _workstation.IsLocked = false;
        Samples(-55, 11, 20);

        WindowsLockAt(21); // Win+L, with the phone on the desk
        Samples(-55, 22, 60);

        Assert.Equal(0, _asked);
    }

    [Fact]
    public void ASessionLockedBeforeTheAppStarted_IsTreatedLikeWinL()
    {
        _settings.OtherLockUnlock = OtherLockUnlock.ScreenWake;
        _workstation.IsLocked = true; // no report: it happened before

        Samples(-55, 0, 60);
        Assert.Equal(0, _asked);

        SomeoneWakesTheScreen();
        Samples(-55, 61, 62);
        Assert.Equal(1, _asked);
    }

    // ----- Devices followed by name: they lock, but unlock only if the user allows it (DECISIONS.md 16) -----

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

        Assert.Equal(0, _asked);
        Assert.Empty(_requested);
        Assert.Equal([UnlockObstacle.DeviceOnlyLocks], _heldBack);
    }

    [Fact]
    public void ADeviceFollowedByName_UnlocksOnceTheUserAllowsIt()
    {
        _settings.UnlockWithDevicesFollowedByName = true;
        MonitorFollowedPhone();
        SamplesOf([(FollowedPhone.Id, -90)], 0, 10);

        SamplesOf([(FollowedPhone.Id, -55)], 25, 29);

        Assert.Equal(1, _asked);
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
        _settings.BackDeviceRule = BackDeviceRule.AllClose;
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
        _settings.WakeDisplayWhenBack = true;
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

        Assert.Equal(0, _asked);
        var request = Assert.Single(_requested);
        Assert.True(request.IsSimulated);
        Assert.Equal(Phone, request.Device);
    }

    [Fact]
    public void DryRun_SaysThatTheDisplayWasNotReallyWoken()
    {
        _workstation.IsSimulated = true;
        _settings.WakeDisplayWhenBack = true;
        Samples(-90, 0, 10); // "would lock"
        _display.TurnOff();

        Samples(-55, 11, 30);

        _reactions.Verify(r => r.LockedDisplayWoken(true), Times.Once);
        _reactions.Verify(r => r.LockedDisplayWoken(false), Times.Never);
    }

    [Fact]
    public void Dispose_StopsListening()
    {
        _unlocker.Dispose();

        // Each source's one listener is free again.
        using var engine = _engine.Listen(_ => { }, _ => { });
        using var session = _session.Listen(() => { }, () => { });
    }

    [Fact]
    public void Constructor_RequiresItsDependencies()
    {
        var idle = Mock.Of<IIdleTimeSource>();
        Assert.Throws<ArgumentNullException>(() => new ProximityUnlocker(null!, _engine, _workstation, _session,
            _display, idle, _requester.Object, _support.Object, _passwords.Object, () => _now, () => _settings, _reactions.Object));
        Assert.Throws<ArgumentNullException>(() => new ProximityUnlocker(_monitor, _engine, _workstation, _session,
            _display, null!, _requester.Object, _support.Object, _passwords.Object, () => _now, () => _settings, _reactions.Object));
        Assert.Throws<ArgumentNullException>(() => new ProximityUnlocker(_monitor, _engine, _workstation, _session,
            _display, idle, null!, _support.Object, _passwords.Object, () => _now, () => _settings, _reactions.Object));
        Assert.Throws<ArgumentNullException>(() => new ProximityUnlocker(_monitor, _engine, _workstation, _session,
            _display, idle, _requester.Object, null!, _passwords.Object, () => _now, () => _settings, _reactions.Object));
        Assert.Throws<ArgumentNullException>(() => new ProximityUnlocker(_monitor, _engine, _workstation, _session,
            _display, idle, _requester.Object, _support.Object, _passwords.Object, () => _now, null!, _reactions.Object));
        Assert.Throws<ArgumentNullException>(() => new ProximityUnlocker(_monitor, _engine, _workstation, _session,
            _display, idle, _requester.Object, _support.Object, _passwords.Object, () => _now, () => _settings, null!));
    }
}
