namespace WanderLock.Test.Services;

/// <summary>
/// The log lines about locks, returns and unlocks: enough to explain them later, without naming a device.
/// </summary>
public class AutomationLogTests
{
    private static readonly Guid Phone = Guid.NewGuid();
    private static readonly Guid Tag = Guid.NewGuid();
    private static readonly AwayAction Left = new(AwayReason.Away, AwayOutcome.SessionLocked, Phone, -72);

    private readonly Mock<ILog> _log = new();
    private readonly Settings _settings = new() { AwayRssiThreshold = -70, BackRssiThreshold = -65, SignalTimeout = 60_000 };
    private readonly ProximityMonitor _monitor;
    private readonly AutomationLog _automation;

    public AutomationLogTests()
    {
        _monitor = new ProximityMonitor(() => TimeSpan.FromSeconds(1000), _settings);
        _automation = new AutomationLog(_log.Object,
            Mock.Of<IIdleTimeSource>(i => i.GetIdleTime() == TimeSpan.FromSeconds(21.6)), _monitor, () => _settings, new DeviceNumbers());
    }

    private string Line() => (string)_log.Invocations.Single().Arguments[1]!;

    [Fact]
    public void ALock_SaysWhy_WithTheLimitAndTheIdleTime()
    {
        _automation.AutomaticallyLocked(new AwayAction(AwayReason.Away, AwayOutcome.SessionLocked, Phone, -72));

        Assert.Equal("Locked: device 1 away, -72 dBm (limit -70 dBm), PC idle for 21 s", Line());
    }

    [Fact]
    public void ALostSignal_SaysHowLongItWaited()
    {
        _automation.AutomaticallyLocked(new AwayAction(AwayReason.Lost, AwayOutcome.SessionLocked, Phone, null));

        Assert.Equal("Locked: device 1 lost, no signal for 60 s, PC idle for 21 s", Line());
    }

    [Theory]
    [InlineData(AwayOutcome.DisplayOff, false, "Turned the display off: ")]
    [InlineData(AwayOutcome.SessionLocked, true, "Dry run, would have locked: ")]
    [InlineData(AwayOutcome.DisplayOff, true, "Dry run, would have turned the display off: ")]
    public void WhatCameOfIt_IsNamed(AwayOutcome outcome, bool isSimulated, string start)
    {
        _automation.AutomaticallyLocked(new AwayAction(AwayReason.Away, outcome, Phone, -72, isSimulated));

        Assert.StartsWith(start, Line());
    }

    [Fact]
    public void ALockHeldBack_SaysThatThePcIsInUse()
    {
        _automation.LockDelayed(new DelayedAwayAction(LockDelay.PcInUse, AwayReason.Away, AwayOutcome.SessionLocked, Phone, -72));

        Assert.Equal("Not locked yet, the PC is in use (idle for 21 s): device 1 away, -72 dBm (limit -70 dBm)", Line());
    }

    [Fact]
    public void ALockHeldBackAfterALostSignal_DoesNotBlameTheLastSignal()
    {
        _automation.LockDelayed(new DelayedAwayAction(LockDelay.PcInUse, AwayReason.Lost, AwayOutcome.SessionLocked, Phone, -50));

        Assert.Equal("Not locked yet, the PC is in use (idle for 21 s): device 1 lost, no signal for 60 s", Line());
    }

    [Fact]
    public void ADisplayKeptOnByUse_IsNotCalledALock()
    {
        _automation.LockDelayed(new DelayedAwayAction(LockDelay.PcInUse, AwayReason.Away, AwayOutcome.DisplayOff, Phone, -72));

        Assert.StartsWith("Display not turned off yet, the PC is in use", Line());
    }

    [Fact]
    public void EachReasonForNotAskingThePlugIn_HasItsOwnLine()
    {
        var failures = Enum.GetValues<UnlockRequestResult>().Except([UnlockRequestResult.Sent, UnlockRequestResult.PasswordRejected, UnlockRequestResult.NoPassword]).ToList();

        foreach (var failure in failures)
            _automation.UnlockNotSent(new UnlockAnswer(failure));

        var lines = _log.Invocations.Select(i => (string)i.Arguments[1]!).ToList();
        Assert.Equal(failures.Count, lines.Distinct().Count());
        Assert.All(lines, line => Assert.StartsWith("Can't unlock: ", line));
    }

