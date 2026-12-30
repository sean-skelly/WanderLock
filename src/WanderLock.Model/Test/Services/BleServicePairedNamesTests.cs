using Moq;

namespace WanderLock.Test.Services;

/// <summary>
/// The names Windows keeps for paired devices (macOS I3): a paired phone is heard under its fixed address, but
/// doesn't advertise its name.
/// </summary>
public sealed class BleServicePairedNamesTests : IDisposable
{
    private const ulong Phone = 0x8CC200112233UL;
    private static readonly Guid PhoneId = DeviceIdentity.IdFor("8C:C2:00:11:22:33");

    private readonly FakeAdvertisementSource _source = new();
    private readonly Mock<IPairedDeviceNames> _paired = new();
    private readonly BleService _ble;

    public BleServicePairedNamesTests()
    {
        PairedWithWindows(new() { [PhoneId] = "Alex's iPhone" });
        _ble = new BleService(_source, NoLog.Instance, () => TimeSpan.FromSeconds(1000), pairedNames: _paired.Object);
        _ble.StartWatching();
    }

    public void Dispose() => _ble.Dispose();

    private void PairedWithWindows(Dictionary<Guid, string> names) => _paired.Setup(p => p.Names).Returns(names);

    private Device Only() => Assert.Single(_ble.GetNearbyDevices());

    [Fact]
    public void APairedDeviceWithoutAnAdvertisedName_IsListedUnderWindowsName()
    {
        _source.Advertise(Phone, -43, addressType: BleAddressType.Public);

        Assert.Equal("Alex's iPhone", Only().Name);
        Assert.Equal("Alex's iPhone", _ble.GetDeviceName(PhoneId));
    }

    [Fact]
    public void ADeviceThatIsNotPaired_GetsNoName()
    {
        _source.Advertise(0x001122334455UL, -60, addressType: BleAddressType.Public);

        Assert.Equal("", Only().Name);
    }

    [Fact]
    public void AnAdvertisedName_WinsOverWindowsName()
    {
        _source.Advertise(Phone, -43, name: "Kitchen Speaker", addressType: BleAddressType.Public);

        Assert.Equal("Kitchen Speaker", Only().Name);
    }

    [Fact]
    public void WindowsName_WinsOverATemporaryLookingOne()
    {
        _source.Advertise(Phone, -43, name: "aB3dE5fG7hJ9kL1m", addressType: BleAddressType.Public);

        Assert.Equal("Alex's iPhone", Only().Name);
    }

    [Fact]
    public void ADevicePairedWhileTheAppRuns_GetsItsNameAtItsNextAdvertisement()
    {
        PairedWithWindows([]);
        _source.Advertise(Phone, -43, addressType: BleAddressType.Public);
        Assert.Equal("", Only().Name);

        PairedWithWindows(new() { [PhoneId] = "Alex's iPhone" });
        _source.Advertise(Phone, -43, addressType: BleAddressType.Public);

        Assert.Equal("Alex's iPhone", Only().Name);
    }

    [Fact]
    public void APairedDeviceNotHeardYet_IsKnownByWindowsName()
    {
        // At startup with the phone away: the menu lists it as not detected, by name.
        Assert.Equal("Alex's iPhone", _ble.GetDeviceName(PhoneId));
        Assert.Null(_ble.GetDeviceName(Guid.NewGuid()));
    }

    [Fact]
    public void APrivateAddress_IsNeverNamed_ThoughItEqualsAPairedOne()
    {
        // The fixed address is public or static random; the same digits as a private address are another device.
        PairedWithWindows(new() { [DeviceIdentity.IdFor("40:11:22:33:44:55")] = "Alex's iPhone" });
        _source.Advertise(0x401122334455UL, -43, addressType: BleAddressType.Random);

        Assert.Equal("", Only().Name);
    }
}
