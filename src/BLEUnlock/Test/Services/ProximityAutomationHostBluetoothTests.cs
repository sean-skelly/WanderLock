namespace BLEUnlock.Test.Services;

/// <summary>
/// Phase 5: the host drives a real advertisement source and suspends monitoring while Bluetooth is unavailable.
/// </summary>
public sealed class ProximityAutomationHostBluetoothTests : IDisposable
{
    private const ulong PhoneAddress = 0x001122334455;

    private TimeSpan _now = TimeSpan.FromSeconds(1000);
    private readonly FakeAdvertisementSource _source = new();
    private readonly Mock<ISystemPowerEvents> _power = new();
    private readonly BleService _ble;
    private readonly ProximityMonitor _monitor;
    private readonly ProximityAutomationHost _host;
    private readonly DryRunWorkstation _workstation = new(() => true);
    private Action _suspending = () => { };
    private Action _resumed = () => { };

    public ProximityAutomationHostBluetoothTests()
    {
        _ble = new BleService(_source, () => _now);
        var settings = new Settings();
        _monitor = new ProximityMonitor(() => _now, settings);
        var engine = new ProximityAutomationEngine(_monitor, Mock.Of<IIdleTimeSource>(i => i.GetIdleTime() == TimeSpan.FromHours(1)), _workstation, settings, AutomationReactions.None);
        _power.Setup(p => p.Listen(It.IsAny<Action>(), It.IsAny<Action>()))
            .Callback((Action s, Action r) => (_suspending, _resumed) = (s, r))
            .Returns(Mock.Of<IDisposable>());
        _host = new ProximityAutomationHost(_ble, _monitor, engine, _power.Object);
    }

    public void Dispose()
    {
        _host.Dispose();
        _ble.Dispose();
    }

    private static readonly Guid Phone = BleService.CreateDeviceGuid("00:11:22:33:44:55");

    /// <summary>One advertisement and one host tick per second.</summary>
    private void Advertise(int rssi, int seconds)
    {
        for (var i = 0; i < seconds; i++)
        {
            _now += TimeSpan.FromSeconds(1);
            _source.Advertise(PhoneAddress, rssi);
            _host.Tick();
        }
    }

    private void Wait(int seconds)
    {
        for (var i = 0; i < seconds; i++)
        {
            _now += TimeSpan.FromSeconds(1);
            _host.Tick();
        }
    }

    [Fact]
    public void Start_StartsWatching()
    {
        _host.Start();

        Assert.Equal(1, _source.StartCount);
    }

    [Fact]
    public void RealAdvertisements_DriveTheEngine()
    {
        _ble.SetMonitoredDevices([Phone]);
        _host.Start();

        Advertise(-55, 3);
        Advertise(-90, 10); // the median turns weak on the 3rd far reading, then Delay to Lock (5 s)

        Assert.Equal(["Lock workstation"], _workstation.Actions);
    }

    [Fact]
    public void BluetoothFailure_SuspendsMonitoring_AndNothingLocks()
    {
        _ble.SetMonitoredDevices([Phone]);
        _host.Start();
        Advertise(-55, 3);

        _source.Fail("RadioNotAvailable");
        Assert.True(_monitor.IsSuspended);

        Wait(4); // before the retry interval: still off
        Assert.True(_monitor.IsSuspended);
        Assert.Empty(_workstation.Actions);
    }

    [Fact]
    public void BluetoothRecovery_ResumesMonitoring_ViaTheTickRetry()
    {
        _host.Start();
        _source.Fail("RadioNotAvailable");

        Wait((int)BleService.RetryInterval.TotalSeconds);

        Assert.Equal(2, _source.StartCount);
        Assert.False(_monitor.IsSuspended);
    }

    [Fact]
    public void Start_WhenBluetoothCannotStart_Suspends()
    {
        _source.StartException = new InvalidOperationException("no radio");

        _host.Start();

        Assert.True(_monitor.IsSuspended);
    }

    [Fact]
    public void BluetoothBackWhileAsleep_StaysSuspendedUntilWake()
    {
        _host.Start();
        _suspending();
        _source.Fail("RadioNotAvailable");

        Wait((int)BleService.RetryInterval.TotalSeconds); // Bluetooth comes back
        Assert.True(_ble.IsBluetoothAvailable);
        Assert.True(_monitor.IsSuspended);

        _resumed();
        Assert.False(_monitor.IsSuspended);
    }

    [Fact]
    public void WakeWhileBluetoothOff_StaysSuspended()
    {
        _host.Start();
        _suspending();
        _source.Fail("RadioNotAvailable");

        _resumed();

        Assert.True(_monitor.IsSuspended);
    }

    [Fact]
    public void Dispose_StopsFollowingBluetoothAvailability()
    {
        _host.Start();
        _host.Dispose();

        _source.Fail("RadioNotAvailable");

        Assert.False(_monitor.IsSuspended);
    }
}
