using BLEUnlockWin.Model;
using Xunit;

namespace BLEUnlockWin.Tests.Model;

public class DeviceTests
{
    [Fact]
    public void Constructor_SetsIdAndAddress()
    {
        var id = Guid.NewGuid();

        var device = new Device(id, "AA:BB:CC:DD:EE:FF");

        Assert.Equal(id, device.Uuid);
        Assert.Equal("AA:BB:CC:DD:EE:FF", device.Address);
        Assert.Equal("", device.Name);
    }

    [Fact]
    public void Constructor_WithoutAddress_LeavesItEmpty()
    {
        var device = new Device(Guid.NewGuid());

        Assert.Equal("", device.Address);
        Assert.True(device.HasStableAddress);
        Assert.False(device.IsMonitored);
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
    public void Equality_IsByUuid()
    {
        var id = Guid.NewGuid();

        Assert.Equal(new Device(id) { Name = "A" }, new Device(id) { Name = "B" });
        Assert.NotEqual(new Device(id), new Device(Guid.NewGuid()));
    }

    [Fact]
    public void Rssi_RaisesPropertyChanged_OnlyWhenItChanges()
    {
        var device = new Device(Guid.NewGuid()) { Rssi = -60 };
        var raised = new List<string?>();
        device.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        device.Rssi = -60;
        device.Rssi = -61;

        Assert.Equal(new[] { nameof(Device.Rssi) }, raised);
    }
}
