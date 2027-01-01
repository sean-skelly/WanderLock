namespace WanderLock.ViewModel.Test;

/// <summary>
/// Tests for what automation last did, as the tray menu shows it.
/// </summary>
public class AutomationViewModelTests
{
    private TimeSpan _now = TimeSpan.FromSeconds(1000);
    private DateTime _wallClock = new(2026, 12, 12, 14, 32, 0);
    private readonly BleService _ble = new(new SimulatedAdvertisementSource(), NoLog.Instance);
    private readonly ProximityMonitor _monitor;

    public AutomationViewModelTests()
    {
        _monitor = new ProximityMonitor(() => _now, new Settings { AwayAfter = 5_000 });
        _ble.StartWatching(); // the simulated devices, with their names
    }

    private static readonly Guid SimulatedTag = BleService.CreateDeviceGuid("12:34:56:78:9A:BC");

    /// <summary>The view model, with an engine that reports its locks and returns to it.</summary>
    private (AutomationViewModel ViewModel, ProximityAutomationEngine Engine) Create(IWorkstation workstation, Settings? settings = null)
    {
        var vm = new AutomationViewModel(workstation, _ble, TestStrings.English, () => _wallClock);
        var engine = new ProximityAutomationEngine(_monitor, Mock.Of<IIdleTimeSource>(i => i.GetIdleTime() == TimeSpan.FromHours(1)),
            workstation, settings ?? new Settings { AwayAfter = 5_000 }, vm);
        if (settings is not null)
            _monitor.Configure(settings);
        return (vm, engine);
    }

    private static Settings OnlyTheDisplay(bool wakes = true) =>
        new() { AwayAfter = 5_000, LockWhenAway = false, TurnOffDisplayWhenAway = true, WakeDisplayWhenBack = wakes };

    /// <summary>Feed the device one sample per second for the given number of seconds.</summary>
    private void Samples(Guid device, int rssi, int seconds)
    {
        for (var i = 0; i < seconds; i++)
        {
            _now += TimeSpan.FromSeconds(1);
            _monitor.OnSample(device, rssi);
        }
    }

    [Fact]
    public void IsDryRun_FollowsTheWorkstation()
    {
        var (dryRun, first) = Create(new DryRunWorkstation());
        Assert.True(dryRun.IsDryRun);
        first.Dispose(); // the monitor reports to one engine

        Assert.False(Create(Mock.Of<IWorkstation>(w => w.Lock())).ViewModel.IsDryRun);
    }

    [Fact]
    public void TheLockAndTheUnlock_HaveLinesOfTheirOwn_OtherActionsDont()
    {
        var (vm, _) = Create(new DryRunWorkstation());
        var tag = SimulatedTag;
        _monitor.SetMonitoredDevices([tag]);
        Assert.False(vm.LastActionHasItsOwnLine);

        Samples(tag, -81, 6);
        Assert.True(vm.LastActionHasItsOwnLine);

        vm.UserReturned(new PresenceUpdate(true, false, tag, -55), new AwayAction(AwayReason.Away, AwayOutcome.DisplayOff, tag, -81), wokeDisplay: true);
        Assert.False(vm.LastActionHasItsOwnLine);

        vm.UnlockRequested(new UnlockRequest(tag, -55, IsSimulated: false));
        Assert.False(vm.LastActionHasItsOwnLine); // asked, not unlocked yet

        vm.Unlocked(new UnlockRequest(tag, -55, IsSimulated: false));
        Assert.True(vm.LastActionHasItsOwnLine);
    }

    [Fact]
    public void LastActionText_DescribesDryRunLock_WithDeviceName()
    {
        var (vm, _) = Create(new DryRunWorkstation());
        _monitor.SetMonitoredDevices([SimulatedTag]);

        Samples(SimulatedTag, -81, 6);

        Assert.Equal("Would lock the PC (away: Simulated Tag, -81 dBm)", vm.LastActionText);
    }

    [Fact]
    public void LastActionText_DescribesRealLock_AndUnknownDevice()
    {
        var (vm, _) = Create(Mock.Of<IWorkstation>(w => w.Lock()));
        _monitor.SetMonitoredDevices([Guid.NewGuid()]);

        _now += TimeSpan.FromSeconds(60);
        _monitor.Tick();

        Assert.Equal("Locked the PC (lost: unknown device)", vm.LastActionText);
    }

