namespace WanderLock.ViewModel.Test;

/// <summary>
/// The Devices submenu on its own (<see cref="DeviceMenu"/>): what its entries do. What it lists, and how devices
/// are named, is tested through the whole menu in <see cref="DeviceMenuListTests"/>.
/// </summary>
public sealed class DeviceMenuTests
{
    private static readonly Guid Phone = BleService.CreateDeviceGuid("00:11:22:33:44:55");

    private readonly InMemorySettingsStore _store = new();
    private readonly BleService _ble = new(new SimulatedAdvertisementSource(), NoLog.Instance); // the simulated devices
    private readonly SettingsService _settings;
    private readonly SettingsEditor _editor;
    private readonly DeviceViewModel _devices;
    private readonly Mock<ITrayHost> _host = new();
    private readonly ProximityMonitor _monitor = new(() => TimeSpan.Zero, new Settings());
    private readonly DeviceMenu _menu;

    public DeviceMenuTests()
    {
        _settings = new SettingsService(_store, NoLog.Instance);
        _editor = new SettingsEditor(_settings);
        _devices = new DeviceViewModel(_ble, TestStrings.English, _settings, Mock.Of<IToastNotifier>(), NoLog.Instance);
        _menu = new DeviceMenu(_ble, _monitor, _devices, new NearbyIdentifier(_ble), _editor, TestStrings.English, _host.Object);
    }

    private TrayMenuItem Entry(Guid device, bool showDetails = false) =>
        _menu.Build(showDetails).Children.Single(i => i.Key == $"device:{device}");

    [Fact]
    public void Clicking_Starts_OrStops_MonitoringThatDevice()
    {
        _ble.StartWatching();

        Entry(Phone).Invoke();
        Assert.Equal([Phone], _settings.Settings.MonitoredDevices);

        _ble.SetMonitoredDevices([Phone]);
        Entry(Phone).Invoke();
        Assert.Empty(_settings.Settings.MonitoredDevices);
    }

    [Fact]
    public void ClickingAMonitoredDevice_NotNearby_StopsMonitoringIt()
    {
        _settings.Change(s => s.MonitoredDevices.Add(Phone));
        _ble.SetMonitoredDevices([Phone]); // not heard: scanning hasn't started

        Entry(Phone).Invoke();

        Assert.Empty(_settings.Settings.MonitoredDevices);
    }

    [Fact]
    public void AClickThatCannotBeSaved_IsReported_UntilOneWorks()
    {
        _ble.StartWatching();
        _store.WriteError = new IOException("The disk is full.");

        Entry(Phone).Invoke();
        Assert.NotEmpty(_editor.Error);

        _store.WriteError = null;
        Entry(Phone).Invoke();
        Assert.Empty(_editor.Error);
    }

    [Fact]
    public void WhileTheListIsShown_AllDevicesAreListenedTo()
    {
        var source = new FakeAdvertisementSource();
        var now = TimeSpan.FromSeconds(1000);
        using var ble = new BleService(source, NoLog.Instance, () => now);
        ble.SetMonitoredDevices([Phone]);
        ble.StartWatching();
        for (var i = 0; i < MakerFilter.SignalsNeeded; i++)
        {
            source.Advertise(0x001122334455, -50, manufacturerData: new Dictionary<ushort, byte[]> { [DeviceNaming.AppleCompanyId] = [0x10] });
            now += TimeSpan.FromSeconds(1);
            ble.Tick();
        }
        Assert.Equal(DeviceNaming.AppleCompanyId, source.Maker);

        new DeviceMenu(ble, _monitor, _devices, new NearbyIdentifier(ble), _editor, TestStrings.English, _host.Object).Build();

        Assert.Null(source.Maker);
    }

    // ----- A device whose address the system hides, as macOS does -----

    private static readonly Guid Hidden = Guid.Parse("1a2b3c4d-0000-0000-0000-000000000001");

