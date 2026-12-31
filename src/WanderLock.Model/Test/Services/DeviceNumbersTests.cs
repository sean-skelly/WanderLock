namespace WanderLock.Test.Services;

/// <summary>What the log calls a device, so that no name or address gets into it.</summary>
public class DeviceNumbersTests
{
    private readonly DeviceNumbers _devices = new();

    [Fact]
    public void Devices_AreNumbered_InTheOrderTheyAreFirstMentioned()
    {
        var phone = Guid.NewGuid();
        var tag = Guid.NewGuid();

        Assert.Equal("device 1", _devices.Of(phone));
        Assert.Equal("device 2", _devices.Of(tag));
        Assert.Equal("device 1", _devices.Of(phone));
    }

    [Fact]
    public void WithoutADevice_ItSaysSo_AndUsesNoNumber()
    {
        Assert.Equal("no device", _devices.Of(null));
        Assert.Equal("device 1", _devices.Of(Guid.NewGuid()));
    }
}