    [Fact]
    public void LastActionText_DescribesTurningOffTheDisplay_AndReturn()
    {
        var settings = OnlyTheDisplay();
        var (vm, _) = Create(new DryRunWorkstation(), settings);
        var id = Guid.NewGuid();
        _monitor.SetMonitoredDevices([id]);

        Samples(id, -90, 6);
        Assert.Equal("Would turn the display off (away: unknown device, -90 dBm)", vm.LastActionText);

        Samples(id, -55, 5);
        Assert.Equal("Would wake the display (returned: unknown device)", vm.LastActionText);
    }

    [Fact]
    public void LastActionText_DescribesReallyTurningOffTheDisplay_AndReturn()
    {
        var settings = OnlyTheDisplay();
        var (vm, _) = Create(Mock.Of<IWorkstation>(w => w.Lock()), settings);
        var id = Guid.NewGuid();
        _monitor.SetMonitoredDevices([id]);

        Samples(id, -90, 6);
        Assert.Equal("Turned the display off (away: unknown device, -90 dBm)", vm.LastActionText);

        Samples(id, -55, 5);
        Assert.Equal("Woke the display (returned: unknown device)", vm.LastActionText);
    }

    [Fact]
    public void WithoutWakeTheDisplay_TheReturnDoesNotClaimToHaveWokenIt()
    {
        var (vm, _) = Create(Mock.Of<IWorkstation>(w => w.Lock()), OnlyTheDisplay(wakes: false));
        var id = Guid.NewGuid();
        _monitor.SetMonitoredDevices([id]);

        Samples(id, -90, 6);
        Samples(id, -55, 5);

        Assert.Equal("Returned: unknown device", vm.LastActionText);
    }

    [Fact]
    public void LastActionText_DescribesReturnAfterLock()
    {
        var (vm, _) = Create(Mock.Of<IWorkstation>(w => w.Lock()));
        var id = Guid.NewGuid();
        _monitor.SetMonitoredDevices([id]);

        Samples(id, -90, 6);
        Samples(id, -55, 5);

        Assert.Equal("Returned: unknown device", vm.LastActionText);
    }

    [Fact]
    public void LastActionText_IsEmptyInitially()
    {
        var (vm, _) = Create(new DryRunWorkstation());

        Assert.Equal("", vm.LastActionText);
        Assert.Equal("", vm.LastLockText);
        Assert.Equal("", vm.LastUnlockText);
    }

    // ----- Last lock: why the PC was last locked, kept after the user returns -----

    [Fact]
    public void LastLockText_HasTheTimeAndReason_AndSurvivesTheReturn() // LOCK-27
    {
        var (vm, _) = Create(Mock.Of<IWorkstation>(w => w.Lock()));
        var id = Guid.NewGuid();
        _monitor.SetMonitoredDevices([id]);

        Samples(id, -90, 6);
        var expected = $"Last lock: {_wallClock:t}, away (unknown device, -90 dBm)";
        Assert.Equal(expected, vm.LastLockText);

        _wallClock = _wallClock.AddMinutes(5);
        Samples(id, -55, 5);
        Assert.Equal("Returned: unknown device", vm.LastActionText);
        Assert.Equal(expected, vm.LastLockText);
    }

    [Fact]
    public void ALostDevice_HasNoSignalToShow() // LOCK-27
    {
        var (vm, _) = Create(Mock.Of<IWorkstation>(w => w.Lock()));
        _monitor.SetMonitoredDevices([SimulatedTag]);
        Samples(SimulatedTag, -35, 6); // the last signal before it went silent

        _now += TimeSpan.FromSeconds(61);
        _monitor.Tick();

        Assert.Equal($"Last lock: {_wallClock:t}, lost (Simulated Tag)", vm.LastLockText);
        Assert.Equal("Locked the PC (lost: Simulated Tag)", vm.LastActionText);
    }

    [Fact]
    public void ALockThatCameToNothing_IsNotTheLastLock_UntilThePcIsLocked() // LOCK-15
    {
        var (vm, _) = Create(Mock.Of<IWorkstation>(w => w.Lock()));
        var locked = new AwayAction(AwayReason.Away, AwayOutcome.SessionLocked, SimulatedTag, -90);
        var unfinished = new DelayedAwayAction(LockDelay.Unfinished, AwayReason.Away, AwayOutcome.SessionLocked, SimulatedTag, -90);
        vm.AutomaticallyLocked(locked);
        vm.LockDelayed(unfinished);
        Assert.Equal("", vm.LastLockText);
        Assert.Equal("", vm.LastActionText);

        vm.AutomaticallyLocked(locked with { IsRepeat = true });
        var before = vm.LastLockText;
        Assert.Equal($"Last lock: {_wallClock:t}, away (Simulated Tag, -90 dBm)", before);

        _wallClock = _wallClock.AddMinutes(30);
        vm.AutomaticallyLocked(locked);
        vm.LockDelayed(unfinished);
        Assert.Equal(before, vm.LastLockText); // the one that did happen
    }