    private string LabelOfHidden(string name, byte appleData, bool showDetails, bool isNearby = true)
    {
        var source = new FakeAdvertisementSource();
        var now = TimeSpan.FromSeconds(1000);
        using var ble = new BleService(source, NoLog.Instance, () => now);
        ble.StartWatching();
        source.Advertise(BleSender.FromSystemId(Hidden), -50, name,
            manufacturerData: appleData == 0 ? null : new Dictionary<ushort, byte[]> { [DeviceNaming.AppleCompanyId] = [appleData, 0x01, 0x00] });
        if (!isNearby)
        {
            ble.SetMonitoredDevices([Hidden]);
            now += BleService.DiscoveryWindow + TimeSpan.FromSeconds(1);
        }
        var menu = new DeviceMenu(ble, _monitor, _devices, new NearbyIdentifier(ble), _editor, TestStrings.English, _host.Object);
        return menu.Build(showDetails).Children.Single(i => i.Key == $"device:{Hidden}").Text;
    }

    [Theory]
    [InlineData("Watch", 0, false, "Watch  -50 dBm")]
    [InlineData("Watch", 0, true, "Watch (1a2b3c4d-0000-0000-0000-000000000001)  -50 dBm")]
    [InlineData("", 0, false, "Device 1a2b3c4d  -50 dBm")]
    [InlineData("", 0, true, "Device 1a2b3c4d (1a2b3c4d-0000-0000-0000-000000000001)  -50 dBm")]
    [InlineData("", 0x10, false, "Apple iPhone, iPad or Mac (1a2b3c4d)  -50 dBm")]
    [InlineData("", 0x10, true, "Apple iPhone, iPad or Mac (1a2b3c4d) (1a2b3c4d-0000-0000-0000-000000000001)  -50 dBm")]
    public void ADeviceWithoutAnAddress_IsToldApartByItsId(string name, byte appleData, bool showDetails, string expected)
    {
        Assert.Equal(expected, LabelOfHidden(name, appleData, showDetails));
    }

    [Theory]
    [InlineData(false, "Device 1a2b3c4d (Signal not detected)")]
    [InlineData(true, "Device 1a2b3c4d (1a2b3c4d-0000-0000-0000-000000000001) (Signal not detected)")]
    public void AMonitoredDeviceWithoutAnAddress_NotNearby_IsListedByItsId(bool showDetails, string expected)
    {
        Assert.Equal(expected, LabelOfHidden("", 0, showDetails, isNearby: false));
    }

    [Fact]
    public void ThePairingHint_OpensBluetoothSettings()
    {
        _menu.Build().Children[0].Invoke();

        _host.Verify(h => h.OpenBluetoothSettings(), Times.Once);
    }

    [Fact]
    public void Details_AreShownOnlyWhenAskedFor()
    {
        _ble.StartWatching();

        Assert.DoesNotContain(Phone.ToString(), Entry(Phone).Text);
        Assert.Contains($"(00:11:22:33:44:55) ({Phone})", Entry(Phone, showDetails: true).Text);
    }

    [Fact]
    public void NullArguments_AreRejected()
    {
        Assert.Throws<ArgumentNullException>(() => new DeviceMenu(_ble, null!, _devices, new NearbyIdentifier(_ble), _editor, TestStrings.English, _host.Object));
        Assert.Throws<ArgumentNullException>(() => new DeviceMenu(null!, _monitor, _devices, new NearbyIdentifier(_ble), _editor, TestStrings.English, _host.Object));
        Assert.Throws<ArgumentNullException>(() => new DeviceMenu(_ble, _monitor, _devices, null!, _editor, TestStrings.English, _host.Object));
        Assert.Throws<ArgumentNullException>(() => new DeviceMenu(_ble, _monitor, null!, new NearbyIdentifier(_ble), _editor, TestStrings.English, _host.Object));
        Assert.Throws<ArgumentNullException>(() => new DeviceMenu(_ble, _monitor, _devices, new NearbyIdentifier(_ble), null!, TestStrings.English, _host.Object));
        Assert.Throws<ArgumentNullException>(() => new DeviceMenu(_ble, _monitor, _devices, new NearbyIdentifier(_ble), _editor, null!, _host.Object));
        Assert.Throws<ArgumentNullException>(() => new DeviceMenu(_ble, _monitor, _devices, new NearbyIdentifier(_ble), _editor, TestStrings.English, null!));
    }
}
