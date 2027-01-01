namespace WanderLock.ViewModel.Test;

/// <summary>
/// What the Devices submenu (<see cref="DeviceMenu"/>) lists, and how devices are named, through the whole menu.
/// <see cref="DeviceMenuTests"/> tests what its entries do.
/// </summary>
public sealed class DeviceMenuListTests : TrayMenuTestBase
{
    [Fact]
    public void Devices_StartWithThePairingHint_WhichOpensBluetoothSettings()
    {
        var children = Menu("Devices").Children;

        Assert.Equal("Pair to stabilize random address tracking →", children[0].Text);
        Assert.True(children[0].IsEnabled);
        Assert.True(children[1].IsSeparator);

        children[0].Invoke();
        _host.Verify(h => h.OpenBluetoothSettings(), Times.Once());
    }

    [Fact]
    public void DeviceEntries_AreListEntriesKeyedByDevice()
    {
        var unknown = Guid.NewGuid();
        _devices.SetMonitoring(unknown, true, out _);

        var devices = DeviceItems();

        Assert.All(devices, d => Assert.True(d.IsListEntry));
        Assert.Equal($"device:{unknown}", devices[0].Key);
        Assert.Equal($"device:{SimulatedPhone}", devices[1].Key);
        Assert.False(Menu("When Away").IsListEntry);
    }

    [Fact]
    public void AMonitoredDeviceSilentForTenSeconds_ShowsNoOldSignalInTheList()
    {
        var source = new FakeAdvertisementSource();
        Create(new BleService(source, NoLog.Instance, () => _now));
        source.Advertise(0x001122334455, -50, "Pixel");
        source.Advertise(0x001122334466, -60, "Watch");
        _devices.SetMonitoring(BleService.CreateDeviceGuid("00:11:22:33:44:55"), true, out _);
        _monitor.SetMonitoredDevices(_ble.GetMonitoredUuids()); // the automation host's job in the app

        _now += TimeSpan.FromSeconds(9);
        Assert.Contains(DeviceItems(), i => i.Text == "Pixel  -50 dBm");

        _now += TimeSpan.FromSeconds(1);
        Assert.Contains(DeviceItems(), i => i is { Text: "Pixel (Signal not detected)", IsChecked: true });
        Assert.Contains(DeviceItems(), i => i.Text == "Watch  -60 dBm"); // others are listed for 30 seconds, as before
    }

    [Fact]
    public void Devices_WithRotatingAddresses_AreDimmed()
    {
        var source = new FakeAdvertisementSource();
        Create(new BleService(source, NoLog.Instance, () => _now));
        _ble.StartWatching();

        source.Advertise(0x001122334455UL, -50, name: "Speaker", addressType: BleAddressType.Public);
        source.Advertise(0x4A1122334455UL, -60, addressType: BleAddressType.Random);

        var items = DeviceItems();
        Assert.False(items.Single(i => i.Text.StartsWith("Speaker")).IsDimmed);
        Assert.True(items.Single(i => i.Text.StartsWith("4A:11")).IsDimmed);
        Assert.All(items, i => Assert.True(i.IsEnabled)); // dimmed, but still selectable
    }

    [Fact]
    public void Devices_WithRotatingAddresses_SayWhyTheyAreGrey()
    {
        // Grey alone looks like a disabled entry, and colour shouldn't be the only cue.
        var source = new FakeAdvertisementSource();
        Create(new BleService(source, NoLog.Instance, () => _now));
        _ble.StartWatching();

        source.Advertise(0x001122334455UL, -50, name: "Speaker", addressType: BleAddressType.Public);
        source.Advertise(0x4A1122334455UL, -60, addressType: BleAddressType.Random);

        var items = DeviceItems();
        Assert.Equal("4A:11:22:33:44:55 · changing address  -60 dBm", items.Single(i => i.IsDimmed).Text);
        Assert.Equal("Speaker  -50 dBm", items.Single(i => !i.IsDimmed).Text);
    }

    [Fact]
    public void Devices_WithoutAName_AreDescribed_WithTheEndOfTheirAddress()
    {
        var source = new FakeAdvertisementSource();
        Create(new BleService(source, NoLog.Instance, () => _now));
        _ble.StartWatching();

        source.Advertise(0x5A1122334401UL, -40, addressType: BleAddressType.Random,
            manufacturerData: new Dictionary<ushort, byte[]> { [0x004C] = [0x10, 0x02, 0x00, 0x00] });
        source.Advertise(0x001122334455UL, -55, addressType: BleAddressType.Public,
            manufacturerData: new Dictionary<ushort, byte[]> { [0x0006] = [0x01] });
        source.Advertise(0x0011223344AAUL, -70, addressType: BleAddressType.Public);

        Assert.Equal(
        [
            "Apple iPhone, iPad or Mac (…44:01) · changing address  -40 dBm",
            "Microsoft device (…44:55)  -55 dBm",
            "00:11:22:33:44:AA  -70 dBm",
        ], DeviceItems().Select(i => i.Text));
    }

