namespace BLEUnlock.ViewModel.Test;

/// <summary>
/// The Devices submenu on its own (<see cref="DeviceMenu"/>): what its entries do. What it lists, and how devices
/// are named, is tested through the whole menu in <see cref="TrayMenuViewModelTests"/>.
/// </summary>
public sealed class DeviceMenuTests : IDisposable
{
    private static readonly Guid Phone = BleService.CreateDeviceGuid("00:11:22:33:44:55");

    private readonly string _dir = Directory.CreateTempSubdirectory("BLEUnlockTests").FullName;
    private readonly BleService _ble = new(new SimulatedAdvertisementSource(), NoLog.Instance); // the simulated devices
    private readonly SettingsService _settings;
    private readonly SettingsEditor _editor;
    private readonly DeviceViewModel _devices;
    private readonly Mock<ITrayHost> _host = new();
    private readonly DeviceMenu _menu;

    public DeviceMenuTests()
    {
        _settings = new SettingsService(Path.Combine(_dir, "settings.json"), new XorProtector(), NoLog.Instance);
        _editor = new SettingsEditor(_settings);
        _devices = new DeviceViewModel(_ble, TestStrings.English, _settings, Mock.Of<IToastNotifier>(), NoLog.Instance);
        _menu = new DeviceMenu(_ble, _devices, new NearbyIdentifier(_ble), _editor, TestStrings.English, _host.Object);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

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
        var file = Path.Combine(_dir, "settings.json");
        Directory.CreateDirectory(file); // a folder in the file's place: saving fails

        Entry(Phone).Invoke();
        Assert.NotEmpty(_editor.Error);

        Directory.Delete(file);
        Entry(Phone).Invoke();
        Assert.Empty(_editor.Error);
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
        Assert.Throws<ArgumentNullException>(() => new DeviceMenu(null!, _devices, new NearbyIdentifier(_ble), _editor, TestStrings.English, _host.Object));
        Assert.Throws<ArgumentNullException>(() => new DeviceMenu(_ble, _devices, null!, _editor, TestStrings.English, _host.Object));
        Assert.Throws<ArgumentNullException>(() => new DeviceMenu(_ble, null!, new NearbyIdentifier(_ble), _editor, TestStrings.English, _host.Object));
        Assert.Throws<ArgumentNullException>(() => new DeviceMenu(_ble, _devices, new NearbyIdentifier(_ble), null!, TestStrings.English, _host.Object));
        Assert.Throws<ArgumentNullException>(() => new DeviceMenu(_ble, _devices, new NearbyIdentifier(_ble), _editor, null!, _host.Object));
        Assert.Throws<ArgumentNullException>(() => new DeviceMenu(_ble, _devices, new NearbyIdentifier(_ble), _editor, TestStrings.English, null!));
    }
}
