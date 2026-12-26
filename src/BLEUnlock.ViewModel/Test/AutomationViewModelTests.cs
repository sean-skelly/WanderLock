namespace BLEUnlock.ViewModel.Test;

/// <summary>
/// Tests for what automation last did, as the tray menu shows it.
/// </summary>
public class AutomationViewModelTests
{
    private TimeSpan _now = TimeSpan.FromSeconds(1000);
    private DateTime _wallClock = new(2026, 12, 12, 14, 32, 0);
    private readonly BleService _ble = new(new SimulatedAdvertisementSource());
    private readonly ProximityMonitor _monitor;

    public AutomationViewModelTests()
    {
        _monitor = new ProximityMonitor(() => _now, new Settings());
        _ble.StartWatching(); // the simulated devices, with their names
    }

    private static readonly Guid SimulatedTag = BleService.CreateDeviceGuid("12:34:56:78:9A:BC");

    /// <summary>The view model, with an engine that reports its locks and returns to it.</summary>
    private (AutomationViewModel ViewModel, ProximityAutomationEngine Engine) Create(IWorkstation workstation, Settings? settings = null)
    {
        var vm = new AutomationViewModel(workstation, _ble, TestStrings.English, () => _wallClock);
        var engine = new ProximityAutomationEngine(_monitor, Mock.Of<IIdleTimeSource>(i => i.GetIdleTime() == TimeSpan.FromHours(1)),
            workstation, settings ?? new Settings(), vm);
        if (settings is not null)
            _monitor.Configure(settings);
        return (vm, engine);
    }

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
        var (dryRun, first) = Create(new DryRunWorkstation(() => true));
        Assert.True(dryRun.IsDryRun);
        first.Dispose(); // the monitor reports to one engine

        Assert.False(Create(Mock.Of<IWorkstation>(w => w.Lock())).ViewModel.IsDryRun);
    }

    [Fact]
    public void TheLock_IsTheLastAction_UntilSomethingElseHappens()
    {
        var (vm, _) = Create(new DryRunWorkstation(() => true));
        var tag = SimulatedTag;
        _monitor.SetMonitoredDevices([tag]);
        Assert.False(vm.LastActionIsLock);

        Samples(tag, -81, 6);
        Assert.True(vm.LastActionIsLock);

        vm.UnlockRequested(new UnlockRequest(tag, -55, true));
        Assert.False(vm.LastActionIsLock);
    }

    [Fact]
    public void LastActionText_DescribesDryRunLock_WithDeviceName()
    {
        var (vm, _) = Create(new DryRunWorkstation(() => true));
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
    public void LastActionText_DescribesBlankScreen_AndReturn()
    {
        var settings = new Settings { UnlockStrategy = UnlockStrategy.BlankScreen };
        var (vm, _) = Create(new DryRunWorkstation(() => true), settings);
        var id = Guid.NewGuid();
        _monitor.SetMonitoredDevices([id]);

        Samples(id, -90, 6);
        Assert.Equal("Would turn the display off (away: unknown device, -90 dBm)", vm.LastActionText);

        Samples(id, -55, 5);
        Assert.Equal("Would wake the display (returned: unknown device)", vm.LastActionText);
    }

    [Fact]
    public void LastActionText_DescribesARealBlankScreen_AndReturn()
    {
        var settings = new Settings { UnlockStrategy = UnlockStrategy.BlankScreen };
        var (vm, _) = Create(Mock.Of<IWorkstation>(w => w.Lock()), settings);
        var id = Guid.NewGuid();
        _monitor.SetMonitoredDevices([id]);

        Samples(id, -90, 6);
        Assert.Equal("Turned the display off (away: unknown device, -90 dBm)", vm.LastActionText);

        Samples(id, -55, 5);
        Assert.Equal("Woke the display (returned: unknown device)", vm.LastActionText);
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
        var (vm, _) = Create(new DryRunWorkstation(() => true));

        Assert.Equal("", vm.LastActionText);
        Assert.Equal("", vm.LastLockText);
    }

    // ----- Last lock: why the PC was last locked, kept after the user returns -----

    [Fact]
    public void LastLockText_HasTheTimeAndReason_AndSurvivesTheReturn()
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
    public void LastLockText_SaysDryRun_AndDisplayOff()
    {
        var (vm, _) = Create(new DryRunWorkstation(() => true), new Settings { UnlockStrategy = UnlockStrategy.BlankScreen });
        _monitor.SetMonitoredDevices([Guid.NewGuid()]);

        _now += TimeSpan.FromSeconds(60);
        _monitor.Tick();

        Assert.Equal($"Display last turned off (dry run): {_wallClock:t}, lost (unknown device)", vm.LastLockText);
    }

    [Theory]
    [InlineData(true, "Would start the screensaver", "Screensaver last started (dry run)")]
    [InlineData(false, "Started the screensaver", "Screensaver last started")]
    public void AStartedScreensaver_IsNotCalledALock(bool isDryRun, string action, string label)
    {
        var workstation = Mock.Of<IWorkstation>(w => w.IsSimulated == isDryRun && w.StartScreensaver());
        var (vm, _) = Create(workstation, new Settings { UseScreensaverToLock = true });
        var id = Guid.NewGuid();
        _monitor.SetMonitoredDevices([id]);

        Samples(id, -90, 6);
        Assert.Equal($"{action} (away: unknown device, -90 dBm)", vm.LastActionText);
        Assert.Equal($"{label}: {_wallClock:t}, away (unknown device, -90 dBm)", vm.LastLockText);

        Samples(id, -55, 5);
        Assert.Equal("Returned: unknown device", vm.LastActionText);
    }

    [Theory]
    [InlineData(true, "Would start the screensaver")]
    [InlineData(false, "Would lock the PC")]
    public void DryRun_SaysWhatTheScreensaverOptionWouldDoOnThisPC(bool isScreensaverSet, string action)
    {
        var (vm, _) = Create(new DryRunWorkstation(() => isScreensaverSet), new Settings { UseScreensaverToLock = true });
        _monitor.SetMonitoredDevices([Guid.NewGuid()]);

        Samples(_monitor.MonitoredDevices.Single(), -90, 6);

        Assert.Equal($"{action} (away: unknown device, -90 dBm)", vm.LastActionText);
    }

    [Fact]
    public void LastLockText_FromAnEarlierDay_IncludesTheDate()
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


    [Fact]
    public void Constructor_RejectsNullArguments()
    {
        var workstation = new DryRunWorkstation(() => true);

        Assert.Throws<ArgumentNullException>(() => new AutomationViewModel(null!, _ble, TestStrings.English));
        Assert.Throws<ArgumentNullException>(() => new AutomationViewModel(workstation, null!, TestStrings.English));
        Assert.Throws<ArgumentNullException>(() => new AutomationViewModel(workstation, _ble, null!));
    }

    [Theory]
    [InlineData(true, "Would unlock the PC (Simulated Tag)")]
    [InlineData(false, "Asked to unlock the PC (Simulated Tag)")]
    public void UnlockRequested_ShowsAsTheLastAction(bool simulated, string expected)
    {
        var (vm, _) = Create(new DryRunWorkstation(() => true));

        vm.UnlockRequested(new UnlockRequest(SimulatedTag, -55, simulated));

        Assert.Equal(expected, vm.LastActionText);
    }
}
