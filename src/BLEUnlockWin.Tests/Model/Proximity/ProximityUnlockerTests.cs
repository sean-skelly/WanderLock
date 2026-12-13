using BLEUnlockWin.Model;
using BLEUnlockWin.Model.Proximity;
using BLEUnlockWin.Model.Services;
using Moq;
using Xunit;

namespace BLEUnlockWin.Tests.Model.Proximity;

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
    private readonly FakeRequester _requester = new();
    private readonly Mock<IPasswordStore> _passwords = new();
    private readonly ProximityMonitor _monitor;
    private readonly ProximityAutomationEngine _engine;
    private readonly ManualLock _manualLock;
    private readonly ProximityUnlocker _unlocker;
    private readonly List<UnlockRequestEventArgs> _requested = new();
    private readonly List<UnlockRequestEventArgs> _unlocked = new();
    private int _intruded, _passwordMissing, _passwordRejected;

    public ProximityUnlockerTests()
    {
        _passwords.Setup(p => p.Read()).Returns("pw");
        _passwords.SetupGet(p => p.HasPassword).Returns(true);
        _monitor = new ProximityMonitor(() => _now, _settings);
        _engine = new ProximityAutomationEngine(_monitor, Mock.Of<IIdleTimeSource>(i => i.GetIdleTime() == TimeSpan.FromHours(1)),
            _workstation, _settings);
        _manualLock = new ManualLock(_workstation, () => _settings);
        _unlocker = new ProximityUnlocker(_monitor, _engine, _manualLock, _workstation, _session, _display, _requester,
            _passwords.Object, () => _now, () => _settings);
        _unlocker.UnlockRequested += (_, e) => _requested.Add(e);
        _unlocker.Unlocked += (_, e) => _unlocked.Add(e);
        _unlocker.Intruded += (_, _) => _intruded++;
        _unlocker.PasswordMissing += (_, _) => _passwordMissing++;
        _unlocker.PasswordRejected += (_, _) => _passwordRejected++;
        _monitor.SetMonitoredDevices([Phone]);
    }

    private sealed class FakeWorkstation : IWorkstation
    {
        public FakeSession? Session;
        public int WakeCount;
        public bool IsSimulated { get; set; }
        public bool IsLocked { get; set; }
        public void Lock()
        {
            if (IsSimulated)
                return;
            IsLocked = true;
            Session?.RaiseLocked();
        }
        public void StartScreensaver() { }
        public void TurnOffDisplay() { }
        public void WakeDisplay() => WakeCount++;
    }

    private sealed class FakeSession : ISessionEvents
    {
        public event EventHandler? Locked;
        public event EventHandler? Unlocked;
        public void RaiseLocked() => Locked?.Invoke(this, EventArgs.Empty);
        public void RaiseUnlocked() => Unlocked?.Invoke(this, EventArgs.Empty);
    }

    private sealed class FakeDisplay : IDisplayEvents
    {
        public bool IsDisplayOn { get; private set; } = true;
        public event EventHandler? DisplayOn;
        public event EventHandler? DisplayOff;
        public void TurnOff() { IsDisplayOn = false; DisplayOff?.Invoke(this, EventArgs.Empty); }
        public void TurnOn() { IsDisplayOn = true; DisplayOn?.Invoke(this, EventArgs.Empty); }
    }

    private sealed class FakeRequester : IUnlockRequester
    {
        public bool IsAvailable { get; set; } = true;
        public readonly List<string> Passwords = new();
        public readonly Queue<UnlockRequestResult> Results = new();
        public UnlockRequestResult RequestUnlock(string password)
        {
            Passwords.Add(password);
            return Results.Count > 0 ? Results.Dequeue() : UnlockRequestResult.Sent;
        }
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

        Assert.Equal(["pw"], _requester.Passwords);
        var request = Assert.Single(_requested);
        Assert.Equal(Phone, request.Device);
        Assert.False(request.IsSimulated);
    }

    [Fact]
    public void NoUnlock_WhileTheDeviceIsAway()
    {
        LockByAutomation();

        Samples(-90, 11, 40);

        Assert.Empty(_requester.Passwords);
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

        Assert.Equal(ProximityUnlocker.MaxAttempts, _requester.Passwords.Count);
    }

    [Fact]
    public void NoPassword_WarnsOncePerLock_AndAsksNothing()
    {
        _passwords.Setup(p => p.Read()).Returns((string?)null);
        LockByAutomation();

        Samples(-55, 11, 30);

        Assert.Empty(_requester.Passwords);
        Assert.Equal(1, _passwordMissing);
    }

    [Fact]
    public void WithoutThePlugIn_NothingIsAsked_AndNoWarning()
    {
        _requester.IsAvailable = false;
        LockByAutomation();

        Samples(-55, 11, 20);

        Assert.Empty(_requester.Passwords);
        Assert.Empty(_requested);
        Assert.Equal(0, _passwordMissing);
    }

    [Fact]
    public void UnlockingDisabled_AsksNothing()
    {
        _settings.UnlockEnabled = false;
        LockByAutomation();

        Samples(-55, 11, 20);

        Assert.Empty(_requester.Passwords);
    }

    [Fact]
    public void NotLocked_AsksNothing()
    {
        Samples(-55, 0, 20);

        Assert.Empty(_requester.Passwords);
    }

    // ----- Display -----

    [Fact]
    public void DisplayOff_WithoutWakeOnProximity_StaysLocked()
    {
        LockByAutomation();
        _display.TurnOff();

        Samples(-55, 11, 20);

        Assert.Equal(0, _workstation.WakeCount);
        Assert.Empty(_requester.Passwords);
    }

    [Fact]
    public void WakeOnProximity_WakesTheDisplay_ThenUnlocksOnceItIsOn()
    {
        _settings.WakeOnProximity = true;
        LockByAutomation();
        _display.TurnOff();

        Samples(-55, 11, 15);
        Assert.Equal(1, _workstation.WakeCount);
        Assert.Empty(_requester.Passwords);

        At(16);
        _display.TurnOn();
        TicksUntil(16, 17);

        Assert.Equal(["pw"], _requester.Passwords);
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
        Assert.Empty(_requester.Passwords);
    }

    // ----- Lock Screen Now (macOS manualLock) -----

    [Fact]
    public void LockScreenNow_StaysLocked_WhileTheDeviceStaysClose()
    {
        _workstation.Session = _session;
        Samples(-55, 0, 5);
        _manualLock.LockNow();

        Samples(-55, 6, 120);

        Assert.Empty(_requester.Passwords);
    }

    [Fact]
    public void LockScreenNow_UnlocksAfterTheDeviceWentAwayAndCameBack()
    {
        _workstation.Session = _session;
        Samples(-55, 0, 5);
        _manualLock.LockNow();

        Samples(-90, 6, 20);
        Samples(-55, 21, 26);

        Assert.Equal(["pw"], _requester.Passwords);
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

        Assert.Empty(_requester.Passwords);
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
        Assert.Empty(_requester.Passwords);

        At(61);
        _display.TurnOn(); // someone touched the keyboard or mouse
        TicksUntil(61, 62);

        Assert.Equal(["pw"], _requester.Passwords);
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
        Assert.Empty(_requester.Passwords);
    }

    [Fact]
    public void WindowsLock_WhenScreenWoken_AScreenStillOnDoesNotCount()
    {
        _settings.OtherLockUnlock = OtherLockUnlock.ScreenWake;
        WindowsLock();

        Samples(-55, 6, 120);

        Assert.Empty(_requester.Passwords);
    }

    [Fact]
    public void WindowsLock_AfterDelay_UnlocksOnlyAfterTheGraceDelay_WhenTheDeviceStaysClose()
    {
        _settings.OtherLockUnlock = OtherLockUnlock.AfterDelay;
        WindowsLock();
        var grace = (int)ProximityUnlocker.OtherLockGrace.TotalSeconds;

        Samples(-55, 6, 5 + grace - 1);
        Assert.Empty(_requester.Passwords);

        Samples(-55, 5 + grace, 5 + grace + 1);
        Assert.Equal(["pw"], _requester.Passwords);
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

        Assert.Equal(["pw"], _requester.Passwords);
    }

    // ----- A stored password that doesn't work -----

    [Fact]
    public void ARejectedPassword_StopsAsking_AndSaysSoOnce()
    {
        // The plug-in signed in and failed after the first request; it refuses the next one.
        _requester.Results.Enqueue(UnlockRequestResult.Sent);
        _requester.Results.Enqueue(UnlockRequestResult.PasswordRejected);
        LockByAutomation();

        Samples(-55, 11, 60);

        Assert.Equal(2, _requester.Passwords.Count);
        Assert.Equal(1, _passwordRejected);
    }

    [Fact]
    public void ARejectedPassword_AsksAgain_AfterTheNextLock()
    {
        _requester.Results.Enqueue(UnlockRequestResult.PasswordRejected);
        LockByAutomation();
        Samples(-55, 11, 30);
        Assert.Single(_requester.Passwords);

        At(31);
        UserUnlocks(); // signed in by hand, perhaps after Set Password…
        Samples(-90, 32, 50);
        Assert.True(_workstation.IsLocked);
        Samples(-55, 51, 60);

        Assert.True(_requester.Passwords.Count >= 2, "asks again after the next lock");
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

    // ----- Dry run -----

    [Fact]
    public void DryRun_ReportsWhatItWouldDo_Once_WithoutAskingThePlugIn()
    {
        _workstation.IsSimulated = true;
        Samples(-90, 0, 10); // "would lock"

        Samples(-55, 11, 30);

        Assert.Empty(_requester.Passwords);
        var request = Assert.Single(_requested);
        Assert.True(request.IsSimulated);
        Assert.Equal(Phone, request.Device);
    }

    [Fact]
    public void Constructor_RequiresItsDependencies()
    {
        Assert.Throws<ArgumentNullException>(() => new ProximityUnlocker(null!, _engine, _manualLock, _workstation, _session,
            _display, _requester, _passwords.Object, () => _now, () => _settings));
        Assert.Throws<ArgumentNullException>(() => new ProximityUnlocker(_monitor, _engine, _manualLock, _workstation, _session,
            _display, null!, _passwords.Object, () => _now, () => _settings));
        Assert.Throws<ArgumentNullException>(() => new ProximityUnlocker(_monitor, _engine, _manualLock, _workstation, _session,
            _display, _requester, _passwords.Object, () => _now, null!));
    }
}
