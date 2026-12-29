namespace BLEUnlock.Test.Services;

/// <summary>
/// Phase 10 (macOS O8, I3): which devices have a stable address (macOS greys out the others), and which name
/// a device is listed under.
/// </summary>
public sealed class BleServiceNamingTests : IDisposable
{
    private readonly TimeSpan _now = TimeSpan.FromSeconds(1000);
    private readonly FakeAdvertisementSource _source = new();
    private readonly BleService _ble;

    public BleServiceNamingTests()
    {
        _ble = new BleService(_source, NoLog.Instance, () => _now);
        _ble.StartWatching();
    }

    public void Dispose() => _ble.Dispose();

    private Device Only() => Assert.Single(_ble.GetNearbyDevices());

    // ----- Stable or rotating address -----

    [Theory]
    [InlineData(0x001122334455UL, BleAddressType.Public, true)]
    [InlineData(0xC01122334455UL, BleAddressType.Random, true)]   // static random: fixed until power cycle
    [InlineData(0x401122334455UL, BleAddressType.Random, false)]  // resolvable private: rotates
    [InlineData(0x001122334455UL, BleAddressType.Random, false)]  // non-resolvable private: rotates
    [InlineData(0x401122334455UL, BleAddressType.Unspecified, true)] // unknown: not marked as rotating
    public void HasStableAddress_FollowsTheAddressType(ulong address, BleAddressType type, bool expected)
    {
        _source.Advertise(address, -60, addressType: type);

        Assert.Equal(expected, Only().HasStableAddress);
    }

    // ----- Names -----

    [Fact]
    public void TemporaryLookingName_DoesNotReplaceARealName()
    {
        _source.Advertise(0x001122334455UL, -60, name: "Kitchen Speaker");
        _source.Advertise(0x001122334455UL, -60, name: "aB3dE5fG7hJ9kL1m");

        Assert.Equal("Kitchen Speaker", Only().Name);
    }

    [Fact]
    public void TemporaryLookingName_IsUsed_WhenThereIsNothingBetter()
    {
        _source.Advertise(0x001122334455UL, -60, name: "aB3dE5fG7hJ9kL1m");

        Assert.Equal("aB3dE5fG7hJ9kL1m", Only().Name);
    }

    [Fact]
    public void RealName_ReplacesATemporaryOne()
    {
        _source.Advertise(0x001122334455UL, -60, name: "aB3dE5fG7hJ9kL1m");
        _source.Advertise(0x001122334455UL, -60, name: "Kitchen Speaker");

        Assert.Equal("Kitchen Speaker", Only().Name);
    }

    [Fact]
    public void IBeacon_WithoutAName_IsLabelled_AndTheDistanceFollowsTheSignal()
    {
        var beacon = new byte[23];
        beacon[0] = 0x02;
        beacon[1] = 0x15;
        beacon[19] = 7;           // major 7
        beacon[21] = 9;           // minor 9
        beacon[22] = unchecked((byte)-59);
        var apple = new Dictionary<ushort, byte[]> { [0x004C] = beacon };

        _source.Advertise(0x4A1122334455UL, -59, manufacturerData: apple);
        Assert.Equal("iBeacon [7, 9] 1.0m", Only().Name);

        _source.Advertise(0x4A1122334455UL, -79, manufacturerData: apple);
        Assert.Equal("iBeacon [7, 9] 10.0m", Only().Name);
    }

    [Fact]
    public void AdvertisedName_WinsOverTheIBeaconLabel()
    {
        var beacon = new byte[23];
        beacon[0] = 0x02;
        beacon[1] = 0x15;
        var apple = new Dictionary<ushort, byte[]> { [0x004C] = beacon };

        _source.Advertise(0x4A1122334455UL, -59, name: "Tag", manufacturerData: apple);

        Assert.Equal("Tag", Only().Name);
    }
}
