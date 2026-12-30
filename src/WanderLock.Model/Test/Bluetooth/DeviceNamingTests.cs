namespace WanderLock.Test.Bluetooth;

/// <summary>
/// Device naming rules ported from macOS BLE.swift (Device.looksLikeTemporaryBroadcastName and the iBeacon
/// label in currentResolvedName).
/// </summary>
public class DeviceNamingTests
{
    [Theory]
    [InlineData("N/A", true)]
    [InlineData("a1/b2/c3/d4e5", true)]          // 12+ characters with '/' and no space
    [InlineData("aB3dE5fG7hJ9kL1m", true)]       // 16+ simple characters mixing case or digits
    [InlineData("0123456789abcdef", true)]
    [InlineData("iPhone", false)]
    [InlineData("Alex's iPhone", false)]
    [InlineData("Living room speaker", false)]   // has spaces
    [InlineData("ALLUPPERCASELETTERS", false)]   // no mix
    [InlineData("aB3dE5fG7hJ9kL1", false)]       // 15 characters
    [InlineData("a1/b2 c3/d4e5f6", false)]       // '/' but has a space, and not simple
    public void LooksLikeTemporaryName(string name, bool expected)
    {
        Assert.Equal(expected, DeviceNaming.LooksLikeTemporaryName(name));
    }

    /// <summary>Apple manufacturer data for an iBeacon, without the company ID (as Windows reports it).</summary>
    private static byte[] IBeacon(ushort major, ushort minor, sbyte txPower)
    {
        var data = new byte[23];
        data[0] = 0x02;
        data[1] = 0x15;
        // 16-byte proximity UUID left as zeros
        data[18] = (byte)(major >> 8);
        data[19] = (byte)major;
        data[20] = (byte)(minor >> 8);
        data[21] = (byte)minor;
        data[22] = (byte)txPower;
        return data;
    }

    [Theory]
    [InlineData(-59, "iBeacon [1, 2] 1.0m")]     // measured power at 1 m
    [InlineData(-79, "iBeacon [1, 2] 10.0m")]    // 20 dB weaker: ten times farther
    [InlineData(-65, "iBeacon [1, 2] 2.0m")]
    public void IBeaconLabel_HasMajorMinorAndEstimatedDistance(int rssi, string expected)
    {
        Assert.Equal(expected, DeviceNaming.IBeaconLabel(IBeacon(1, 2, -59), rssi));
    }

    [Theory]
    [InlineData("iPhone")]
    [InlineData("iPad")]
    [InlineData("Mac")]
    [InlineData("Apple Watch")]
    [InlineData("iphone")]
    [InlineData(" iPhone ")]
    [InlineData("")]
    public void DefaultNames_AreRecognised(string name)
    {
        Assert.True(DeviceNaming.IsDefaultName(name));
    }

    [Theory]
    [InlineData("MyPhone")]
    [InlineData("Alex's iPhone")]
    [InlineData("Galaxy S24")]
    public void ChosenNames_AreNotDefaults(string name)
    {
        Assert.False(DeviceNaming.IsDefaultName(name));
    }

    [Fact]
    public void IBeaconLabel_ReadsMajorAndMinorBigEndian()
    {
        Assert.StartsWith("iBeacon [4660, 43981]", DeviceNaming.IBeaconLabel(IBeacon(0x1234, 0xABCD, -59), -59));
    }

    [Fact]
    public void IBeaconLabel_IsNull_ForOtherAppleData()
    {
        var other = IBeacon(1, 2, -59);
        other[0] = 0x10; // Nearby Info, not an iBeacon

        Assert.Null(DeviceNaming.IBeaconLabel(other, -59));
        Assert.Null(DeviceNaming.IBeaconLabel([0x02, 0x15, 0x00], -59)); // too short
    }
}
