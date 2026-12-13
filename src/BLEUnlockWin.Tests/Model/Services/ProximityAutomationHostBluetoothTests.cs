using BLEUnlockWin.Model;
using BLEUnlockWin.Model.Proximity;
using BLEUnlockWin.Model.Services;
using BLEUnlockWin.Platform;
using Moq;
using Xunit;

namespace BLEUnlockWin.Tests.Model.Services;

/// <summary>
/// Phase 5: the host drives a real advertisement source and suspends monitoring while Bluetooth is unavailable.
/// </summary>
public class ProximityAutomationHostBluetoothTests : IDisposable
{
    private const ulong PhoneAddress = 0x001122334455;

    private TimeSpan _now = TimeSpan.FromSeconds(1000);
    private readonly FakeAdvertisementSource _source = new();
    private readonly Mock<ISystemPowerEvents> _power = new();
    private readonly BleService _ble;
    private readonly ProximityMonitor _monitor;
    private readonly ProximityAutomationHost _host;
    private readonly DryRunWorkstation _workstation = new();
    private readonly List<string> _actions = new();

    public ProximityAutomationHostBluetoothTests()
    {
        _ble = new BleService(TimeSpan.Zero, _source, () => _now);
        var settings = new Settings();
        _monitor = new ProximityMonitor(() => _now, settings);
        var engine = new ProximityAutomationEngine(_monitor, Mock.Of<IIdleTimeSource>(i => i.GetIdleTime() == TimeSpan.FromHours(1)), _workstation, settings);
        _host = new ProximityAutomationHost(_ble, _monitor, engine, _power.Object);
        _workstation.ActionSimulated += (_, a) => _actions.Add(a);
    }

    public void Dispose()
    {
        _host.Dispose();
        _ble.Dispose();
    }

    private Guid Phone => _ble.CreateDeviceGuid("00:11:22:33:44:55");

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
        _ble.AddMonitoredDevice(Phone);
        _host.Start();

        Advertise(-55, 3);
        Advertise(-90, 10); // the median turns weak on the 3rd far reading, then Delay to Lock (5 s)

        Assert.Equal(["Lock workstation"], _actions);
    }

    [Fact]
    public void BluetoothFailure_SuspendsMonitoring_AndNothingLocks()
    {
        _ble.AddMonitoredDevice(Phone);
        _host.Start();
        Advertise(-55, 3);

        _source.Fail("RadioNotAvailable");
        Assert.True(_monitor.IsSuspended);

        Wait(4); // before the retry interval: still off
        Assert.True(_monitor.IsSuspended);
        Assert.Empty(_actions);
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
        _power.Raise(p => p.Suspending += null, EventArgs.Empty);
        _source.Fail("RadioNotAvailable");

        Wait((int)BleService.RetryInterval.TotalSeconds); // Bluetooth comes back
        Assert.True(_ble.IsBluetoothAvailable);
        Assert.True(_monitor.IsSuspended);

        _power.Raise(p => p.Resumed += null, EventArgs.Empty);
        Assert.False(_monitor.IsSuspended);
    }

    [Fact]
    public void WakeWhileBluetoothOff_StaysSuspended()
    {
        _host.Start();
        _power.Raise(p => p.Suspending += null, EventArgs.Empty);
        _source.Fail("RadioNotAvailable");

        _power.Raise(p => p.Resumed += null, EventArgs.Empty);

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