    [Theory]
    [InlineData(LockDelay.PcInUse)]
    [InlineData(LockDelay.Refused)]
    public void ALockThatIsOnlyHeldUp_LeavesTheLastLockAlone(LockDelay cause) // LOCK-27
    {
        var (vm, _) = Create(Mock.Of<IWorkstation>(w => w.Lock()));
        vm.AutomaticallyLocked(new AwayAction(AwayReason.Away, AwayOutcome.SessionLocked, SimulatedTag, -90));
        var before = vm.LastLockText;

        vm.LockDelayed(new DelayedAwayAction(cause, AwayReason.Away, AwayOutcome.SessionLocked, SimulatedTag, -90));

        Assert.NotEqual("", before);
        Assert.Equal(before, vm.LastLockText);
    }

    [Fact]
    public void LastLockText_SaysDryRun_AndDisplayOff() // LOCK-27, LOCK-28
    {
        var (vm, _) = Create(new DryRunWorkstation(), OnlyTheDisplay());
        _monitor.SetMonitoredDevices([Guid.NewGuid()]);

        _now += TimeSpan.FromSeconds(60);
        _monitor.Tick();

        Assert.Equal($"Display last turned off (dry run): {_wallClock:t}, lost (unknown device)", vm.LastLockText);
    }

    [Fact]
    public void LastLockText_FromAnEarlierDay_IncludesTheDate() // LOCK-27
    {
        var (vm, _) = Create(Mock.Of<IWorkstation>(w => w.Lock()));
        _monitor.SetMonitoredDevices([Guid.NewGuid()]);
        var lockedAt = _wallClock;

        _now += TimeSpan.FromSeconds(60);
        _monitor.Tick();
        _wallClock = _wallClock.AddDays(1);
        vm.Refresh();

        Assert.Equal($"Last lock: {lockedAt:g}, lost (unknown device)", vm.LastLockText);
    }


    // ----- Last unlock: when, and for which device -----

    [Fact]
    public void LastUnlockText_IsSetOnceThePcIsUnlocked_NotWhenAsked()
    {
        var (vm, _) = Create(Mock.Of<IWorkstation>());
        var request = new UnlockRequest(SimulatedTag, -55, IsSimulated: false);

        vm.UnlockRequested(request);
        Assert.Equal("", vm.LastUnlockText);

        vm.Unlocked(request);
        Assert.Equal($"Last unlock: {_wallClock:t} (Simulated Tag, -55 dBm)", vm.LastUnlockText);
    }

    [Fact]
    public void LastUnlockText_InADryRun_IsWhenItWouldHave()
    {
        var (vm, _) = Create(new DryRunWorkstation());

        vm.UnlockRequested(new UnlockRequest(SimulatedTag, null, IsSimulated: true));

        Assert.Equal($"Last unlock (dry run): {_wallClock:t} (Simulated Tag)", vm.LastUnlockText);
        Assert.True(vm.LastActionHasItsOwnLine);
    }

    [Fact]
    public void LastUnlockText_FromAnEarlierDay_IncludesTheDate()
    {
        var (vm, _) = Create(Mock.Of<IWorkstation>());
        var unlockedAt = _wallClock;
        vm.Unlocked(new UnlockRequest(SimulatedTag, -55, IsSimulated: false));

        _wallClock = _wallClock.AddDays(1);
        vm.Refresh();

        Assert.Equal($"Last unlock: {unlockedAt:g} (Simulated Tag, -55 dBm)", vm.LastUnlockText);
    }

    [Fact]
    public void Constructor_RejectsNullArguments()
    {
        var workstation = new DryRunWorkstation();

        Assert.Throws<ArgumentNullException>(() => new AutomationViewModel(null!, _ble, TestStrings.English));
        Assert.Throws<ArgumentNullException>(() => new AutomationViewModel(workstation, null!, TestStrings.English));
        Assert.Throws<ArgumentNullException>(() => new AutomationViewModel(workstation, _ble, null!));
    }

    [Theory]
    [InlineData(true, "Would unlock the PC (Simulated Tag)")]
    [InlineData(false, "Asked to unlock the PC (Simulated Tag)")]
    public void UnlockRequested_ShowsAsTheLastAction(bool simulated, string expected)
    {
        var (vm, _) = Create(new DryRunWorkstation());

        vm.UnlockRequested(new UnlockRequest(SimulatedTag, -55, simulated));

        Assert.Equal(expected, vm.LastActionText);
    }
}
