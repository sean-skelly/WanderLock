namespace BLEUnlock.Test.Bluetooth;

/// <summary>
/// The simulated Bluetooth used with --simulate: three fixed devices, advertised when scanning starts and then on
/// every app tick, through the same path as real advertisements.
/// </summary>
public class SimulatedAdvertisementSourceTests
{
    private readonly SimulatedAdvertisementSource _source = new();
    private readonly List<BleAdvertisement> _received = [];

    public SimulatedAdvertisementSourceTests() => _source.Listen(_received.Add, _ => { });

    [Fact]
    public void Start_AdvertisesTheThreeDevices()
    {
        _source.Start();

        Assert.Equal(
            [("00:11:22:33:44:55", "Simulated Phone", -52), ("AA:BB:CC:DD:EE:FF", "Simulated Watch", -67),
             ("12:34:56:78:9A:BC", "Simulated Tag", -81)],
            _received.Select(a => (DeviceIdentity.FormatAddress(a.Address), a.LocalName, a.Rssi)));
        Assert.All(_received, a => Assert.Equal(BleAddressType.Public, a.AddressType));
    }

    [Fact]
    public void Tick_AdvertisesAgain_OnlyWhileStarted()
    {
        _source.Tick();
        Assert.Empty(_received);

        _source.Start();
        _source.Tick();
        Assert.Equal(6, _received.Count);

        _source.Stop();
        _source.Tick();
        Assert.Equal(6, _received.Count);
    }

    [Fact]
    public void IsSimulated_OnlyForTheSimulatedSource()
    {
        // Through the interface, as BleService sees it.
        IAdvertisementSource source = _source;
        Assert.True(source.IsSimulated);
        Assert.False(((IAdvertisementSource)new FakeAdvertisementSource()).IsSimulated);
    }
}
