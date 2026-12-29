namespace BLEUnlock.ViewModel.Test;

/// <summary>
/// The tray icon's status on its own (<see cref="TrayStatus"/>). How it follows the monitored devices is tested through
/// the whole menu in <see cref="TrayMenuViewModelTests"/>.
/// </summary>
public sealed class TrayStatusTests : IDisposable
{
    private readonly FakeAdvertisementSource _source = new();
    private readonly BleService _ble;
    private readonly ProximityMonitor _monitor = new(() => TimeSpan.FromSeconds(1000), new Settings());
    private readonly TrayStatus _status;

    public TrayStatusTests()
    {
        _ble = new BleService(_source, NoLog.Instance, () => TimeSpan.FromSeconds(1000));
        _ble.StartWatching();
        _status = new TrayStatus(_ble, _monitor, TestStrings.English);
    }

    public void Dispose() => _ble.Dispose();

    private void Monitor(string name)
    {
        _source.Advertise(0x001122334455, -50, name);
        var id = BleService.CreateDeviceGuid("00:11:22:33:44:55");
        _ble.SetMonitoredDevices([id]);
        _monitor.SetMonitoredDevices([id]);
    }

    [Fact]
    public void ToolTip_IsTheAppsNameAboveTheLine()
    {
        Monitor("Pixel");

        Assert.Equal("Pixel: -50dBm · Present", _status.Line);
        Assert.Equal($"{AppInfo.Name}\n{_status.Line}", _status.ToolTip);
    }

    [Fact]
    public void ALongToolTip_IsCutToTheWindowsLimit()
    {
        Monitor(new string('x', 200));

        Assert.Equal(TrayStatus.MaxToolTipLength, _status.ToolTip.Length);
        Assert.EndsWith("x…", _status.ToolTip);
        Assert.EndsWith(" · Present", _status.Line); // only the tooltip is limited
    }

    [Fact]
    public void WhileSuspended_TheLineSaysPaused_AsTheIconDoes()
    {
        Monitor("Pixel");

        _monitor.Suspend();

        Assert.EndsWith(" · Paused", _status.Line);
        Assert.Equal(TrayIconState.Paused, _status.IconState);
    }

    [Fact]
    public void Constructor_RejectsNullArguments()
    {
        Assert.Throws<ArgumentNullException>(() => new TrayStatus(null!, _monitor, TestStrings.English));
        Assert.Throws<ArgumentNullException>(() => new TrayStatus(_ble, null!, TestStrings.English));
        Assert.Throws<ArgumentNullException>(() => new TrayStatus(_ble, _monitor, null!));
    }
}
