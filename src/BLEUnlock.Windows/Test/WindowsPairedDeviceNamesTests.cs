namespace BLEUnlock.Windows.Test;

/// <summary>
/// What <see cref="WindowsPairedDeviceNames"/> makes of the paired devices Windows lists. Watching that list needs
/// real Bluetooth, so these test the conversion.
/// </summary>
public class WindowsPairedDeviceNamesTests
{
    [Fact]
    public void EachPairedDevice_IsNamedByItsAddress()
    {
        var names = WindowsPairedDeviceNames.ByAddress([("8c:c2:00:11:22:33", "Alex's iPhone"), ("c0:11:22:33:44:55", "Watch")]);

        Assert.Equal(2, names.Count);
        Assert.Equal("Alex's iPhone", names[0x8CC200112233UL]);
        Assert.Equal("Watch", names[0xC01122334455UL]);
    }

    [Theory]
    [InlineData("8c:c2:00:11:22:33", "")]
    [InlineData("8c:c2:00:11:22:33", "  ")]
    [InlineData("8c:c2:00:11:22:33", "Bluetooth 8c:c2:00:11:22:33")] // Windows' stand-in for a name it doesn't know
    [InlineData("", "Alex's iPhone")]
    [InlineData("not an address", "Alex's iPhone")]
    public void ADeviceWithoutAUsableNameOrAddress_IsLeftOut(string address, string name)
    {
        Assert.Empty(WindowsPairedDeviceNames.ByAddress([(address, name)]));
    }

    [Fact]
    public void AnAddressListedTwice_KeepsTheLastName()
    {
        var names = WindowsPairedDeviceNames.ByAddress([("8c:c2:00:11:22:33", "Old"), ("8C:C2:00:11:22:33", "New")]);

        Assert.Equal("New", Assert.Single(names).Value);
    }
}
