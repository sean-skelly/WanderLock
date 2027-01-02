namespace WanderLock.Test.Services;

/// <summary>
/// When <see cref="BleService"/> listens only to the maker of the chosen devices, and when to everything.
/// </summary>
public sealed class BleServiceMakerTests : IDisposable
{
    private const ushort Apple = 0x004C;
    private const ushort Samsung = 0x0075;
    private const ulong PhoneAddress = 0x001122334455;
    private const ulong WatchAddress = 0x123456789ABC;

    private static readonly Guid Phone = BleService.CreateDeviceGuid("00:11:22:33:44:55");
    private static readonly Guid Watch = BleService.CreateDeviceGuid("12:34:56:78:9A:BC");

    private TimeSpan _now = TimeSpan.FromSeconds(1000);
    private readonly FakeAdvertisementSource _source = new();
    private readonly List<string> _normal = [];
    private readonly List<string> _detailed = [];
    private readonly BleService _ble;

    public BleServiceMakerTests()
    {
        var log = new Mock<ILog>();
        log.Setup(l => l.Write(It.IsAny<LogDetail>(), It.IsAny<string>()))
            .Callback((LogDetail detail, string line) => (detail == LogDetail.Normal ? _normal : _detailed).Add(line));
        _ble = new BleService(_source, log.Object, () => _now);
        _ble.StartWatching();
    }

    public void Dispose() => _ble.Dispose();

    private static Dictionary<ushort, byte[]>? From(ushort? maker) => maker is { } id ? new() { [id] = [0x10] } : null;

    /// <summary>One signal a second, each followed by the app's once-a-second step.</summary>
    private void Hear(int signals, ulong address = PhoneAddress, ushort? maker = Apple)
    {
        for (var i = 0; i < signals; i++)
        {
            _source.Advertise(address, -60, manufacturerData: From(maker));
            Pass(1);
        }
    }

    private void Pass(int seconds)
    {
        for (var i = 0; i < seconds; i++)
        {
            _now += TimeSpan.FromSeconds(1);
            _ble.Tick();
        }
    }

    [Fact]
    public void OnceTheMakerOfTheChosenDeviceIsKnown_OnlyThatOneIsListenedTo()
    {
        _ble.SetMonitoredDevices([Phone]);

        Hear(MakerFilter.SignalsNeeded - 1);
        Assert.Null(_source.Maker);

        Hear(1);
        Assert.Equal(Apple, _source.Maker);
    }

    [Fact]
    public void WithoutAChosenDevice_EverythingIsListenedTo()
    {
        Hear(60);

        Assert.Null(_source.Maker);
        Assert.Equal(0, _source.MakerRequests);
    }

    [Fact]
    public void ADeviceThatDoesNotSayItsMaker_KeepsEverythingListenedTo()
    {
        _ble.SetMonitoredDevices([Phone]);

        Hear(60, maker: null);

        Assert.Null(_source.Maker);
    }

    [Fact]
    public void ADeviceThatOftenLeavesItsMakerOut_KeepsEverythingListenedTo()
    {
        _ble.SetMonitoredDevices([Phone]);

        for (var i = 0; i < 20; i++)
        {
            Hear(4);
            Hear(1, maker: null);
        }

        Assert.Null(_source.Maker);
    }

    [Fact]
    public void ADeviceThatRarelyLeavesItsMakerOut_IsStillKnownByIt()
    {
        _ble.SetMonitoredDevices([Phone]);

        Hear(1, maker: null);
        Hear(MakerFilter.SignalsNeeded);

        Assert.Equal(Apple, _source.Maker);
    }

    [Fact]
    public void SeveralDevicesOfOneMaker_AreAllHeardFirst()
    {
        _ble.SetMonitoredDevices([Phone, Watch]);

        Hear(30);
        Assert.Null(_source.Maker);

        for (var i = 0; i < MakerFilter.SignalsNeeded; i++)
        {
            Hear(1);
            Hear(1, WatchAddress);
        }
        Assert.Equal(Apple, _source.Maker);
    }

    [Fact]
    public void DevicesOfDifferentMakers_KeepEverythingListenedTo()
    {
        _ble.SetMonitoredDevices([Phone, Watch]);

        for (var i = 0; i < 40; i++)
        {
            Hear(1);
            Hear(1, WatchAddress, Samsung);
        }

        Assert.Null(_source.Maker);
    }