    [Fact]
    public void AFailedConnection_SaysWhichError()
    {
        _automation.UnlockNotSent(new UnlockAnswer(UnlockRequestResult.Failed, "IOException 0x8007006D"));

        Assert.Equal("Can't unlock: the connection to the sign-in plug-in failed (IOException 0x8007006D)", Line());
    }

    [Fact]
    public void AFailedSignIn_SaysWhy_IfThePlugInDoes()
    {
        _automation.PasswordRejected(new UnlockAnswer(UnlockRequestResult.PasswordRejected, "the account is locked (0xC0000234)"));

        Assert.Equal("Can't unlock: the system refused the sign-in: the account is locked (0xC0000234)", Line());
    }

    [Fact]
    public void ARefusedLock_IsNamed()
    {
        _automation.LockDelayed(new DelayedAwayAction(LockDelay.Refused, AwayReason.Away, AwayOutcome.SessionLocked, Phone, -72));

        Assert.StartsWith("Windows refused to lock, trying again", Line());
    }

    [Fact]
    public void ALockThatCameToNothing_IsNamed()
    {
        _automation.LockDelayed(new DelayedAwayAction(LockDelay.Unfinished, AwayReason.Away, AwayOutcome.SessionLocked, Phone, -72));

        Assert.StartsWith("Windows accepted the lock, but the PC isn't locked, trying again: device 1 away", Line());
    }

    [Theory]
    [InlineData(false, "Back: device 1, -58 dBm (limit -65 dBm)")]
    [InlineData(true, "Back: device 1, -58 dBm (limit -65 dBm); woke the display")]
    public void AReturn_IsNamed(bool wokeDisplay, string expected)
    {
        _automation.UserReturned(new PresenceUpdate(true, false, Phone, -58), Left, wokeDisplay);

        Assert.Equal(expected, Line());
    }

    [Fact]
    public void AReturnInADryRun_DoesNotSayThatTheDisplayWasWoken()
    {
        var left = new AwayAction(AwayReason.Away, AwayOutcome.DisplayOff, Phone, -72, IsSimulated: true);

        _automation.UserReturned(new PresenceUpdate(true, false, Phone, -58), left, wokeDisplay: true);

        Assert.Equal("Back: device 1, -58 dBm (limit -65 dBm); dry run, would have woken the display", Line());
    }

    [Theory]
    [InlineData(false, "Woke the display: a device is close and the PC is locked")]
    [InlineData(true, "Dry run, would have woken the display: a device is close")]
    public void WakingTheDisplayOfTheLockedPc_IsNamed(bool isSimulated, string expected)
    {
        _automation.LockedDisplayWoken(isSimulated);

        Assert.Equal(expected, Line());
    }

    [Fact]
    public void ADisplayLeftOn_SaysWhy()
    {
        _automation.DisplayLeftOn();

        Assert.Equal("Left the display on: by the time the lock was confirmed, the user was back, or the PC had slept", Line());
    }

    [Fact]
    public void Devices_KeepTheirNumbers()
    {
        _automation.UserReturned(new PresenceUpdate(true, false, Phone, -58), Left, false);
        _automation.UserReturned(new PresenceUpdate(true, false, Tag, -58), Left, false);
        _automation.UserReturned(new PresenceUpdate(true, false, Phone, -58), Left, false);

        Assert.Equal(["device 1", "device 2", "device 1"],
            _log.Invocations.Select(i => ((string)i.Arguments[1]!).Split(": ")[1].Split(',')[0]));
    }

    [Theory]
    [InlineData(true, false, "Windows reports the PC locked, by the app")]
    [InlineData(false, false, "Windows reports the PC locked, not by the app: Win+L, Windows itself or another program; PC idle for 21 s, the user doesn't count as gone")]
    [InlineData(false, true, "Windows reports the PC locked, not by the app: Win+L, Windows itself or another program; PC idle for 21 s, the user counts as gone already")]
    public void ALockWindowsReports_SaysWhetherItWasTheApps(bool byApp, bool userHadLeft, string expected)
    {
        _automation.SessionLocked(byApp, userHadLeft);

        Assert.Equal(expected, Line());
    }