    [Theory]
    [InlineData(0x07, (ushort)0, "AirPods or Beats")]
    [InlineData(0x09, (ushort)0, "Apple TV, HomePod or Mac")]
    [InlineData(0x12, (ushort)0, "Find My accessory")]
    [InlineData(0, (ushort)0xFE2C, "Fast Pair accessory")]
    [InlineData(0, (ushort)0xFEED, "Tile tracker")]
    [InlineData(0, (ushort)0x180D, "Heart rate monitor")]
    [InlineData(0, (ushort)0x1812, "Keyboard or mouse")]
    public void EachKindOfDevice_IsDescribedByName(byte appleType, ushort service, string kind)
    {
        var source = new FakeAdvertisementSource();
        Create(new BleService(source, NoLog.Instance, () => _now));
        _ble.StartWatching();

        source.Advertise(0x001122334455UL, -55, addressType: BleAddressType.Public,
            services: service == 0 ? null : [DeviceDescriptions.ServiceUuid(service)],
            manufacturerData: appleType == 0 ? null
                : new Dictionary<ushort, byte[]> { [DeviceNaming.AppleCompanyId] = [appleType, 0x01, 0x00] });

        Assert.Equal($"{kind} (…44:55)  -55 dBm", DeviceItems().Single().Text);
    }

    [Theory]
    [InlineData(9, "Windows PC")]
    [InlineData(1, "Xbox")]
    [InlineData(8, "Android device")]
    public void MicrosoftsBeacon_IsDescribedByItsType(byte type, string kind)
    {
        var source = new FakeAdvertisementSource();
        Create(new BleService(source, NoLog.Instance, () => _now));
        _ble.StartWatching();

        source.Advertise(0x5A1122334401UL, -44, addressType: BleAddressType.Random,
            manufacturerData: new Dictionary<ushort, byte[]> { [0x0006] = [0x01, type, 0x20, 0x22] });

        Assert.Equal($"{kind} (…44:01) · changing address  -44 dBm", DeviceItems().Single().Text);
    }

    private static Dictionary<ushort, byte[]> Apple(params byte[] data) => new() { [DeviceNaming.AppleCompanyId] = data };

    /// <summary>What an iPhone sends for Find My: from an address of its own, that changes.</summary>
    private static readonly Dictionary<ushort, byte[]> FindMy = Apple(0x12, 0x02, 0x00, 0x00);

    [Fact]
    public void TheExtraSignalsOfAppleDevices_AreNotListed()
    {
        var source = new FakeAdvertisementSource();
        Create(new BleService(source, NoLog.Instance, () => _now));
        _ble.StartWatching();

        source.Advertise(0xC01122334401UL, -40, addressType: BleAddressType.Random, manufacturerData: FindMy);
        source.Advertise(0x4A1122334402UL, -40, addressType: BleAddressType.Random,
            manufacturerData: Apple(0x09, 0x01, 0x00, 0x16, 0x01, 0x00)); // a Mac's AirPlay
        source.Advertise(0x4A1122334403UL, -40, addressType: BleAddressType.Random, manufacturerData: Apple(0x10, 0x01, 0x00));

        Assert.Equal("Apple iPhone, iPad or Mac (…44:03) · changing address  -40 dBm", DeviceItems().Single().Text);
    }

    [Fact]
    public void AMonitoredFindMySignal_StaysListed_SoItCanBeUnticked()
    {
        var source = new FakeAdvertisementSource();
        Create(new BleService(source, NoLog.Instance, () => _now));
        _ble.StartWatching();
        _ble.SetMonitoredDevices([BleService.CreateDeviceGuid("C0:11:22:33:44:01")]);

        source.Advertise(0xC01122334401UL, -40, addressType: BleAddressType.Random, manufacturerData: FindMy);

        Assert.True(DeviceItems().Single().IsChecked);
    }