    [Fact]
    public void AnotherDeviceChosen_IsListenedForAmongEverything()
    {
        _ble.SetMonitoredDevices([Phone]);
        Hear(30);

        _ble.SetMonitoredDevices([Phone, Watch]);
        Hear(1);

        Assert.Null(_source.Maker);
    }

    [Fact]
    public void AQuietDevice_IsListenedForAmongEverything_UntilItIsKnownAgain()
    {
        _ble.SetMonitoredDevices([Phone]);
        Hear(30);

        Pass((int)MakerFilter.QuietAfter.TotalSeconds - 1);
        Assert.Equal(Apple, _source.Maker);
        Pass(2);
        Assert.Null(_source.Maker);

        Hear(MakerFilter.SignalsNeeded - 1);
        Assert.Null(_source.Maker);
        Hear(1);
        Assert.Equal(Apple, _source.Maker);
    }

    [Fact]
    public void TheNoSignalValue_IsNotHearingTheDevice()
    {
        _ble.SetMonitoredDevices([Phone]);
        Hear(30);

        for (var i = 0; i < 20; i++)
        {
            _source.Advertise(PhoneAddress, -127, manufacturerData: From(Apple));
            Pass(1);
        }

        Assert.Null(_source.Maker);
    }

    [Fact]
    public void AskingForAllDevices_ListensToEverythingAtOnce_AndForAWhile()
    {
        _ble.SetMonitoredDevices([Phone]);
        Hear(30);

        _ble.ListenToAllForNow();
        Assert.Null(_source.Maker);

        Hear((int)BleService.DiscoveryWindow.TotalSeconds - 1);
        Assert.Null(_source.Maker);
        Hear(2);
        Assert.Equal(Apple, _source.Maker);
    }

    [Fact]
    public void ADeviceFollowedByName_IsKnownByItsMakerToo_AndLookedForAmongEverything()
    {
        using var ble = new BleService(_source2, NoLog.Instance, () => _now, new NameReader("MyPhone"));
        var followed = new FollowedIdentity("MyPhone", Apple);
        ble.SetFollowedDevices([followed]);
        ble.SetMonitoredDevices([followed.Id]);
        ble.StartWatching();

        void hear(ulong address, int signals)
        {
            for (var i = 0; i < signals; i++)
            {
                _source2.Advertise(address, -60, manufacturerData: From(Apple), addressType: BleAddressType.Random);
                _now += TimeSpan.FromSeconds(1);
                ble.Tick();
            }
        }

        hear(0x5A1122334401, MakerFilter.SignalsNeeded + 5);
        Assert.Equal(Apple, _source2.Maker);

        // Its address changed: the new one isn't known until its name was read.
        for (var i = 0; i <= MakerFilter.QuietAfter.TotalSeconds; i++)
        {
            _now += TimeSpan.FromSeconds(1);
            ble.Tick();
        }
        Assert.Null(_source2.Maker);

        hear(0x5A1122334402, MakerFilter.SignalsNeeded + 15);
        Assert.Equal(Apple, _source2.Maker);
    }

    private readonly FakeAdvertisementSource _source2 = new();

    private sealed class NameReader(string name) : IDeviceNameReader
    {
        public Task<DeviceNameRead?> ReadNameAsync(BleSender device, bool includeModel, CancellationToken token) =>
            Task.FromResult<DeviceNameRead?>(new DeviceNameRead(name));
    }

    [Fact]
    public void ASourceThatCannotChange_IsAskedAgain()
    {
        _ble.SetMonitoredDevices([Phone]);
        _source.CanChangeMaker = false;
        Hear(MakerFilter.SignalsNeeded + 3);
        Assert.Null(_source.Maker);
        Assert.True(_source.MakerRequests > 1);

        _source.CanChangeMaker = true;
        Hear(1);
        Assert.Equal(Apple, _source.Maker);

        var requests = _source.MakerRequests;
        Hear(5);
        Assert.Equal(requests, _source.MakerRequests); // nothing to change
    }

    private const string OneMaker = "Listening to devices of the chosen device's maker only: it is known well enough";

