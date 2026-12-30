using Moq;

namespace WanderLock.Test.Services;

/// <summary>
/// An Apple device sends Find My and AirPlay from addresses of their own, beside its usual one. Those can't be used
/// for locking, since they change (<see cref="Device.IsExtraSignal"/>).
/// </summary>
public sealed class BleServiceExtraSignalsTests : IDisposable
{
    private const ulong Address = 0xC01122334401UL; // a static random address, as Find My uses
    private static readonly byte[] FindMy = [0x12, 0x02, 0x00, 0x00];
    private static readonly byte[] AirPlay = [0x09, 0x01, 0x00, 0x16, 0x01, 0x00];
    private static readonly byte[] Nearby = [0x10, 0x01, 0x00];

    private readonly FakeAdvertisementSource _source = new();
    private readonly Mock<IPairedDeviceNames> _paired = new();
    private readonly BleService _ble;

    public BleServiceExtraSignalsTests()
    {
        _paired.Setup(p => p.Names).Returns(new Dictionary<Guid, string>());
        _ble = new BleService(_source, NoLog.Instance, () => TimeSpan.FromSeconds(1000), pairedNames: _paired.Object);
        _ble.StartWatching();
    }

    public void Dispose() => _ble.Dispose();

    private void Advertise(byte[]? apple, string name = "", BleAddressType type = BleAddressType.Random, Guid[]? services = null) =>
        _source.Advertise(Address, -50, name: name, addressType: type, services: services,
            manufacturerData: apple is null ? null : new Dictionary<ushort, byte[]> { [DeviceNaming.AppleCompanyId] = apple });

    private bool IsExtra => Assert.Single(_ble.GetNearbyDevices()).IsExtraSignal;

    [Fact]
    public void FindMyAlone_IsAnExtraSignal()
    {
        Advertise(FindMy);
        Assert.True(IsExtra);
    }

    [Fact]
    public void AirPlayAlone_IsAnExtraSignal_AlsoAfterAnEmptyScanResponse()
    {
        Advertise(AirPlay);
        Advertise(apple: null);
        Assert.True(IsExtra);
    }

    [Fact]
    public void ADeviceThatSaysMore_IsNot_AndStaysSo()
    {
        Advertise([.. FindMy, .. Nearby]);
        Assert.False(IsExtra);

        Advertise(FindMy);
        Assert.False(IsExtra);
    }

    [Fact]
    public void AirPodsAndUnknownDevices_AreNot()
    {
        Advertise(apple: null);
        Assert.False(IsExtra);

        Advertise([0x07, 0x01, 0x00, .. FindMy]);
        Assert.False(IsExtra);
    }

    [Fact]
    public void ADeviceWithAFixedAddress_IsNot()
    {
        Advertise(AirPlay, type: BleAddressType.Public); // an Apple TV
        Assert.False(IsExtra);
    }

    [Fact]
    public void ADeviceWithAName_IsNot()
    {
        Advertise(FindMy, name: "Keys");
        Assert.False(IsExtra);
    }

    [Fact]
    public void ADeviceWithAService_IsNot()
    {
        Advertise(FindMy, services: [DeviceDescriptions.ServiceUuid(0x180D)]);
        Assert.False(IsExtra);
    }

    [Fact]
    public void ADevicePairedWithWindows_IsNot()
    {
        _paired.Setup(p => p.Names).Returns(new Dictionary<Guid, string> { [DeviceIdentity.IdFor("C0:11:22:33:44:01")] = "Alex's Keys" });
        Advertise(FindMy);
        Assert.False(IsExtra);
    }
}
