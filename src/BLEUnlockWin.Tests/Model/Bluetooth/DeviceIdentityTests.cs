using BLEUnlockWin.Model.Bluetooth;
using Xunit;

namespace BLEUnlockWin.Tests.Model.Bluetooth;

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
}