    /// <summary>A menu over a source and a reader the test drives, with one Mac sending from two addresses.</summary>
    private (FakeAdvertisementSource Source, FakeNameReader Reader) AMacSendingTwice()
    {
        var source = new FakeAdvertisementSource();
        var reader = new FakeNameReader();
        Create(new BleService(source, NoLog.Instance, () => _now, reader));
        _ble.StartWatching();
        source.Advertise(0x5A1122334401UL, -23, addressType: BleAddressType.Random, manufacturerData: Apple(0x10, 0x01, 0x00));
        source.Advertise(0x5A1122334402UL, -24, addressType: BleAddressType.Random, manufacturerData: Apple(0x10, 0x01, 0x00));
        return (source, reader);
    }

    private TrayMenuItem IdentifyEntry() => Menu("Devices").Children.Single(i => i.Key == "identify");

    [Fact]
    public void IdentifyNearbyDevices_ShowsItsProgress_AndThenOneEntryPerDevice()
    {
        var (_, reader) = AMacSendingTwice();
        Assert.Equal(2, DeviceItems().Count);
        Assert.Equal(("Identify Nearby Devices", true, true), (IdentifyEntry().Text, IdentifyEntry().IsEnabled, IdentifyEntry().StaysOpen));

        IdentifyEntry().Invoke();
        Assert.Equal(("Stop Identifying (1 of 2)", true), (IdentifyEntry().Text, IdentifyEntry().StaysOpen));
        reader.Complete(0x5A1122334401UL, "Mac", "Mac16,11");
        Assert.Equal("Stop Identifying (2 of 2)", IdentifyEntry().Text);
        reader.Complete(0x5A1122334402UL, "Mac", "Mac16,11");

        Assert.Equal("Mac mini (M4 Pro, 2024) · changing address  -23 dBm", DeviceItems().Single().Text);
        Assert.Equal(("Identify Nearby Devices", false), (IdentifyEntry().Text, IdentifyEntry().IsEnabled));
    }

    [Fact]
    public void TheSharedEntry_KeepsItsPlace_WhenTheOtherAddressBecomesStronger()
    {
        var (source, reader) = AMacSendingTwice();
        IdentifyEntry().Invoke();
        reader.Complete(0x5A1122334401UL, "Mac", "Mac16,11");
        reader.Complete(0x5A1122334402UL, "Mac", "Mac16,11");
        var key = DeviceItems().Single().Key;

        source.Advertise(0x5A1122334402UL, -20, addressType: BleAddressType.Random, manufacturerData: Apple(0x10, 0x01, 0x00));

        Assert.Equal((key, "Mac mini (M4 Pro, 2024) · changing address  -20 dBm"), (DeviceItems().Single().Key, DeviceItems().Single().Text));
    }

    [Fact]
    public void LoweringTheMinimum_OffersToIdentifyTheDevicesItBrings()
    {
        var source = new FakeAdvertisementSource();
        Create(new BleService(source, NoLog.Instance, () => _now, new FakeNameReader()));
        _ble.StartWatching();
        _settings.Settings.MinimumRssi = -70;
        source.Advertise(0x5A1122334401UL, -78, addressType: BleAddressType.Random, manufacturerData: Apple(0x10, 0x01, 0x00));
        Assert.Equal((0, false), (DeviceItems().Count, IdentifyEntry().IsEnabled));

        _settings.Settings.MinimumRssi = -80;

        Assert.Equal((1, true), (DeviceItems().Count, IdentifyEntry().IsEnabled));
    }

    [Fact]
    public void Identifying_CanBeStopped()
    {
        var (_, reader) = AMacSendingTwice();
        IdentifyEntry().Invoke();

        IdentifyEntry().Invoke();

        Assert.Equal("Identify Nearby Devices", IdentifyEntry().Text);
        Assert.Single(reader.Calls);
    }

    [Fact]
    public void DifferentModels_AndDevicesWithAFixedAddress_KeepTheirOwnEntries()
    {
        var (source, reader) = AMacSendingTwice();
        source.Advertise(0x001122334455UL, -30, addressType: BleAddressType.Public, manufacturerData: Apple(0x10, 0x01, 0x00));
        IdentifyEntry().Invoke();
        reader.Complete(0x5A1122334401UL, "Mac", "Mac16,11");
        reader.Complete(0x5A1122334402UL, "Mac", "Mac15,3");
        reader.Complete(0x001122334455UL, "Mac", "Mac16,11");

        Assert.Equal(3, DeviceItems().Count);
    }

