namespace WanderLock.Test.Services;

/// <summary>
/// <see cref="BleService"/> fed by a real advertisement source (faked here).
/// </summary>
public sealed class BleServiceAdvertisementTests : IDisposable
{
    private const ulong PhoneAddress = 0x001122334455;
    private const ulong TagAddress = 0x123456789ABC;

    private TimeSpan _now = TimeSpan.FromSeconds(1000);
    private readonly FakeAdvertisementSource _source = new();
    private readonly BleService _ble;
    private readonly List<RssiSample> _samples = [];
    private int _availabilityChanges;

    public BleServiceAdvertisementTests()
    {
        _ble = new BleService(_source, NoLog.Instance, () => _now);
        _ble.Listen(_samples.Add, () => { });
        _ble.BluetoothAvailabilityChanged += (_, _) => _availabilityChanges++;
    }

    public void Dispose() => _ble.Dispose();

    private static readonly Guid Phone = BleService.CreateDeviceGuid("00:11:22:33:44:55");

    [Theory]
    [InlineData(0x001122334455UL, "00:11:22:33:44:55")]
    [InlineData(0xAABBCCDDEEFFUL, "AA:BB:CC:DD:EE:FF")]
    [InlineData(0x000000000001UL, "00:00:00:00:00:01")]
    public void FormatAddress_IsBigEndianUpperHex(ulong address, string expected)
    {
        Assert.Equal(expected, DeviceIdentity.FormatAddress(address));
    }

    [Fact]
    public void IsSimulated_IsWhatTheSourceSays()
    {
        Assert.False(_ble.IsSimulated);
        using var simulated = new BleService(new SimulatedAdvertisementSource(), NoLog.Instance);
        Assert.True(simulated.IsSimulated);
    }

    [Fact]
    public void ASourceIsRequired_NeverSimulatedUnasked()
    {
        Assert.Throws<ArgumentNullException>(() => new BleService(null!, NoLog.Instance));
        Assert.Throws<ArgumentNullException>(() => new BleService(_source, null!));
    }

    [Fact]
    public void Advertisement_RaisesSampleForTheDeviceGuid()
    {
        _source.Advertise(PhoneAddress, -63);

        Assert.Equal([new RssiSample(Phone, -63)], _samples);
    }

    [Fact]
    public void GetNearbyDevices_ListsRecentDevicesStrongestFirst()
    {
        _ble.SetMonitoredDevices([Phone]);
        _source.Advertise(TagAddress, -81);
        _source.Advertise(PhoneAddress, -60, "Pixel");

        _ble.StartWatching();
        var devices = _ble.GetNearbyDevices();

        Assert.Equal(1, _source.StartCount);
        Assert.Equal(["Pixel", ""], devices.Select(d => d.Name));
        Assert.Equal(["00:11:22:33:44:55", "12:34:56:78:9A:BC"], devices.Select(d => d.Address));
        Assert.Equal([-60, -81], devices.Select(d => d.Rssi));
        Assert.True(devices[0].IsMonitored);
        Assert.False(devices[1].IsMonitored);
    }

    [Fact]
    public void GetNearbyDevices_KeepsTheLastKnownName()
    {
        _source.Advertise(PhoneAddress, -60, "Pixel");
        _source.Advertise(PhoneAddress, -58, "");

        var device = Assert.Single(_ble.GetNearbyDevices());

        Assert.Equal("Pixel", device.Name);
        Assert.Equal(-58, device.Rssi);
    }

    [Fact]
    public void GetNearbyDevices_OmitsDevicesNotSeenRecently()
    {
        _source.Advertise(TagAddress, -81);
        _now += BleService.DiscoveryWindow + TimeSpan.FromSeconds(1);
        _source.Advertise(PhoneAddress, -60);

        var device = Assert.Single(_ble.GetNearbyDevices());

        Assert.Equal(Phone, device.Uuid);
    }

    [Fact]
    public void StartWatching_WhenBluetoothCannotStart_RecordsTheError()
    {
        _source.StartException = new InvalidOperationException("no radio");

        _ble.StartWatching();

        Assert.False(_ble.IsBluetoothAvailable);
        Assert.Equal("no radio", _ble.LastBluetoothError);
    }

    [Fact]
    public void StartWatching_IsIdempotent()
    {
        _ble.StartWatching();
        _ble.StartWatching();

        Assert.Equal(1, _source.StartCount);
        Assert.True(_ble.IsBluetoothAvailable);
    }

    [Fact]
    public void Failure_MarksBluetoothUnavailable_AndRetriesAfterTheInterval() // LOCK-24
    {
        _ble.StartWatching();

        _source.Fail("RadioNotAvailable");

        Assert.False(_ble.IsBluetoothAvailable);
        Assert.Equal("RadioNotAvailable", _ble.LastBluetoothError);
        Assert.Equal(1, _availabilityChanges);

        _now += BleService.RetryInterval - TimeSpan.FromSeconds(1);
        _ble.Tick();
        Assert.Equal(1, _source.StartCount);

        _now += TimeSpan.FromSeconds(1);
        _ble.Tick();
        Assert.Equal(2, _source.StartCount);
        Assert.True(_ble.IsBluetoothAvailable);
        Assert.Equal("", _ble.LastBluetoothError);
        Assert.Equal(2, _availabilityChanges);
    }

    [Fact]
    public void WhileBluetoothIsUnavailable_NoDeviceIsNearby_UntilItIsHeardAgain()
    {
        _ble.StartWatching();
        _source.Advertise(PhoneAddress, -50);
        Assert.Single(_ble.GetNearbyDevices());

        _source.Fail("RadioNotAvailable");
        Assert.Empty(_ble.GetNearbyDevices());

        _now += BleService.RetryInterval;
        _ble.Tick();
        Assert.Empty(_ble.GetNearbyDevices());

        _source.Advertise(PhoneAddress, -60);
        Assert.Equal(-60, Assert.Single(_ble.GetNearbyDevices()).Rssi);
    }

    [Fact]
    public void FailedStart_IsRetriedAfterTheInterval() // LOCK-24
    {
        _source.StartException = new InvalidOperationException("no radio");
        _ble.StartWatching();
        Assert.False(_ble.IsBluetoothAvailable);

        _source.StartException = null;
        _now += BleService.RetryInterval;
        _ble.Tick();

        Assert.True(_ble.IsBluetoothAvailable);
    }

    [Fact]
    public void EnsureWatching_DoesNothingBeforeStartOrWhileWatching()
    {
        _ble.Tick();
        Assert.Equal(0, _source.StartCount);

        _ble.StartWatching();
        _now += TimeSpan.FromMinutes(5);
        _ble.Tick();
        Assert.Equal(1, _source.StartCount);
    }

    [Fact]
    public void StopScanning_StopsTheSource_AndEnsureWatchingDoesNotRestartIt()
    {
        _ble.StartWatching();

        _ble.StopScanning();
        _now += TimeSpan.FromMinutes(5);
        _ble.Tick();

        Assert.Equal(1, _source.StopCount);
        Assert.Equal(1, _source.StartCount);
    }

    [Fact]
    public void Dispose_StopsAndUnsubscribes()
    {
        _ble.StartWatching();

        _ble.Dispose();

        Assert.Equal(1, _source.StopCount);
        Assert.False(_source.HasListener);
    }

    [Fact]
    public void SimulatedService_IsAlwaysAvailable()
    {
        var simulated = new BleService(new SimulatedAdvertisementSource(), NoLog.Instance);

        simulated.StartWatching();
        simulated.Tick();

        Assert.True(simulated.IsBluetoothAvailable);
    }
}
