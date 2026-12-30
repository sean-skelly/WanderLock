namespace WanderLock.Test.Services;

/// <summary>
/// The Detailed log lines that tell why Identify Nearby Devices was grey: when it becomes available or unavailable.
/// </summary>
public sealed class IdentifyLogTests : IDisposable
{
    private const ulong A = 0x5A1122334401;
    private const ulong B = 0x5A1122334402;

    private TimeSpan _now = TimeSpan.FromSeconds(1000);
    private readonly FakeAdvertisementSource _source = new();
    private readonly FakeNameReader _reader = new();
    private readonly BleService _ble;
    private readonly NearbyIdentifier _identifier;
    private readonly Settings _settings = new() { MinimumRssi = -60, LogDetail = LogDetail.Detailed };
    private readonly List<string> _lines = [];
    private readonly IdentifyLog _identify;

    public IdentifyLogTests()
    {
        var log = new Mock<ILog>();
        log.Setup(l => l.Write(LogDetail.Detailed, It.IsAny<string>())).Callback((LogDetail _, string line) => _lines.Add(line));
        _ble = new BleService(_source, NoLog.Instance, () => _now, _reader);
        _ble.StartWatching();
        _identifier = new NearbyIdentifier(_ble);
        _identify = new IdentifyLog(log.Object, _identifier, () => _settings, () => _now);
    }

    public void Dispose() => _ble.Dispose();

    private void Hear(ulong address, int rssi) => _source.Advertise(address, rssi, "", addressType: BleAddressType.Random,
        isConnectable: true, manufacturerData: new Dictionary<ushort, byte[]> { [DeviceNaming.AppleCompanyId] = [0x10, 0x01, 0x00] });

    private void Tick(int seconds = 1)
    {
        for (var i = 0; i < seconds; i++)
        {
            _now += TimeSpan.FromSeconds(1);
            _identify.Tick();
        }
    }

    [Fact]
    public void EachChange_IsWrittenOnce_WithTheNumberOfDevices()
    {
        Tick(20);
        Hear(A, -50);
        Hear(B, -50);
        Tick(20);
        Tick(20); // not heard for more than 30 seconds: no longer nearby

        Assert.Equal([
            "Identify unavailable: no devices to ask",
            "Identify available: 2 devices to ask",
            "Identify unavailable: no devices to ask"], _lines);
    }

    [Fact]
    public void DevicesBelowTheMinimum_AreCounted_AsTheyAreWhyItIsUnavailable()
    {
        Hear(A, -70);
        Tick();
        _settings.MinimumRssi = -80;
        Tick(10);

        Assert.Equal([
            "Identify unavailable: no devices to ask, 1 weaker than the minimum of -60 dBm",
            "Identify available: 1 device to ask"], _lines);
    }

    [Fact]
    public void ASignalAroundTheMinimum_WritesAtMostOneLineInTenSeconds()
    {
        for (var i = 0; i < 60; i++)
        {
            Hear(A, i % 2 == 0 ? -59 : -61);
            Tick();
        }

        Assert.InRange(_lines.Count, 2, 6);
    }

    [Fact]
    public async Task WhileAsking_NothingIsWritten_ThenWhatIsLeft()
    {
        Hear(A, -50);
        Tick();
        _identifier.Start(_settings.MinimumRssi);
        Tick(20);
        Assert.Single(_lines);

        _reader.Complete(A, "Mac", "Mac16,11");
        await _identifier.Running;
        Tick();

        Assert.Equal(["Identify available: 1 device to ask", "Identify unavailable: no devices to ask"], _lines);
    }

    [Theory]
    [InlineData(LogDetail.Off)]
    [InlineData(LogDetail.Normal)]
    public void ItLooksOnlyWhileTheLogIsDetailed_AndThenSaysHowItStands(LogDetail less)
    {
        _settings.LogDetail = less;
        Hear(A, -50);
        Tick(5);
        Assert.Empty(_lines);

        _settings.LogDetail = LogDetail.Detailed;
        Tick();
        _settings.LogDetail = less;
        Tick();
        _settings.LogDetail = LogDetail.Detailed;
        Tick();

        Assert.Equal(["Identify available: 1 device to ask", "Identify available: 1 device to ask"], _lines);
    }

    [Fact]
    public void Constructor_RequiresItsParts()
    {
        Assert.Throws<ArgumentNullException>(() => new IdentifyLog(null!, _identifier, () => _settings, () => _now));
        Assert.Throws<ArgumentNullException>(() => new IdentifyLog(NoLog.Instance, null!, () => _settings, () => _now));
        Assert.Throws<ArgumentNullException>(() => new IdentifyLog(NoLog.Instance, _identifier, null!, () => _now));
        Assert.Throws<ArgumentNullException>(() => new IdentifyLog(NoLog.Instance, _identifier, () => _settings, null!));
    }
}
