namespace BLEUnlock.Test.Services;

/// <summary>
/// Phase 10, following by name (PLAN §4 Risk 4 step 4): a phone followed by its name is one device, with an ID
/// derived from the name, whichever rotating address it advertises from.
/// </summary>
public sealed class BleServiceNameFollowingTests : IDisposable
{
    private const ulong PhoneA = 0x5A1122334401;
    private const ulong PhoneB = 0x5A1122334402;
    private static readonly FollowedIdentity Phone = new("MyPhone", DeviceNaming.AppleCompanyId);

    private TimeSpan _now = TimeSpan.FromSeconds(1000);
    private readonly FakeAdvertisementSource _source = new();
    private readonly FakeNameReader _reader = new();
    private readonly BleService _ble;
    private readonly List<RssiSample> _samples = [];

    public BleServiceNameFollowingTests()
    {
        _ble = new BleService(_source, NoLog.Instance, () => _now, _reader);
        _ble.Listen(_samples.Add, () => { });
        _ble.StartWatching();
    }

    public void Dispose() => _ble.Dispose();

    private static Guid PhoneId => DeviceIdentity.IdForName(Phone.Name);

    private void Advertise(ulong address, int rssi = -40) =>
        _source.Advertise(address, rssi,
            manufacturerData: new Dictionary<ushort, byte[]> { [DeviceNaming.AppleCompanyId] = [0x10, 0x05, 0x01] },
            addressType: BleAddressType.Random);

    [Fact]
    public void AFollowedPhone_IsOneDevice_AcrossItsRotatingAddresses()
    {
        _ble.SetFollowedDevices([Phone]);

        Advertise(PhoneA);
        _ble.Tick();
        Assert.Equal([PhoneA], _reader.Calls);
        _reader.Complete(PhoneA, "MyPhone");
        Advertise(PhoneA, -42);

        var device = Assert.Single(_ble.GetNearbyDevices());
        Assert.Equal(PhoneId, device.Uuid);
        Assert.Equal("MyPhone", device.Name);
        Assert.Equal("5A:11:22:33:44:01", device.Address);
        Assert.True(device.HasStableAddress);
        Assert.Equal(PhoneId, _samples[^1].Device);

        _now += NameFollower.QuietAfter + TimeSpan.FromSeconds(1);
        Advertise(PhoneB);
        _ble.Tick();
        _reader.Complete(PhoneB, "MyPhone");
        Advertise(PhoneB, -38);

        Assert.Equal(PhoneId, _samples[^1].Device);
        Assert.Equal("5A:11:22:33:44:02", _ble.GetDeviceAddress(PhoneId));
        Assert.Equal(-38, Assert.Single(_ble.GetNearbyDevices(), d => d.Uuid == PhoneId).Rssi);
    }

    [Fact]
    public void BeforeItsNameIsRead_TheAddressIsListedOnItsOwn_InGrey()
    {
        _ble.SetFollowedDevices([Phone]);

        Advertise(PhoneA);

        var device = Assert.Single(_ble.GetNearbyDevices());
        Assert.Equal(DeviceIdentity.IdFor("5A:11:22:33:44:01"), device.Uuid);
        Assert.False(device.HasStableAddress);
    }

    [Fact]
    public void AFollowedName_IsKnownBeforeItIsHeard()
    {
        _ble.SetFollowedDevices([Phone]);

        Assert.Equal("MyPhone", _ble.GetDeviceName(PhoneId));
        Assert.Null(_ble.GetDeviceAddress(PhoneId));
    }

    [Fact]
    public async Task ReadDeviceName_ReadsTheNameOfAListedDevice()
    {
        Advertise(PhoneA);

        var reading = _ble.ReadDeviceNameAsync(DeviceIdentity.IdFor("5A:11:22:33:44:01"), TestContext.Current.CancellationToken);
        Assert.Equal([PhoneA], _reader.Calls);
        _reader.Complete(PhoneA, "MyPhone");

        Assert.Equal(new IdentifiedName("MyPhone", DeviceNaming.AppleCompanyId), await reading);
    }

    [Fact]
    public async Task ReadDeviceName_OfADeviceNeverHeard_IsNull()
    {
        Assert.Null(await _ble.ReadDeviceNameAsync(Guid.NewGuid(), TestContext.Current.CancellationToken));
        Assert.Empty(_reader.Calls);
    }

    [Fact]
    public async Task WithoutANameReader_NamesCantBeRead()
    {
        using var simulated = new BleService(new FakeAdvertisementSource(), NoLog.Instance, () => _now);
        simulated.StartWatching();

        Assert.Null(await simulated.ReadDeviceNameAsync(Guid.NewGuid(), TestContext.Current.CancellationToken));
    }
}
