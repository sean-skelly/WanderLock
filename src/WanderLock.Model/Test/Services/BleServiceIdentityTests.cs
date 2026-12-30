namespace WanderLock.Test.Services;

/// <summary>
/// Which advertisements count as a device, and as which one.
/// </summary>
public sealed class BleServiceIdentityTests : IDisposable
{
    private readonly FakeAdvertisementSource _source = new();
    private readonly BleService _ble;
    private readonly List<RssiSample> _samples = [];

    public BleServiceIdentityTests()
    {
        _ble = new BleService(_source, NoLog.Instance, () => TimeSpan.FromSeconds(1000));
        _ble.Listen(_samples.Add, () => { });
        _ble.StartWatching();
    }

    public void Dispose() => _ble.Dispose();

    [Fact]
    public void UnknownRotatingAddress_IsItsOwnDevice()
    {
        _source.Advertise(0x5A1122334401UL, -70, addressType: BleAddressType.Random);

        Assert.Equal(DeviceIdentity.IdFor("5A:11:22:33:44:01"), Assert.Single(_samples).Device);
    }

    // ----- Exposure Notification beacons (macOS ignores service FD6F) -----

    [Fact]
    public void ExposureNotificationBeacons_AreIgnored()
    {
        var fd6f = Guid.Parse("0000fd6f-0000-1000-8000-00805f9b34fb");

        _source.Advertise(0x4A1122334455UL, -50, services: [fd6f]);

        Assert.Empty(_samples);
        Assert.Empty(_ble.GetNearbyDevices());
    }

    [Fact]
    public void OtherServices_AreKept()
    {
        _source.Advertise(0x001122334455UL, -50, services: [Guid.Parse("0000180f-0000-1000-8000-00805f9b34fb")]);

        Assert.Single(_samples);
    }
}