    [Fact]
    public void EachChange_SaysWhy_WithDetailed()
    {
        _ble.SetMonitoredDevices([Phone]);
        Hear(30);
        Pass((int)MakerFilter.QuietAfter.TotalSeconds + 1);
        Hear(30);
        _ble.ListenToAllForNow();
        Hear((int)BleService.DiscoveryWindow.TotalSeconds + 1);
        _ble.SetMonitoredDevices([Phone, Watch]);
        Hear(1);

        Assert.Equal([
            OneMaker,
            "Listening to all devices: a chosen device went quiet",
            OneMaker,
            "Listening to all devices: the devices nearby are shown",
            OneMaker,
            "Listening to all devices: a chosen device isn't known well enough yet"], _detailed);
        Assert.Empty(_normal);
    }

    [Fact]
    public void OtherReasonsToListenToEverything_AreNamedToo()
    {
        _ble.SetMonitoredDevices([Phone]);
        Hear(30);
        Hear(10, maker: null);
        Assert.Equal("Listening to all devices: a chosen device often doesn't say its maker", _detailed[^1]);

        _ble.SetMonitoredDevices([Watch]);
        Hear(30, WatchAddress);
        _ble.SetMonitoredDevices([]);
        Pass(1);
        Assert.Equal("Listening to all devices: no device is chosen", _detailed[^1]);
    }

    [Fact]
    public void AnotherMakerAmongTheChosenDevices_IsNamed()
    {
        _ble.SetMonitoredDevices([Phone]);
        Hear(30);
        _ble.ListenToAllForNow(); // otherwise the other one isn't heard at all
        _ble.SetMonitoredDevices([Phone, Watch]);
        for (var i = 0; i < 20; i++)
        {
            Hear(1);
            Hear(1, WatchAddress, Samsung);
        }
        _ble.SetMonitoredDevices([Phone]);
        Hear(1);
        Assert.Equal(OneMaker, _detailed[^1]);

        _ble.SetMonitoredDevices([Phone, Watch]);
        Hear(1);

        Assert.Equal("Listening to all devices: the chosen devices have different makers", _detailed[^1]);
    }

    [Fact]
    public void AChangeThatFails_IsLoggedOnce_UntilOneWorks()
    {
        const string failed = "Couldn't change which devices Bluetooth listens to (still all devices); trying again every second";
        _ble.SetMonitoredDevices([Phone]);
        _source.CanChangeMaker = false;
        Hear(MakerFilter.SignalsNeeded + 10);
        Assert.Equal([failed], _normal);

        _source.CanChangeMaker = true;
        Hear(1);
        Assert.Equal([failed], _normal);
        Assert.Equal([OneMaker], _detailed);

        _source.CanChangeMaker = false;
        Pass((int)MakerFilter.QuietAfter.TotalSeconds + 5);
        Assert.Equal([failed, "Couldn't change which devices Bluetooth listens to (still one maker's); trying again every second"], _normal);
    }

    [Fact]
    public void AnotherErrorWhileBluetoothDoesNotWork_IsLogged_EachOnce()
    {
        _source.Fail("RadioNotAvailable");
        foreach (var error in new[] { "RadioNotAvailable", "no radio", "RadioNotAvailable", "no radio" })
        {
            _source.StartException = new InvalidOperationException(error);
            Pass((int)BleService.RetryInterval.TotalSeconds);
        }
        Assert.Equal(["Bluetooth still doesn't work, now because of: no radio"], _normal);

        _source.StartException = null;
        Pass(5);
        _source.Fail("no radio"); // news again, but for the host to log
        Assert.Single(_normal);
    }

    [Fact]
    public void AfterBluetoothStoppedWorking_EverythingIsListenedToAgain()
    {
        _ble.SetMonitoredDevices([Phone]);
        Hear(30);

        _source.Fail("RadioNotAvailable");
        Pass(6);

        Assert.True(_ble.IsBluetoothAvailable);
        Assert.Null(_source.Maker);
        Hear(MakerFilter.SignalsNeeded);
        Assert.Equal(Apple, _source.Maker);
    }

    [Fact]
    public void Changing_IsNeitherALostSignalNorAProblem()
    {
        var changes = 0;
        _ble.BluetoothAvailabilityChanged += (_, _) => changes++;
        _ble.SetMonitoredDevices([Phone]);

        Hear(30);
        _ble.ListenToAllForNow();

        Assert.Equal(0, changes);
        Assert.Equal(1, _source.StartCount);
        Assert.Equal(0, _source.StopCount);
    }

    [Fact]
    public void TheSimulatedDevices_AreAlwaysAllThere()
    {
        IAdvertisementSource source = new SimulatedAdvertisementSource();

        Assert.False(source.ListenOnlyTo(Apple));
    }
}