    [Fact]
    public void AnotherAddressOfAFollowedDevice_IsNotListedBesideIt()
    {
        var (source, reader) = AMacSendingTwice();
        _ble.SetFollowedDevices([new FollowedIdentity("Alex's Mac", 0x004C, "Mac16,11")]);
        _ble.SetMonitoredDevices([DeviceIdentity.IdForName("Alex's Mac")]);
        IdentifyEntry().Invoke();
        reader.Complete(0x5A1122334401UL, "Alex's Mac", "Mac16,11");
        source.Advertise(0x5A1122334401UL, -23, addressType: BleAddressType.Random, manufacturerData: Apple(0x10, 0x01, 0x00));
        reader.Complete(0x5A1122334402UL, "Alex's Mac", "Mac16,11");

        Assert.True(DeviceItems().Single().IsChecked);
    }

    [Fact]
    public void AFollowedDevice_ShowsItsModel()
    {
        var source = new FakeAdvertisementSource();
        var reader = new FakeNameReader();
        Create(new BleService(source, NoLog.Instance, () => _now, reader));
        _ble.StartWatching();
        _ble.SetFollowedDevices([new FollowedIdentity("MyPhone", 0x004C, "iPhone19,3")]);

        source.Advertise(0x5A1122334401UL, -40, addressType: BleAddressType.Random,
            manufacturerData: new Dictionary<ushort, byte[]> { [0x004C] = [0x10, 0x02, 0x00, 0x00] });
        _ble.Tick();
        reader.Complete(0x5A1122334401UL, "MyPhone");
        source.Advertise(0x5A1122334401UL, -41, addressType: BleAddressType.Random,
            manufacturerData: new Dictionary<ushort, byte[]> { [0x004C] = [0x10, 0x02, 0x00, 0x00] });

        Assert.Equal("MyPhone (iPhone 18 Pro Max)  -41 dBm", DeviceItems().Single().Text);
    }

    [Fact]
    public void ADescribedDevice_WithDetails_ShowsItsFullAddress()
    {
        var source = new FakeAdvertisementSource();
        Create(new BleService(source, NoLog.Instance, () => _now));
        _ble.StartWatching();
        _tray.ShowDeviceDetails = true;

        source.Advertise(0x001122334455UL, -55, addressType: BleAddressType.Public,
            manufacturerData: new Dictionary<ushort, byte[]> { [0x0006] = [0x01] });

        var id = DeviceIdentity.IdFor("00:11:22:33:44:55");
        Assert.Equal($"Microsoft device (…44:55) (00:11:22:33:44:55) ({id})  -55 dBm", DeviceItems().Single().Text);
    }

    [Fact]
    public void Devices_ShowDetails_AddsTheAddressAndId()
    {
        _tray.ShowDeviceDetails = true;

        Assert.Equal($"Simulated Phone (00:11:22:33:44:55) ({SimulatedPhone})  -52 dBm", DeviceItems()[0].Text);
    }

    [Fact]
    public void Devices_ShowDetails_ForAMonitoredDeviceNotDetected()
    {
        var unknown = Guid.NewGuid();
        _devices.SetMonitoring(unknown, true, out _);
        _tray.ShowDeviceDetails = true;

        Assert.Equal($"Device {unknown.ToString()[..8]} ({unknown}) (Signal not detected)", DeviceItems()[0].Text);
    }

    [Fact]
    public void Devices_PairedDevice_IsListedByItsPairedName()
    {
        var source = new FakeAdvertisementSource();
        var names = new Dictionary<Guid, string> { [DeviceIdentity.IdFor("00:11:22:33:44:55")] = "Alex's iPhone" };
        var paired = Mock.Of<IPairedDeviceNames>(p => p.Names == names);
        Create(new BleService(source, NoLog.Instance, () => _now, pairedNames: paired));
        _ble.StartWatching();

        source.Advertise(0x001122334455UL, -58, addressType: BleAddressType.Public);

        Assert.Equal("Alex's iPhone  -58 dBm", Assert.Single(DeviceItems()).Text);
    }

    [Fact]
    public void Devices_ListsNearbyDevicesStrongestFirst_WithSignal()
    {
        var devices = DeviceItems();

        Assert.Equal(["Simulated Phone  -52 dBm", "Simulated Watch  -67 dBm", "Simulated Tag  -81 dBm"],
            devices.Select(d => d.Text));
        Assert.All(devices, d => Assert.False(d.IsChecked));
    }

    [Fact]
    public void Devices_ClickTogglesMonitoring_AndSaves()
    {
        MonitorViaMenu("Simulated Watch");

        Assert.True(_ble.IsMonitoring(SimulatedWatch));
        Assert.True(DeviceItems().Single(d => d.Text.StartsWith("Simulated Watch")).IsChecked);
        Assert.Contains(SimulatedWatch.ToString(), _store.Json);

        MonitorViaMenu("Simulated Watch");

        Assert.False(_ble.IsMonitoring(SimulatedWatch));
    }

