using BLEUnlockWin.Model.Bluetooth;
using BLEUnlockWin.Model.Services;
using Xunit;
using FakeAdvertisementSource = BLEUnlockWin.Tests.Model.Services.BleServiceAdvertisementTests.FakeAdvertisementSource;

namespace BLEUnlockWin.Tests.Model.Services;

/// <summary>
/// Phase 10 (PLAN §4 Risk 4): a paired phone advertises from rotating resolvable private addresses; with its
/// Identity Resolving Key every one of them is recognised as the same device, identified by its identity address.
/// </summary>
public class BleServiceIdentityTests : IDisposable
{
    private static readonly byte[] PhoneIrk = Convert.FromHexString("ec0234a357c8ad05341010a60a397d9b");
    private const string PhoneIdentity = "F0:99:B6:12:34:56";

    private TimeSpan _now = TimeSpan.FromSeconds(1000);
    private readonly FakeAdvertisementSource _source = new();
    private readonly BleService _ble;
    private readonly List<RssiSample> _samples = new();

    public BleServiceIdentityTests()
    {
        _ble = new BleService(TimeSpan.Zero, _source, () => _now);
        _ble.RssiSampleReceived += (_, s) => _samples.Add(s);
        _ble.StartWatching();
    }

    public void Dispose() => _ble.Dispose();

    private Guid PhoneId => _ble.CreateDeviceGuid(PhoneIdentity);

    private void PairPhone() => _ble.SetPairedDevices([new PairedIdentity(PhoneIdentity, "Alex's iPhone", PhoneIrk)]);

    [Fact]
    public void RotatingAddresses_OfAPairedDevice_AreOneDevice()
    {
        PairPhone();

        _source.Advertise(ResolvablePrivateAddress.Create(PhoneIrk, 0x111111), -60);
        _now += TimeSpan.FromSeconds(1);
        _source.Advertise(ResolvablePrivateAddress.Create(PhoneIrk, 0x222222), -62);

        Assert.Equal([PhoneId, PhoneId], _samples.Select(s => s.Device));
        var device = Assert.Single(_ble.GetNearbyDevices());
        Assert.Equal(PhoneId, device.Uuid);
        Assert.Equal(PhoneIdentity, device.Address);
        Assert.Equal(-62, device.Rssi);
    }

    [Fact]
    public void PairedName_IsUsed_WhenTheAdvertisementHasNone()
    {
        PairPhone();

        _source.Advertise(ResolvablePrivateAddress.Create(PhoneIrk, 0x111111), -60);

        Assert.Equal("Alex's iPhone", _ble.GetDeviceName(PhoneId));
        Assert.Equal(PhoneIdentity, _ble.GetDeviceAddress(PhoneId));
    }

    [Fact]
    public void PairedDevice_IsKnownBeforeItIsHeard()
    {
        PairPhone();

        Assert.Equal("Alex's iPhone", _ble.GetDeviceName(PhoneId));
        Assert.True(_ble.IsPaired(PhoneId));
        Assert.False(_ble.IsPaired(Guid.NewGuid()));
    }

    [Fact]
    public void UnknownRotatingAddress_IsItsOwnDevice()
    {
        PairPhone();
        var otherIrk = (byte[])PhoneIrk.Clone();
        otherIrk[0] ^= 1;
        var stranger = ResolvablePrivateAddress.Create(otherIrk, 0x111111);

        _source.Advertise(stranger, -70);

        Assert.Equal(_ble.CreateDeviceGuid(BleService.FormatAddress(stranger)), Assert.Single(_samples).Device);
    }

    [Fact]
    public void Unpairing_MakesTheAddressesSeparateAgain()
    {
        PairPhone();
        _ble.SetPairedDevices([]);
        var address = ResolvablePrivateAddress.Create(PhoneIrk, 0x111111);

        _source.Advertise(address, -60);

        Assert.Equal(_ble.CreateDeviceGuid(BleService.FormatAddress(address)), Assert.Single(_samples).Device);
        Assert.False(_ble.IsPaired(PhoneId));
    }

    [Fact]
    public void PairedDevice_UsingItsIdentityAddress_IsTheSameDevice()
    {
        PairPhone();

        _source.Advertise(0xF099B6123456UL, -55);

        Assert.Equal(PhoneId, Assert.Single(_samples).Device);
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