    [Theory]
    [InlineData(NoLockReason.BothActionsOff, "Not locked: device 1 is away, but both actions under When Away are off")]
    [InlineData(NoLockReason.AlreadyDone, "Not locked again: device 1 is away, but the app acted on this absence already, and someone signed in by hand")]
    [InlineData(NoLockReason.SignalLossIgnored, "Not locked: device 1 is lost, but a lost signal is set to not lock")]
    [InlineData(NoLockReason.SignalImproved, "Not locked yet: device 1 is no longer weak, but not close either; still checking")]
    public void NotLocking_SaysWhy(NoLockReason why, string expected)
    {
        _automation.NotLocked(why, Phone);

        Assert.Equal(expected, Line());
    }

    [Fact]
    public void AnUnlockByHand_ShowsHowFarTheSignalWasFromTheLimit()
    {
        _monitor.SetMonitoredDevices([Phone, Tag]);
        _monitor.OnSample(Phone, -68);

        _automation.UnlockedManually();

        Assert.Equal("Unlocked by hand; signal: device 1 -68 dBm (limit -65 dBm), device 2 no signal", Line());
    }

    [Fact]
    public void EachObstacleToUnlocking_HasItsOwnLine()
    {
        var obstacles = Enum.GetValues<UnlockObstacle>();

        foreach (var obstacle in obstacles)
            _automation.UnlockHeldBack(obstacle);

        var lines = _log.Invocations.Select(i => (string)i.Arguments[1]!).ToList();
        Assert.All(lines, line => Assert.StartsWith("Left locked although a device is close: ", line));
        Assert.Equal(obstacles.Length, lines.Distinct().Count());
    }

    [Theory]
    [InlineData(OtherLockUnlock.AwayAndBack, "the app didn't lock it, so the device must go away and come back first")]
    [InlineData(OtherLockUnlock.ScreenWake, "the app didn't lock it, so the device must go away and come back first, or someone wake the screen")]
    [InlineData(OtherLockUnlock.Never, "the app didn't lock it, and the settings leave such locks to the user")]
    public void ALockTheAppDidNotMake_SaysWhatWouldUndoIt(OtherLockUnlock choice, string expected)
    {
        _settings.OtherLockUnlock = choice;

        _automation.UnlockHeldBack(UnlockObstacle.NotLockedByTheApp);

        Assert.EndsWith(": " + expected, Line());
    }

    [Fact]
    public void EveryKindOfNews_IsWritten()
    {
        _automation.SessionLocked(byApp: true, userHadLeft: false);
        _automation.LockedDisplayWoken(isSimulated: false);
        _automation.SessionUnlocked();
        _automation.UnlockRequested(new UnlockRequest(Phone, -58, IsSimulated: false));
        _automation.UnlockRequested(new UnlockRequest(Phone, -58, IsSimulated: true));
        _automation.Unlocked(new UnlockRequest(Phone, -58, IsSimulated: false));
        _automation.UnlockedManually();
        _automation.PasswordMissing();
        _automation.PasswordRejected(new UnlockAnswer(UnlockRequestResult.PasswordRejected));

        Assert.Equal(9, _log.Invocations.Select(i => i.Arguments[1]).Distinct().Count());
        Assert.All(_log.Invocations, i => Assert.Equal(LogDetail.Normal, i.Arguments[0]));
    }

    [Fact]
    public void Constructor_RequiresItsParts()
    {
        var idle = Mock.Of<IIdleTimeSource>();
        Assert.Throws<ArgumentNullException>(() => new AutomationLog(null!, idle, _monitor, () => new Settings(), new DeviceNumbers()));
        Assert.Throws<ArgumentNullException>(() => new AutomationLog(_log.Object, null!, _monitor, () => new Settings(), new DeviceNumbers()));
        Assert.Throws<ArgumentNullException>(() => new AutomationLog(_log.Object, idle, null!, () => new Settings(), new DeviceNumbers()));
        Assert.Throws<ArgumentNullException>(() => new AutomationLog(_log.Object, idle, _monitor, null!, new DeviceNumbers()));
        Assert.Throws<ArgumentNullException>(() => new AutomationLog(_log.Object, idle, _monitor, () => new Settings(), null!));
    }
}
