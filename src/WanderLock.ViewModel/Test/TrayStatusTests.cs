namespace WanderLock.ViewModel.Test;

/// <summary>
/// The tray icon's status on its own (<see cref="TrayStatus"/>). How it follows the monitored devices is tested through
/// the whole menu in <see cref="TrayStatusIntegrationTests"/>.
/// </summary>
public sealed class TrayStatusTests : IDisposable
{
    private readonly FakeAdvertisementSource _source = new();
    private readonly BleService _ble;
    private readonly ProximityMonitor _monitor;
    private TimeSpan _now = TimeSpan.FromSeconds(1000);
    private readonly TrayStatus _status;

    public TrayStatusTests()
    {
        _monitor = new ProximityMonitor(() => _now, new Settings());
        _ble = new BleService(_source, NoLog.Instance, () => _now);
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

        Assert.Equal("Pixel: -50 dBm · Present", _status.Line);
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

    private void Wait(int seconds)
    {
        for (var i = 0; i < seconds; i++)
        {
            _now += TimeSpan.FromSeconds(1);
            _monitor.Tick();
        }
    }

    [Fact]
    public void AfterWake_ADeviceThatStaysSilent_IsNotSeenYet_AndThenAway() // LOCK-23
    {
        Monitor("Pixel");
        _monitor.Suspend();
        _monitor.Resume();

        Wait(59);
        Assert.Equal("Pixel: Signal not detected · Not seen since wake", _status.Line);
        Assert.Equal(TrayIconState.Paused, _status.IconState);

        Wait(1);
        Assert.Equal("Pixel: Signal not detected · Away", _status.Line);
        Assert.Equal(TrayIconState.Away, _status.IconState);
    }

    [Theory]
    [InlineData(9, "Pixel: -50 dBm · Present")]
    [InlineData(10, "Pixel: No signal for 10 s")] // still counts as present, but saying so would mislead
    [InlineData(29, "Pixel: No signal for 29 s")]
    [InlineData(45, "Pixel: No signal for 45 s")] // no longer in the list of nearby devices
    [InlineData(60, "Pixel: Signal not detected · Away")] // the No-Signal Timeout
    public void ASilentDevice_ShowsHowLong_UntilItCountsAsAway(int seconds, string expected)
    {
        Monitor("Pixel");

        Wait(seconds);

        Assert.Equal(expected, _status.Line);
    }

    [Fact]
    public void ADeviceHeardAgain_ShowsItsSignalAtOnce()
    {
        Monitor("Pixel");
        Wait(20);

        _source.Advertise(0x001122334455, -55, "Pixel");
        _monitor.OnSample(BleService.CreateDeviceGuid("00:11:22:33:44:55"), -55);

        Assert.Equal("Pixel: -55 dBm · Present", _status.Line);
    }

    [Fact]
    public void ADeviceThatTimedOutQuickly_ShowsNoOldSignal()
    {
        _monitor.Configure(new Settings { SignalTimeout = 15000 });
        Monitor("Pixel");

        Wait(15); // away, and still in the list of nearby devices

        Assert.Equal("Pixel: Signal not detected · Away", _status.Line);
    }

    [Fact]
    public void OfSeveralDevices_OnlyThoseHeardLatelyCount()
    {
        _source.Advertise(0x001122334455, -50, "Pixel");
        _source.Advertise(0x001122334466, -60, "Watch");
        Guid[] ids = [BleService.CreateDeviceGuid("00:11:22:33:44:55"), BleService.CreateDeviceGuid("00:11:22:33:44:66")];
        _ble.SetMonitoredDevices(ids);
        _monitor.SetMonitoredDevices(ids);
        Wait(10);
        Assert.Equal("Detected 0/2, no signal", _status.Line);

        _source.Advertise(0x001122334466, -60, "Watch");
        _monitor.OnSample(ids[1], -60);
        Assert.Equal("Detected 1/2, strongest -60 dBm · Present", _status.Line);
    }

    [Fact]
    public void Constructor_RejectsNullArguments()
    {
        Assert.Throws<ArgumentNullException>(() => new TrayStatus(null!, _monitor, TestStrings.English));
        Assert.Throws<ArgumentNullException>(() => new TrayStatus(_ble, null!, TestStrings.English));
        Assert.Throws<ArgumentNullException>(() => new TrayStatus(_ble, _monitor, null!));
    }
}
