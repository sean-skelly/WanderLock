namespace WanderLock.ViewModel.Test;

/// <summary>
/// How the tray icon's status (<see cref="TrayStatus"/>) follows the monitored devices, through the whole menu.
/// <see cref="TrayStatusTests"/> tests it on its own.
/// </summary>
public sealed class TrayStatusIntegrationTests : TrayMenuTestBase
{
    [Fact]
    public void NoDeviceMonitored_IsIdle()
    {
        Assert.Equal("Device not selected", _tray.Status.Line);
        Assert.Equal(TrayIconState.Idle, _tray.Status.IconState);
    }

    [Fact]
    public void OneDevicePresent_ShowsItsNameAndSignal()
    {
        MonitorViaMenu("Simulated Phone");
        RunSeconds(3);

        Assert.Equal("Simulated Phone: -52 dBm · Present", _tray.Status.Line);
        Assert.Equal(TrayIconState.Present, _tray.Status.IconState);
    }

    [Fact]
    public void DeviceAway_ShowsAway()
    {
        MonitorViaMenu("Simulated Tag");
        RunSeconds(18);

        Assert.Equal("Simulated Tag: -81 dBm · Away", _tray.Status.Line);
        Assert.Equal(TrayIconState.Away, _tray.Status.IconState);
    }

    [Fact]
    public void SeveralDevices_ShowCountAndStrongest()
    {
        MonitorViaMenu("Simulated Phone");
        MonitorViaMenu("Simulated Watch");
        RunSeconds(3);

        Assert.Equal("Detected 2/2, strongest -52 dBm · Present", _tray.Status.Line);
    }

    [Fact]
    public void MonitoredDeviceNotNearby_IsNotDetected()
    {
        var unknown = Guid.NewGuid();
        _devices.SetMonitoring(unknown, true, out _);

        Assert.StartsWith($"Device {unknown.ToString()[..8]}: Signal not detected", _tray.Status.Line);
    }

    [Fact]
    public void BluetoothUnavailable_IsPaused() // LOCK-25
    {
        var source = new FakeAdvertisementSource { StartException = new InvalidOperationException("RadioNotAvailable") };
        Create(new BleService(source, NoLog.Instance, () => _now));
        _ble.StartWatching();

        Assert.Equal("Bluetooth is off, or this PC has no Bluetooth", _tray.Status.Line);
        Assert.Equal(TrayIconState.Paused, _tray.Status.IconState);
        var devices = DeviceItems();
        Assert.Equal("Bluetooth is off, or this PC has no Bluetooth", devices[0].Text); // translatable, not the Windows code name
        Assert.False(devices[0].IsEnabled);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BluetoothTurnedOffWhileRunning_NothingLooksActive(bool isMonitored) // LOCK-25
    {
        const string off = "Bluetooth is off, or this PC has no Bluetooth";
        var source = new FakeAdvertisementSource();
        Create(new BleService(source, NoLog.Instance, () => _now));
        _ble.StartWatching();
        source.Advertise(0x001122334455, -50, "Pixel");
        if (isMonitored)
            MonitorViaMenu("Pixel");

        source.Fail("RadioNotAvailable");

        Assert.Equal(off, _tray.Status.Line);
        Assert.Equal($"{AppInfo.Name}\n{off}", _tray.Status.ToolTip);
        Assert.Equal(TrayIconState.Paused, _tray.Status.IconState);
        var devices = DeviceItems().Select(i => i.Text).ToList();
        Assert.Equal(off, devices[0]);
        Assert.DoesNotContain(devices, text => text.Contains("Pixel") && text.Contains("dBm"));
        Assert.Equal(isMonitored, devices.Any(text => text.Contains("Pixel"))); // still listed, so that it can be unticked
    }

    [Fact]
    public void SuspendedMonitor_IsPaused()
    {
        MonitorViaMenu("Simulated Phone");
        RunSeconds(1);

        _engine.Suspend();

        Assert.Equal(TrayIconState.Paused, _tray.Status.IconState);
    }

    [Fact]
    public void AfterWake_ADeviceNotSeenYet_IsShownAsSuch_WithThePausedIcon()
    {
        MonitorViaMenu("Simulated Phone");
        RunSeconds(3);

        _engine.Suspend();
        _engine.Resume(); // awake, the phone not heard yet

        Assert.EndsWith(" · Not seen since wake", _tray.Status.Line);
        Assert.Equal(TrayIconState.Paused, _tray.Status.IconState);

        RunSeconds(3);

        Assert.EndsWith(" · Present", _tray.Status.Line);
        Assert.Equal(TrayIconState.Present, _tray.Status.IconState);
    }

    [Fact]
    public void AllClose_WithOneDeviceAway_IsNotAllPresent()
    {
        _settings.Change(s => s.BackDeviceRule = BackDeviceRule.AllClose);
        MonitorViaMenu("Simulated Phone");
        MonitorViaMenu("Simulated Tag");
        RunSeconds(18); // the tag (-81 dBm) is away, the phone close: neither rule holds with "all away"

        Assert.Equal("Detected 2/2, strongest -52 dBm · Not all present", _tray.Status.Line);
        Assert.Equal(TrayIconState.Present, _tray.Status.IconState);
    }
}