    [Fact]
    public void Devices_MonitoredButNotNearby_AreListedFirst_AndCanBeRemoved()
    {
        var unknown = Guid.NewGuid();
        _devices.SetMonitoring(unknown, true, out _);

        var first = DeviceItems()[0];

        Assert.Equal($"Device {unknown.ToString()[..8]} (Signal not detected)", first.Text);
        Assert.True(first.IsChecked);

        first.Invoke();
        Assert.False(_ble.IsMonitoring(unknown));
    }

    [Fact]
    public void Devices_ListsOnlyTheStrongest_WhenThereAreMany()
    {
        var source = new FakeAdvertisementSource();
        Create(new BleService(source, NoLog.Instance));
        for (var i = 0; i < DeviceMenu.MaxListedDevices + 5; i++)
            source.Advertise(0x001122334400 + (ulong)i, -40 - i, addressType: BleAddressType.Public);

        var items = DeviceItems();

        Assert.Equal(DeviceMenu.MaxListedDevices, items.Count);
        Assert.EndsWith("-40 dBm", items[0].Text);
        Assert.EndsWith($"{-40 - (DeviceMenu.MaxListedDevices - 1)} dBm", items[^1].Text);
    }

    [Fact]
    public void Devices_Monitored_StayListed_HoweverManyAreStronger()
    {
        var source = new FakeAdvertisementSource();
        Create(new BleService(source, NoLog.Instance));
        for (var i = 0; i < DeviceMenu.MaxListedDevices + 5; i++)
            source.Advertise(0x001122334400 + (ulong)i, -40 - i, addressType: BleAddressType.Public);
        var weakest = BleService.CreateDeviceGuid("00:11:22:33:44:18");
        _devices.SetMonitoring(weakest, true, out _);

        var items = DeviceItems();

        // The limit is for the others; the monitored one keeps its place by strength, and can be unticked.
        Assert.Equal(DeviceMenu.MaxListedDevices, items.Count(i => !i.IsChecked));
        Assert.Equal($"device:{weakest}", items[^1].Key);
        Assert.True(items[^1].IsChecked);
        items[^1].Invoke();
        Assert.False(_ble.IsMonitoring(weakest));
    }

    [Fact]
    public void Devices_NoneNearby_SaysScanning()
    {
        Create(new BleService(new FakeAdvertisementSource(), NoLog.Instance, () => _now));

        var only = Assert.Single(DeviceItems());

        Assert.Equal("Scanning…", only.Text);
        Assert.False(only.IsEnabled);
    }

    [Fact]
    public void MinimumRssi_IsUnderDevices_WithNoMinimumAndLevels()
    {
        var levels = Enumerable.Range(0, 12).Select(i => $"{-40 - 5 * i} dBm");
        Assert.Equal("Minimum RSSI: No Minimum", Minimum().Text); // set by the fixture
        Assert.Same(Menu("Devices").Children[^1].Key, Minimum().Key);
        Assert.Equal(["No Minimum", .. levels], Minimum().Children.Select(i => i.Text));
        Assert.True(Find(Minimum().Children, "No Minimum").IsChecked);

        Find(Minimum().Children, "-70 dBm").Invoke();

        Assert.Equal(-70, _settings.Settings.MinimumRssi);
        Assert.Equal("Minimum RSSI: -70 dBm", Minimum().Text);
        Assert.True(Find(Minimum().Children, "-70 dBm").IsChecked);
        Assert.False(Find(Minimum().Children, "No Minimum").IsChecked);

        Find(Minimum().Children, "No Minimum").Invoke(); // and back

        Assert.Null(_settings.Settings.MinimumRssi);

        TrayMenuItem Minimum() => Submenu("Devices", "Minimum RSSI");
    }

    [Fact]
    public void Devices_WeakerThanTheMinimum_AreLeftOut_UnlessMonitored()
    {
        MonitorViaMenu("Simulated Tag"); // -81 dBm
        Find(Submenu("Devices", "Minimum RSSI").Children, "-60 dBm").Invoke();

        var texts = DeviceItems().Select(d => d.Text).ToList();

        Assert.Contains("Simulated Phone  -52 dBm", texts);   // strong enough
        Assert.DoesNotContain(texts, t => t.StartsWith("Simulated Watch")); // -67: left out
        Assert.Contains("Simulated Tag  -81 dBm", texts);     // weak, but monitored
    }
}
