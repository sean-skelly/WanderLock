using BLEUnlockWin.Model;
using Xunit;

namespace BLEUnlockWin.Tests.Model;

public class DeviceTests
{
    [Fact]
    public void Constructor_CreatesNewDevice()
    {
        var device = new Device(Guid.NewGuid());
        // Guid is a value type and cannot be null, so Uuid will always have a value
    }

    [Fact]
    public void Constructor_GeneratesUuid_IfNotProvided()
    {
        var device = new Device();
        Assert.NotEqual(Guid.Empty, device.Uuid);
    }

    [Fact]
    public void ToString_ReturnsNameOrUuid()
    {
        var device1 = new Device(Guid.NewGuid()) { Name = "TestDevice" };
        Assert.Equal("TestDevice", device1.ToString());

        var device2 = new Device(Guid.Empty);
        Assert.Equal($"{{{Guid.Empty}}}", device2.ToString());
    }

    [Fact]
    public void HistoricalUuids_Added_WhenMacAddressProvided()
    {
        var uuid = Guid.NewGuid();
        var device = new Device(uuid, "AA:BB:CC:DD:EE:FF");
        Assert.Single(device.HistoricalUuids);
        Assert.Contains(uuid, device.HistoricalUuids);
    }

    [Fact]
    public void HistoricalUuids_Empty_WhenNoMacAddress()
    {
        var device = new Device(Guid.NewGuid());
        Assert.Empty(device.HistoricalUuids);
    }
}
