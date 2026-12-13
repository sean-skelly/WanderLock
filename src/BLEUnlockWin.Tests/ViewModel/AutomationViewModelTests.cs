using System.ComponentModel;
using BLEUnlockWin.Model;
using BLEUnlockWin.Model.Proximity;
using BLEUnlockWin.Model.Services;
using BLEUnlockWin.Platform;
using BLEUnlockWin.ViewModel;
using Moq;
using Xunit;

namespace BLEUnlockWin.Tests.ViewModel;

/// <summary>
/// Tests for the automation status shown in the main window.
/// </summary>
public class AutomationViewModelTests
{
    private TimeSpan _now = TimeSpan.FromSeconds(1000);
    private DateTime _wallClock = new(2026, 12, 12, 14, 32, 0);
    private readonly BleService _ble = new(TimeSpan.Zero);
    private readonly DeviceViewModel _devices;
    private readonly ProximityMonitor _monitor;
    private readonly Mock<IUnlockEvents> _unlock = new();

    public AutomationViewModelTests()
    {
        _devices = new DeviceViewModel(_ble, TestStrings.English);
        _monitor = new ProximityMonitor(() => _now, new Settings());
    }

    private (AutomationViewModel ViewModel, ProximityAutomationEngine Engine) Create(IWorkstation workstation, Settings? settings = null)
    {
        var engine = new ProximityAutomationEngine(_monitor, Mock.Of<IIdleTimeSource>(i => i.GetIdleTime() == TimeSpan.FromHours(1)), workstation, settings ?? new Settings());
        if (settings != null)
            _monitor.Configure(settings);
        return (new AutomationViewModel(_monitor, engine, workstation, _devices, TestStrings.English, () => _wallClock, _unlock.Object), engine);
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
    public void ModeText_SaysDryRun_WithDryRunWorkstation()
    {
        var (vm, _) = Create(new DryRunWorkstation());

        Assert.True(vm.IsDryRun);
        Assert.Contains("Dry run", vm.ModeText);
    }

    [Fact]
    public void ModeText_SaysActive_WithRealWorkstation()
    {
        var (vm, _) = Create(Mock.Of<IWorkstation>());

        Assert.False(vm.IsDryRun);
        Assert.Equal("Active", vm.ModeText);
    }

    [Fact]
    public void PresenceText_ReflectsMonitorState()
    {
        var (vm, _) = Create(new DryRunWorkstation());
        Assert.Equal("No devices monitored", vm.PresenceText);

        var id = Guid.NewGuid();
        _monitor.SetMonitoredDevices([id]);
        vm.Refresh();
        Assert.Equal("Present", vm.PresenceText);

        Samples(id, -90, 6);
        Assert.Equal("Away", vm.PresenceText);
    }

    [Fact]
    public void PresenceText_WhenNotAllDevicesPresentAndNoLockRule()
    {
        var settings = new Settings { UnlockDeviceLogic = UnlockDeviceLogic.AllClose };
        var (vm, _) = Create(new DryRunWorkstation(), settings);
        var away = Guid.NewGuid();
        _monitor.SetMonitoredDevices([away, Guid.NewGuid()]);

        Samples(away, -90, 6);

        Assert.Equal("Not all devices present", vm.PresenceText);
    }

    [Fact]
    public void PresenceText_WhenSuspended()
    {
        var (vm, engine) = Create(new DryRunWorkstation());
        _monitor.SetMonitoredDevices([Guid.NewGuid()]);

        engine.Suspend();
        vm.Refresh();

        Assert.Equal("Paused (system asleep or Bluetooth off)", vm.PresenceText);
    }

    [Fact]
    public void Refresh_RaisesPresenceTextChanged()
    {
        var (vm, _) = Create(new DryRunWorkstation());
        var changed = new List<string?>();
        ((INotifyPropertyChanged)vm).PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        _monitor.SetMonitoredDevices([Guid.NewGuid()]);
        vm.Refresh();

        Assert.Contains(nameof(AutomationViewModel.PresenceText), changed);
    }

    [Fact]
    public async Task LastActionText_DescribesDryRunLock_WithDeviceName()
    {
        var (vm, _) = Create(new DryRunWorkstation());
        await _devices.ScanAsync();
        var tag = _devices.Devices.Single(d => d.Name == "Simulated Tag");
        _monitor.SetMonitoredDevices([tag.Uuid]);

        Samples(tag.Uuid, -81, 6);

        Assert.Equal("Would lock the PC (away: Simulated Tag, -81 dBm)", vm.LastActionText);
    }

    [Fact]
    public void LastActionText_DescribesRealLock_AndUnknownDevice()
    {
        var (vm, _) = Create(Mock.Of<IWorkstation>());
        _monitor.SetMonitoredDevices([Guid.NewGuid()]);

        _now += TimeSpan.FromSeconds(60);
        _monitor.Tick();

        Assert.Equal("Locked the PC (lost: unknown device)", vm.LastActionText);
    }

    [Fact]
    public void LastActionText_DescribesBlankScreen_AndReturn()
    {
        var settings = new Settings { UnlockStrategy = UnlockStrategy.BlankScreen };
        var (vm, _) = Create(new DryRunWorkstation(), settings);
        var id = Guid.NewGuid();
        _monitor.SetMonitoredDevices([id]);

        Samples(id, -90, 6);
        Assert.Equal("Would turn the display off (away: unknown device, -90 dBm)", vm.LastActionText);

        Samples(id, -55, 5);
        Assert.Equal("Would wake the display (returned: unknown device)", vm.LastActionText);
    }

    [Fact]
    public void LastActionText_DescribesReturnAfterLock()
    {
        var (vm, _) = Create(Mock.Of<IWorkstation>());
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
    }

    // ----- Last lock: why the PC was last locked, kept after the user returns -----

    [Fact]
    public void LastLockText_HasTheTimeAndReason_AndSurvivesTheReturn()
    {
        var (vm, _) = Create(Mock.Of<IWorkstation>());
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
        var (vm, _) = Create(new DryRunWorkstation(), new Settings { UnlockStrategy = UnlockStrategy.BlankScreen });
        _monitor.SetMonitoredDevices([Guid.NewGuid()]);

        _now += TimeSpan.FromSeconds(60);
        _monitor.Tick();

        Assert.Equal($"Display last turned off (dry run): {_wallClock:t}, lost (unknown device)", vm.LastLockText);
    }

    [Fact]
    public void LastLockText_FromAnEarlierDay_IncludesTheDate()
    {
        var (vm, _) = Create(Mock.Of<IWorkstation>());
        _monitor.SetMonitoredDevices([Guid.NewGuid()]);
        var lockedAt = _wallClock;

        _now += TimeSpan.FromSeconds(60);
        _monitor.Tick();
        _wallClock = _wallClock.AddDays(1);
        vm.Refresh();

        Assert.Equal($"Last lock: {lockedAt:g}, lost (unknown device)", vm.LastLockText);
    }

    [Fact]
    public void Dispose_StopsUpdates()
    {
        var (vm, _) = Create(new DryRunWorkstation());
        vm.Dispose();
        var id = Guid.NewGuid();
        _monitor.SetMonitoredDevices([id]);

        Samples(id, -90, 6);

        Assert.Equal("", vm.LastActionText);
    }

    [Fact]
    public void Constructor_RejectsNullArguments()
    {
        var workstation = new DryRunWorkstation();
        var engine = new ProximityAutomationEngine(_monitor, Mock.Of<IIdleTimeSource>(i => i.GetIdleTime() == TimeSpan.FromHours(1)), workstation, new Settings());

        Assert.Throws<ArgumentNullException>(() => new AutomationViewModel(null!, engine, workstation, _devices, TestStrings.English));
        Assert.Throws<ArgumentNullException>(() => new AutomationViewModel(_monitor, null!, workstation, _devices, TestStrings.English));
        Assert.Throws<ArgumentNullException>(() => new AutomationViewModel(_monitor, engine, null!, _devices, TestStrings.English));
        Assert.Throws<ArgumentNullException>(() => new AutomationViewModel(_monitor, engine, workstation, null!, TestStrings.English));
        Assert.Throws<ArgumentNullException>(() => new AutomationViewModel(_monitor, engine, workstation, _devices, null!));
    }

    [Theory]
    [InlineData(true, "Would unlock the PC (Simulated Tag)")]
    [InlineData(false, "Asked to unlock the PC (Simulated Tag)")]
    public async Task UnlockRequested_ShowsAsTheLastAction(bool simulated, string expected)
    {
        var (vm, _) = Create(new DryRunWorkstation());
        await _devices.ScanAsync();
        var tag = _devices.Devices.Single(d => d.Name == "Simulated Tag").Uuid;

        _unlock.Raise(u => u.UnlockRequested += null, _unlock.Object, new UnlockRequestEventArgs(tag, -55, simulated));

        Assert.Equal(expected, vm.LastActionText);
    }
}
