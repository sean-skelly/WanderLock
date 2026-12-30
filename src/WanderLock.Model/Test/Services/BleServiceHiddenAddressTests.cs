namespace WanderLock.Test.Services;

/// <summary>
/// Devices whose address the system hides, as macOS does: they are known by the system's ID, and what would show or
/// pass on an address says that there is none.
/// </summary>
public sealed class BleServiceHiddenAddressTests : IDisposable
{
    private static readonly Guid Phone = Guid.Parse("1a2b3c4d-0000-0000-0000-000000000001");

    private readonly FakeAdvertisementSource _source = new();
    private readonly Mock<IDeviceNameReader> _reader = new();
    private readonly Mock<IPairedDeviceNames> _paired = new();
    private readonly List<RssiSample> _samples = [];
    private readonly BleService _ble;

    public BleServiceHiddenAddressTests()
    {
        _paired.Setup(p => p.Names).Returns(new Dictionary<Guid, string>());
        _ble = new BleService(_source, NoLog.Instance, () => TimeSpan.FromSeconds(1000), _reader.Object, _paired.Object);
        _ble.Listen(_samples.Add, () => { });
        _ble.StartWatching();
    }

    public void Dispose() => _ble.Dispose();

    private void Hear(string name = "") => _source.Advertise(BleSender.FromSystemId(Phone), -50, name);

    [Fact]
    public void ItIsKnownByTheSystemsId()
    {
        Hear("Watch");

        Assert.Equal(new RssiSample(Phone, -50), Assert.Single(_samples));
        var device = Assert.Single(_ble.GetNearbyDevices());
        Assert.Equal((Phone, "Watch", ""), (device.Uuid, device.Name, device.Address));
        Assert.True(device.HasStableAddress);
        Assert.Equal("Watch", _ble.GetDeviceName(Phone));
    }

    [Fact]
    public void ItsAddress_IsUnknown()
    {
        Hear("Watch");

        Assert.Null(_ble.GetDeviceAddress(Phone));
    }

    [Fact]
    public void WithoutAName_ItsNameIsUnknown()
    {
        Hear();

        Assert.Null(_ble.GetDeviceName(Phone));
    }

    [Fact]
    public void APairedOne_HasTheNameTheSystemKeeps()
    {
        _paired.Setup(p => p.Names).Returns(new Dictionary<Guid, string> { [Phone] = "Alex's iPhone" });

        Hear();

        Assert.Equal("Alex's iPhone", Assert.Single(_ble.GetNearbyDevices()).Name);
    }

    [Fact]
    public async Task ItsName_IsReadFromTheSameDevice()
    {
        var token = TestContext.Current.CancellationToken;
        _reader.Setup(r => r.ReadNameAsync(BleSender.FromSystemId(Phone), true, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DeviceNameRead("MyPhone"));
        Hear();

        Assert.Equal("MyPhone", (await _ble.ReadDeviceNameAsync(Phone, token))?.Name);
        Assert.Equal("MyPhone", _ble.GetDeviceName(Phone));
    }
}
