namespace BLEUnlock.Test.Bluetooth;

public class DeviceIdentityTests
{
    private static readonly byte[] Irk = Convert.FromHexString("ec0234a357c8ad05341010a60a397d9b");

    [Fact]
    public void FormatAndParseAddress_RoundTrip()
    {
        Assert.Equal("00:11:22:33:44:5A", DeviceIdentity.FormatAddress(0x00112233445A));
        Assert.Equal(0x00112233445AUL, DeviceIdentity.ParseAddress("00:11:22:33:44:5a"));
    }

    [Fact]
    public void IdFor_IsStable_AndDiffersPerAddress()
    {
        Assert.Equal(DeviceIdentity.IdFor("00:11:22:33:44:55"), DeviceIdentity.IdFor("00:11:22:33:44:55"));
        Assert.NotEqual(DeviceIdentity.IdFor("00:11:22:33:44:55"), DeviceIdentity.IdFor("00:11:22:33:44:56"));
    }

    [Fact]
    public void IdForName_IsStable_AndDiffersFromAddressIds()
    {
        Assert.Equal(DeviceIdentity.IdForName("MyPhone"), DeviceIdentity.IdForName("MyPhone"));
        Assert.NotEqual(DeviceIdentity.IdForName("MyPhone"), DeviceIdentity.IdForName("myphone"));
        Assert.NotEqual(DeviceIdentity.IdForName("001122334455"), DeviceIdentity.IdFor("00:11:22:33:44:55"));
    }

    [Fact]
    public void Resolver_FindsAPairedDevice_ByIdentityOrRotatingAddress()
    {
        var resolver = new PairedDeviceResolver();
        var phone = new PairedIdentity("f0:99:b6:12:34:56", "Phone", Irk);
        resolver.SetPairedDevices([phone]);

        Assert.Equal("F0:99:B6:12:34:56", resolver.Resolve(0xF099B6123456)?.IdentityAddress);
        Assert.Equal("Phone", resolver.Resolve(ResolvablePrivateAddress.Create(Irk, 0x5A5A5A))?.Name);
        Assert.Null(resolver.Resolve(0x7081940DFBAB));
        Assert.Equal("Phone", resolver.FindById(DeviceIdentity.IdFor("F0:99:B6:12:34:56"))?.Name);
    }

    [Fact]
    public void Resolver_ForgetsCachedMatches_WhenThePairedSetChanges()
    {
        var resolver = new PairedDeviceResolver();
        var address = ResolvablePrivateAddress.Create(Irk, 0x5A5A5A);
        resolver.SetPairedDevices([new PairedIdentity("F0:99:B6:12:34:56", "Phone", Irk)]);
        Assert.NotNull(resolver.Resolve(address));

        resolver.SetPairedDevices([]);

        Assert.Null(resolver.Resolve(address));
    }

    private static readonly byte[] WatchIrk = Convert.FromHexString("0f1e2d3c4b5a69788796a5b4c3d2e1f0");

    [Fact]
    public void Resolver_PairingAnotherDevice_RecognisesAddressesAlreadyHeard()
    {
        // The watch's address was heard, and found to be no paired device, before the watch was paired.
        var resolver = new PairedDeviceResolver();
        var phone = new PairedIdentity("F0:99:B6:12:34:56", "Phone", Irk);
        resolver.SetPairedDevices([phone]);
        var watchAddress = ResolvablePrivateAddress.Create(WatchIrk, 0x123456);
        Assert.Null(resolver.Resolve(watchAddress));
        Assert.Null(resolver.Resolve(watchAddress)); // and again, once remembered

        resolver.SetPairedDevices([phone, new PairedIdentity("C8:69:CD:00:11:22", "Watch", WatchIrk)]);

        Assert.Equal("Watch", resolver.Resolve(watchAddress)?.Name);
    }

    [Fact]
    public void Resolver_ReplacingThePairedDevice_ForgetsTheOldOnesAddresses()
    {
        var resolver = new PairedDeviceResolver();
        var phoneAddress = ResolvablePrivateAddress.Create(Irk, 0x5A5A5A);
        resolver.SetPairedDevices([new PairedIdentity("F0:99:B6:12:34:56", "Phone", Irk)]);
        Assert.Equal("Phone", resolver.Resolve(phoneAddress)?.Name);
        Assert.Equal("Phone", resolver.Resolve(phoneAddress)?.Name); // and again, once remembered

        resolver.SetPairedDevices([new PairedIdentity("C8:69:CD:00:11:22", "Watch", WatchIrk)]);

        Assert.Null(resolver.Resolve(phoneAddress));
    }

    // ----- The ID of a paired or followed device -----

    [Theory]
    [InlineData("F0:99:B6:12:34:56")]
    [InlineData("f0:99:b6:12:34:56")] // a hand-edited settings file
    public void APairedDevicesId_ComesFromItsIdentityAddress(string address)
    {
        Assert.Equal(DeviceIdentity.IdFor("F0:99:B6:12:34:56"), new PairedIdentity(address, "Phone", new byte[16]).Id);
    }

    [Fact]
    public void AFollowedDevicesId_ComesFromItsName()
    {
        var id = DeviceIdentity.IdForName("MyPhone");

        Assert.Equal(id, new FollowedIdentity("MyPhone", DeviceNaming.AppleCompanyId, "iPhone19,3").Id);
        Assert.Equal(id, new FollowedDevice("MyPhone", CompanyId: null).Id);
    }
}
