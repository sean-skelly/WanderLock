namespace WanderLock.Test.Bluetooth;

/// <summary>
/// Who sent an advertisement: known by its Bluetooth address (Windows), or by an ID of the system's own where the
/// address is hidden (macOS).
/// </summary>
public class BleSenderTests
{
    [Fact]
    public void ASenderWithAnAddress_HasTheAddresssId()
    {
        var sender = BleSender.FromAddress(0x001122334455, BleAddressType.Public);

        Assert.Equal("00:11:22:33:44:55", sender.Address);
        Assert.Equal(BleAddressType.Public, sender.AddressType);
        Assert.Equal(Guid.Parse("6fadb2a9-1949-ddc2-cc2e-04825227372c"), sender.Id); // as in saved settings
    }

    [Fact]
    public void TheAddressType_DoesNotChangeTheId()
    {
        Assert.Equal(BleSender.FromAddress(0x001122334455, BleAddressType.Public).Id,
            BleSender.FromAddress(0x001122334455, BleAddressType.Unspecified).Id);
    }

    [Fact]
    public void ASenderWithAHiddenAddress_KeepsTheSystemsId()
    {
        var id = Guid.NewGuid();

        var sender = BleSender.FromSystemId(id);

        Assert.Equal(id, sender.Id);
        Assert.Equal("", sender.Address);
        Assert.Equal(BleAddressType.Unspecified, sender.AddressType);
        Assert.False(sender.IsRotating || sender.IsResolvable); // the system doesn't say
    }

    [Theory]
    // The top two bits of a random address say what it is (Bluetooth Core Specification Vol 6 Part B 1.3.2).
    [InlineData(0x5A1122334401UL, BleAddressType.Random, true, true)]       // 01: resolvable private, as phones use
    [InlineData(0x401122334455UL, BleAddressType.Random, true, true)]
    [InlineData(0x001122334455UL, BleAddressType.Random, true, false)]      // 00: non-resolvable private
    [InlineData(0x801122334455UL, BleAddressType.Random, true, false)]      // 10: reserved
    [InlineData(0xC01122334455UL, BleAddressType.Random, false, false)]     // 11: static, fixed until a power cycle
    [InlineData(0x5A1122334401UL, BleAddressType.Public, false, false)]     // the bits mean nothing in a public one
    [InlineData(0x5A1122334401UL, BleAddressType.Unspecified, false, false)]
    public void WhetherTheAddressRotates_ComesFromItsTypeAndTopBits(ulong address, BleAddressType type, bool rotates, bool isResolvable)
    {
        var sender = BleSender.FromAddress(address, type);

        Assert.Equal((rotates, isResolvable), (sender.IsRotating, sender.IsResolvable));
    }

    [Fact]
    public void NoSender_HasNoAddress()
    {
        Assert.Equal("", default(BleSender).Address);
    }
}
