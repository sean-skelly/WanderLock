namespace BLEUnlock.Test.Services;

/// <summary>
/// Asking nearby devices for their name and model on request (PLAN §2 "Identify Nearby Devices"): which are asked, one at a time, and what
/// becomes of the answers.
/// </summary>
public sealed class NearbyIdentifierTests : IDisposable
{
    // Resolvable private addresses (top bits 01), as Apple devices advertise from.
    private const ulong A = 0x5A1122334401;
    private const ulong B = 0x5A1122334402;
    private const ulong C = 0x5A1122334403;
    private static readonly byte[] Nearby = [0x10, 0x01, 0x00];

    private TimeSpan _now = TimeSpan.FromSeconds(1000);
    private readonly FakeAdvertisementSource _source = new();
    private readonly FakeNameReader _reader = new();
    private readonly BleService _ble;
    private readonly NearbyIdentifier _identifier;

    public NearbyIdentifierTests()
    {
        _ble = new BleService(_source, NoLog.Instance, () => _now, _reader);
        _ble.StartWatching();
        _identifier = new NearbyIdentifier(_ble);
    }

    public void Dispose() => _ble.Dispose();

    private void Hear(ulong address, int rssi = -40, string name = "", byte[]? apple = null, bool isConnectable = true,
        BleAddressType type = BleAddressType.Random) =>
        _source.Advertise(address, rssi, name, addressType: type, isConnectable: isConnectable,
            manufacturerData: new Dictionary<ushort, byte[]> { [DeviceNaming.AppleCompanyId] = apple ?? Nearby });

    private Device Device(ulong address) =>
        _ble.GetNearbyDevices().Single(d => d.Address == DeviceIdentity.FormatAddress(address));

    [Fact]
    public async Task AsksOneAtATime_StrongestFirst_AndTellsHowFarItIs()
    {
        Hear(A, -60);
        Hear(B, -40);

        _identifier.Start(null);
        Assert.Equal([B], _reader.Calls);
        Assert.Equal((true, 1, 2), (_identifier.IsRunning, _identifier.Position, _identifier.Total));

        _reader.Complete(B, "Mac", "Mac16,11");
        Assert.Equal([B, A], _reader.Calls);
        Assert.Equal(2, _identifier.Position);

        _reader.Complete(A, "iPhone", "iPhone14,5");
        await _identifier.Running;
        Assert.False(_identifier.IsRunning);
        Assert.Equal(("Mac", "Mac16,11", true), (Device(B).Name, Device(B).Model, Device(B).IsIdentified));
        Assert.Equal([true, true], _reader.ModelRequested);
    }

    [Fact]
    public void OnlyDevicesThatNeedIt_AreAsked()
    {
        Hear(0x5A1122334404, name: "Speaker");
        Hear(0x5A1122334405, apple: [0x07, 0x01, 0x00]);  // AirPods
        Hear(0x5A1122334406, isConnectable: false);
        _source.Advertise(0x5A1122334408, -40, addressType: BleAddressType.Random); // nothing known
        Hear(C);
        _ble.SetMonitoredDevices([DeviceIdentity.IdFor(DeviceIdentity.FormatAddress(C))]);

        Assert.False(_identifier.CanStart(null));
        _identifier.Start(null);

        Assert.Empty(_reader.Calls);
        Assert.False(_identifier.IsRunning);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(-90, true)]
    [InlineData(-85, true)]
    [InlineData(-80, false)]
    public void AsWeakAsTheUserLists_IsAsked(int? minimum, bool asked)
    {
        Hear(A, -85);

        Assert.Equal(asked, _identifier.CanStart(minimum));
    }

    [Fact]
    public async Task AnIdentifiedDevice_IsNotAskedAgain_ButOneThatDidNotAnswerCanBe()
    {
        Hear(A, -40);
        Hear(B, -50);
        _identifier.Start(null);
        _reader.Complete(A, "Mac", "Mac16,11");
        _reader.Complete(B, null);
        await _identifier.Running;

        _identifier.Start(null);

        Assert.Equal([A, B, B], _reader.Calls);
        Assert.Equal("", Device(B).Name);
    }

    [Fact]
    public async Task Stop_EndsTheReadToo_AndAsksNoMore_ButKeepsTheAnswers()
    {
        Hear(A, -40);
        Hear(B, -50);
        Hear(C, -60);
        _identifier.Start(null);
        _reader.Complete(A, "Mac", "Mac16,11");

        _identifier.Stop();
        await _identifier.Running;

        Assert.False(_identifier.IsRunning);
        Assert.Equal([A, B], _reader.Calls);
        Assert.True(Device(A).IsIdentified);
        Assert.True(_identifier.CanStart(null));
    }

    [Fact]
    public void ASecondStart_WhileRunning_DoesNothing()
    {
        Hear(A);
        _identifier.Start(null);
        _identifier.Start(null);

        Assert.False(_identifier.CanStart(null));
        Assert.Single(_reader.Calls);
    }

    [Fact]
    public async Task TheDetails_AreKeptWhileTheAddressIsHeard_AndForgottenAfterTenMinutesOfSilence()
    {
        Hear(A);
        _identifier.Start(null);
        _reader.Complete(A, "Mac", "Mac16,11");
        await _identifier.Running;

        _now += NameFollower.ForgetAfter;
        Hear(A);
        Assert.Equal("Mac", Device(A).Name);

        _now += NameFollower.ForgetAfter + TimeSpan.FromSeconds(1);
        Hear(A);
        Assert.Equal(("", false, true), (Device(A).Name, Device(A).IsIdentified, Device(A).CanIdentify));
    }

    [Fact]
    public void ANewAddress_StartsWithoutDetails()
    {
        Hear(A);
        _identifier.Start(null);
        _reader.Complete(A, "Mac", "Mac16,11");

        Hear(B);

        Assert.Equal(("", true), (Device(B).Name, Device(B).CanIdentify));
    }

    [Fact]
    public void ADeviceWithAFixedAddress_IsAskedAtIt()
    {
        Hear(A, type: BleAddressType.Public);
        _identifier.Start(null);

        Assert.Equal([BleAddressType.Public], _reader.Types);
    }

    [Fact]
    public async Task ADeviceThatGivesOnlyItsModel_IsNamedAfterIt()
    {
        Hear(A);
        _identifier.Start(null);
        _reader.Complete(A, "", "Mac16,11");
        await _identifier.Running;

        Assert.Equal("Mac mini (M4 Pro, 2024)", Device(A).Name);
    }

    [Fact]
    public void WithoutAWayToReadNames_NothingCanBeAsked()
    {
        var source = new FakeAdvertisementSource();
        using var ble = new BleService(source, NoLog.Instance, () => _now);
        ble.StartWatching();
        source.Advertise(A, -40, addressType: BleAddressType.Random,
            manufacturerData: new Dictionary<ushort, byte[]> { [DeviceNaming.AppleCompanyId] = Nearby });

        Assert.False(new NearbyIdentifier(ble).CanStart(null));
    }
}
