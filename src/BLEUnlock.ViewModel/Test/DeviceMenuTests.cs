namespace BLEUnlock.ViewModel.Test;

/// <summary>
/// The Device submenu on its own (<see cref="DeviceMenu"/>): what its entries ask for. What it lists, and how devices
/// are named, is tested through the whole menu in <see cref="TrayMenuViewModelTests"/>.
/// </summary>
public class DeviceMenuTests
{
    private static readonly Guid Phone = BleService.CreateDeviceGuid("00:11:22:33:44:55");

    private readonly BleService _ble = new(new SimulatedAdvertisementSource()); // the simulated devices
    private readonly ISettingsService _settings = Mock.Of<ISettingsService>(s => s.Settings == new Settings());
    private readonly DeviceMenu _menu;
    private readonly List<(Guid Device, bool Monitor)> _asked = [];

    public DeviceMenuTests() => _menu = new DeviceMenu(_ble, _settings, TestStrings.English);

    private TrayMenuItem Entry(Guid device, bool showDetails = false) =>
        _menu.Build((id, monitor) => _asked.Add((id, monitor)), () => { }, showDetails).Single(i => i.Key == $"device:{device}");

    [Fact]
    public void Clicking_AsksToStart_OrToStop_MonitoringThatDevice()
    {
        _ble.StartWatching();

        Entry(Phone).Invoke();
        _ble.SetMonitoredDevices([Phone]);
        Entry(Phone).Invoke();

        Assert.Equal([(Phone, true), (Phone, false)], _asked);
    }

    [Fact]
    public void ClickingAMonitoredDevice_NotNearby_AsksToStop()
    {
        _ble.SetMonitoredDevices([Phone]); // not heard: scanning hasn't started

        Entry(Phone).Invoke();

        Assert.Equal([(Phone, false)], _asked);
    }

    [Fact]
    public void ThePairingHint_OpensBluetoothSettings()
    {
        var opened = 0;

        _menu.Build((_, _) => { }, () => opened++)[0].Invoke();

        Assert.Equal(1, opened);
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
        Assert.Throws<ArgumentNullException>(() => new DeviceMenu(null!, _settings, TestStrings.English));
        Assert.Throws<ArgumentNullException>(() => new DeviceMenu(_ble, null!, TestStrings.English));
        Assert.Throws<ArgumentNullException>(() => new DeviceMenu(_ble, _settings, null!));
        Assert.Throws<ArgumentNullException>(() => _menu.Build(null!, () => { }));
        Assert.Throws<ArgumentNullException>(() => _menu.Build((_, _) => { }, null!));
    }
}
