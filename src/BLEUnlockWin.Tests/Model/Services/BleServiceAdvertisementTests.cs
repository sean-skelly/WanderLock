using BLEUnlockWin.Model.Bluetooth;
using BLEUnlockWin.Model.Services;
using Xunit;

namespace BLEUnlockWin.Tests.Model.Services;

/// <summary>
/// Phase 5: <see cref="BleService"/> fed by a real advertisement source (faked here).
/// </summary>
public class BleServiceAdvertisementTests : IDisposable
{
    private const ulong PhoneAddress = 0x001122334455;
    private const ulong TagAddress = 0x123456789ABC;

    private TimeSpan _now = TimeSpan.FromSeconds(1000);
    private readonly FakeAdvertisementSource _source = new();
    private readonly BleService _ble;
    private readonly List<RssiSample> _samples = new();
    private int _availabilityChanges;

    public BleServiceAdvertisementTests()
    {
        _ble = new BleService(TimeSpan.Zero, _source, () => _now);
        _ble.RssiSampleReceived += (_, s) => _samples.Add(s);
        _ble.BluetoothAvailabilityChanged += (_, _) => _availabilityChanges++;
    }

    public void Dispose() => _ble.Dispose();

    private Guid Phone => _ble.CreateDeviceGuid("00:11:22:33:44:55");

    [Theory]
    [InlineData(0x001122334455UL, "00:11:22:33:44:55")]
    [InlineData(0xAABBCCDDEEFFUL, "AA:BB:CC:DD:EE:FF")]
    [InlineData(0x000000000001UL, "00:00:00:00:00:01")]
    public void FormatAddress_IsBigEndianUpperHex(ulong address, string expected)
    {
        Assert.Equal(expected, DeviceIdentity.FormatAddress(address));
    }

    [Fact]
    public void IsSimulated_OnlyWithoutASource()
    {
        Assert.False(_ble.IsSimulated);
        Assert.True(new BleService(TimeSpan.Zero).IsSimulated);
    }

    [Fact]
    public void Advertisement_RaisesSampleForTheDeviceGuid()
    {
        _source.Advertise(PhoneAddress, -63);

        Assert.Equal([new RssiSample(Phone, -63)], _samples);
    }

    [Fact]
    public async Task ScanForDevices_StartsTheSource_AndListsRecentDevicesStrongestFirst()
    {
        _ble.AddMonitoredDevice(Phone);
        _source.Advertise(TagAddress, -81);
        _source.Advertise(PhoneAddress, -60, "Pixel");

        var devices = await _ble.ScanForDevices();

        Assert.Equal(1, _source.StartCount);
        Assert.Equal(["Pixel", ""], devices.Select(d => d.Name));
        Assert.Equal(["00:11:22:33:44:55", "12:34:56:78:9A:BC"], devices.Select(d => d.Address));
        Assert.Equal([-60, -81], devices.Select(d => d.Rssi));
        Assert.True(devices[0].IsMonitored);
        Assert.False(devices[1].IsMonitored);
    }

    [Fact]
    public async Task ScanForDevices_KeepsTheLastKnownName()
    {
        _source.Advertise(PhoneAddress, -60, "Pixel");
        _source.Advertise(PhoneAddress, -58, "");

        var device = Assert.Single(await _ble.ScanForDevices());

        Assert.Equal("Pixel", device.Name);
        Assert.Equal(-58, device.Rssi);
    }

    [Fact]
    public async Task ScanForDevices_OmitsDevicesNotSeenRecently()
    {
        _source.Advertise(TagAddress, -81);
        _now += BleService.DiscoveryWindow + TimeSpan.FromSeconds(1);
        _source.Advertise(PhoneAddress, -60);

        var device = Assert.Single(await _ble.ScanForDevices());

        Assert.Equal(Phone, device.Uuid);
    }

    [Fact]
    public async Task ScanForDevices_Throws_WhenBluetoothCannotStart()
    {
        _source.StartException = new InvalidOperationException("no radio");

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => _ble.ScanForDevices());

        Assert.Contains("no radio", ex.Message);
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
    public void Failure_MarksBluetoothUnavailable_AndRetriesAfterTheInterval()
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
        Assert.Null(_ble.LastBluetoothError);
        Assert.Equal(2, _availabilityChanges);
    }

    [Fact]
    public void FailedStart_IsRetriedAfterTheInterval()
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
        Assert.False(_source.HasSubscribers);
    }

    [Fact]
    public void SimulatedService_IsAlwaysAvailable()
    {
        var simulated = new BleService(TimeSpan.Zero);

        simulated.StartWatching();
        simulated.Tick();

        Assert.True(simulated.IsBluetoothAvailable);
    }
}
