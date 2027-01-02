namespace WanderLock.ViewModel.Test;

/// <summary>
/// The tray icon's tooltip (<see cref="TrayToolTip"/>): it follows the status, but not while the PC is locked.
/// </summary>
public sealed class TrayToolTipTests : IDisposable
{
    private readonly FakeAdvertisementSource _source = new();
    private readonly BleService _ble;
    private readonly ProximityMonitor _monitor;
    private readonly Mock<IWorkstation> _workstation = new();
    private readonly TrayStatus _status;
    private readonly TrayToolTip _toolTip;

    public TrayToolTipTests()
    {
        _monitor = new ProximityMonitor(() => TimeSpan.FromSeconds(1000), new Settings());
        _ble = new BleService(_source, NoLog.Instance, () => TimeSpan.FromSeconds(1000));
        _ble.StartWatching();
        _status = new TrayStatus(_ble, _monitor, TestStrings.English);
        _toolTip = new TrayToolTip(_status, _workstation.Object);

        var id = DeviceIdentity.IdFor("00:11:22:33:44:55");
        _ble.SetMonitoredDevices([id]);
        _monitor.SetMonitoredDevices([id]);
        Hear(-50);
    }

    public void Dispose() => _ble.Dispose();

    private void Hear(int rssi) => _source.Advertise(0x001122334455, rssi, "MyPhone");

    private void SetLocked(bool isLocked) => _workstation.SetupGet(w => w.IsLocked).Returns(isLocked);

    [Fact]
    public void WhileThePcIsOpen_ItFollowsTheSignal()
    {
        Assert.Contains("-50 dBm", _toolTip.Refresh());

        Hear(-60);

        Assert.Contains("-60 dBm", _toolTip.Refresh());
        Assert.Equal(_status.ToolTip, _toolTip.Refresh());
    }

    [Fact]
    public void WhileThePcIsLocked_ItStaysAsItWas_AndIsUpToDateOnceUnlocked()
    {
        var before = _toolTip.Refresh();
        SetLocked(true);

        Hear(-60);
        Assert.Equal(before, _toolTip.Refresh());
        Hear(-70);
        Assert.Equal(before, _toolTip.Refresh());

        SetLocked(false);
        Assert.Contains("-70 dBm", _toolTip.Refresh());
    }

    [Fact]
    public void WhileThePcIsLocked_TheIconStillFollowsTheStatus()
    {
        _toolTip.Refresh();
        SetLocked(true);

        _monitor.Suspend();

        Assert.Equal(TrayIconState.Paused, _status.IconState);
    }

    [Fact]
    public void StartedWhileThePcIsLocked_ItHasATextFromTheStart()
    {
        SetLocked(true);

        Assert.Contains("-50 dBm", _toolTip.Refresh());
    }

    [Fact]
    public void Constructor_RejectsNullArguments()
    {
        Assert.Throws<ArgumentNullException>(() => new TrayToolTip(null!, _workstation.Object));
        Assert.Throws<ArgumentNullException>(() => new TrayToolTip(_status, null!));
    }
}
