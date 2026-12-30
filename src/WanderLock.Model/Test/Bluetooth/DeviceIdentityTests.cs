namespace WanderLock.Test.Bluetooth;

public class DeviceIdentityTests
{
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

    // The settings file holds these IDs: if one changed, every user's ticked devices would be forgotten. The expected
    // values were worked out apart from this code: the first 16 bytes of the SHA-256 of "001122334455" or "name:MyPhone".

    [Theory]
    [InlineData("00:11:22:33:44:55", "6fadb2a9-1949-ddc2-cc2e-04825227372c")]
    [InlineData("AA:BB:CC:DD:EE:FF", "1eea61df-3416-e064-38a5-c494d6166002")]
    public void IdFor_NeverChanges(string address, string id)
    {
        Assert.Equal(Guid.Parse(id), DeviceIdentity.IdFor(address));
    }

    [Fact]
    public void IdForName_NeverChanges()
    {
        Assert.Equal(Guid.Parse("be522239-973b-7661-ae5f-05cfd2f176ee"), DeviceIdentity.IdForName("MyPhone"));
    }

    [Fact]
    public void IdForName_IsStable_AndDiffersFromAddressIds()
    {
        Assert.Equal(DeviceIdentity.IdForName("MyPhone"), DeviceIdentity.IdForName("MyPhone"));
        Assert.NotEqual(DeviceIdentity.IdForName("MyPhone"), DeviceIdentity.IdForName("myphone"));
        Assert.NotEqual(DeviceIdentity.IdForName("001122334455"), DeviceIdentity.IdFor("00:11:22:33:44:55"));
    }

    [Fact]
    public void AFollowedDevicesId_ComesFromItsName()
    {
        var id = DeviceIdentity.IdForName("MyPhone");

        Assert.Equal(id, new FollowedIdentity("MyPhone", DeviceNaming.AppleCompanyId, "iPhone19,3").Id);
        Assert.Equal(id, new FollowedDevice("MyPhone", CompanyId: null).Id);
    }
}
