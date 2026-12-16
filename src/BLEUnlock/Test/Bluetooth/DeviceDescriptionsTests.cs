namespace BLEUnlock.Test.Bluetooth;

/// <summary>
/// What kind of device an advertisement comes from, for devices without a name: Apple's data types, well-known
/// services, and the maker's company ID. No connection needed.
/// </summary>
public class DeviceDescriptionsTests
{
    private static BleAdvertisement Ad(IReadOnlyDictionary<ushort, byte[]>? makers = null, params ushort[] services) =>
        new(0x5A1122334401, "", -50,
            services.Length == 0 ? null : services.Select(DeviceDescriptions.ServiceUuid).ToList(),
            makers, BleAddressType.Random);

    private static Dictionary<ushort, byte[]> Apple(params byte[] data) => new() { [DeviceNaming.AppleCompanyId] = data };

    [Theory]
    [InlineData(0x10, DeviceKind.AppleNearby)]     // Nearby Info: iPhone, iPad, Mac, Watch
    [InlineData(0x0C, DeviceKind.AppleNearby)]     // Handoff
    [InlineData(0x07, DeviceKind.AppleAudio)]      // Proximity Pairing: AirPods, Beats
    [InlineData(0x09, DeviceKind.AppleAirPlay)]    // AirPlay Target
    [InlineData(0x12, DeviceKind.FindMy)]          // Find My
    public void AppleDataTypes_TellTheKindOfDevice(byte type, DeviceKind kind)
    {
        Assert.Equal(new DeviceDescription(kind), Ad(Apple(type, 0x02, 0x00, 0x00)).Describe());
    }

    [Fact]
    public void TheMoreTellingAppleType_Wins()
    {
        // Handoff first, then Proximity Pairing: these are AirPods.
        Assert.Equal(DeviceKind.AppleAudio,
            Ad(Apple(0x0C, 0x01, 0x00, 0x07, 0x01, 0x00)).Describe()!.Kind);
    }

    [Fact]
    public void OtherAppleData_SaysApple()
    {
        Assert.Equal(new DeviceDescription(DeviceKind.Maker, "Apple"), Ad(Apple(0x05, 0x01, 0x00)).Describe());
        Assert.Equal(new DeviceDescription(DeviceKind.Maker, "Apple"), Ad(Apple()).Describe());
    }

    [Theory]
    [InlineData(0x0006, "Microsoft")]
    [InlineData(0x0075, "Samsung")]
    [InlineData(0x00E0, "Google")]
    [InlineData(0x0087, "Garmin")]
    public void KnownMakers_AreNamed(ushort company, string maker)
    {
        Assert.Equal(new DeviceDescription(DeviceKind.Maker, maker),
            Ad(new Dictionary<ushort, byte[]> { [company] = [1, 2, 3] }).Describe());
    }

    [Theory]
    [InlineData((ushort)0xFE2C, DeviceKind.FastPair)]
    [InlineData((ushort)0xFEED, DeviceKind.Tile)]
    [InlineData((ushort)0xFEEC, DeviceKind.Tile)]
    [InlineData((ushort)0x180D, DeviceKind.HeartRate)]
    [InlineData((ushort)0x1812, DeviceKind.InputDevice)]
    public void WellKnownServices_TellTheKindOfDevice(ushort service, DeviceKind kind)
    {
        Assert.Equal(new DeviceDescription(kind), Ad(null, service).Describe());
    }

    [Fact]
    public void AServiceSaysMoreThanTheMaker()
    {
        var sonyHeadphones = Ad(new Dictionary<ushort, byte[]> { [0x012D] = [1] }, 0xFE2C);

        Assert.Equal(DeviceKind.FastPair, sonyHeadphones.Describe()!.Kind);
    }

    [Fact]
    public void NothingKnown_IsNull()
    {
        Assert.Null(Ad().Describe());
        Assert.Null(Ad(new Dictionary<ushort, byte[]> { [0x7FFF] = [1] }, 0x1234).Describe());
    }
}
