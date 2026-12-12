using BLEUnlockWin.Model.Bluetooth;
using Xunit;

namespace BLEUnlockWin.Tests.Model.Bluetooth;

/// <summary>
/// Resolvable private addresses (Bluetooth Core Specification Vol 6 Part B 1.3.2.2 and Vol 3 Part H 2.2.2):
/// a phone's rotating address is prand (with top bits 01) followed by ah(IRK, prand), so a device that knows the
/// phone's Identity Resolving Key can recognise every address it uses.
/// </summary>
public class ResolvablePrivateAddressTests
{
    // Bluetooth Core Specification, Vol 3 Part H, Appendix D.7 (ah sample data), most significant byte first.
    private static readonly byte[] SpecIrk = Convert.FromHexString("ec0234a357c8ad05341010a60a397d9b");
    private const uint SpecPrand = 0x708194;
    private const uint SpecHash = 0x0dfbaa;
    private const ulong SpecAddress = 0x708194_0dfbaaUL; // 70:81:94:0D:FB:AA

    [Fact]
    public void Ah_MatchesTheSpecificationSampleData()
    {
        Assert.Equal(SpecHash, ResolvablePrivateAddress.Ah(SpecIrk, SpecPrand));
    }

    [Theory]
    [InlineData(0x708194_0dfbaaUL, true)]   // top bits 01: resolvable private
    [InlineData(0x408194_0dfbaaUL, true)]
    [InlineData(0xC08194_0dfbaaUL, false)]  // 11: static random
    [InlineData(0x308194_0dfbaaUL, false)]  // 00: non-resolvable private (or a public address)
    [InlineData(0x808194_0dfbaaUL, false)]  // 10: reserved
    public void IsResolvable_ChecksTheTopTwoBits(ulong address, bool expected)
    {
        Assert.Equal(expected, ResolvablePrivateAddress.IsResolvable(address));
    }

    [Fact]
    public void Resolves_TheSpecAddressWithItsIrk()
    {
        Assert.True(ResolvablePrivateAddress.Resolves(SpecIrk, SpecAddress));
    }

    [Fact]
    public void DoesNotResolve_WithAnotherIrk_OrAnotherHash()
    {
        var otherIrk = (byte[])SpecIrk.Clone();
        otherIrk[0] ^= 1;

        Assert.False(ResolvablePrivateAddress.Resolves(otherIrk, SpecAddress));
        Assert.False(ResolvablePrivateAddress.Resolves(SpecIrk, SpecAddress ^ 1));
    }

    [Fact]
    public void DoesNotResolve_AnAddressThatIsNotResolvable()
    {
        // The same hash bits, but marked as a static random address.
        Assert.False(ResolvablePrivateAddress.Resolves(SpecIrk, 0xC08194_0dfbaaUL));
    }

    [Fact]
    public void Create_MakesAnAddressThatResolves()
    {
        var address = ResolvablePrivateAddress.Create(SpecIrk, 0x123456);

        Assert.True(ResolvablePrivateAddress.IsResolvable(address));
        Assert.True(ResolvablePrivateAddress.Resolves(SpecIrk, address));
        Assert.Equal(SpecAddress, ResolvablePrivateAddress.Create(SpecIrk, SpecPrand));
    }

    [Fact]
    public void Irk_MustBe16Bytes()
    {
        Assert.Throws<ArgumentException>(() => ResolvablePrivateAddress.Ah(new byte[15], SpecPrand));
    }
}
