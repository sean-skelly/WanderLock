namespace BLEUnlock.ViewModel.Test;

/// <summary>
/// <see cref="DeviceViewModel.SetMonitoring"/>: the single path for starting and stopping monitoring,
/// used by the tray menu. It changes only the settings; <see cref="SettingsBinding"/> hands them to Bluetooth.
/// </summary>
public sealed class DeviceViewModelSetMonitoringTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), "BLEUnlockWinTests", Guid.NewGuid().ToString("N"), "settings.json");
    private readonly BleService _ble = new(new SimulatedAdvertisementSource(), NoLog.Instance);
    private readonly SettingsService _settings;
    private readonly DeviceViewModel _vm;

    public DeviceViewModelSetMonitoringTests()
    {
        _settings = new SettingsService(_path, NoLog.Instance);
        _vm = new DeviceViewModel(_ble, TestStrings.English, _settings, Mock.Of<IToastNotifier>(), NoLog.Instance);
    }

    [Fact]
    public void ADeviceWithoutANameOrAddress_IsReportedByTheStartOfItsId()
    {
        // As it is listed in the menu; its whole ID says no more.
        _vm.SetMonitoring(Guid.Parse("1a2b3c4d-0000-0000-0000-000000000001"), true, out _);

        Assert.Equal("Monitoring Device 1a2b3c4d", _vm.StatusText);
    }

    public void Dispose()
    {
        if (Directory.Exists(Path.GetDirectoryName(_path)))
            Directory.Delete(Path.GetDirectoryName(_path)!, recursive: true);
    }

    [Fact]
    public void Constructor_RejectsNullArguments()
    {
        var toasts = Mock.Of<IToastNotifier>();
        Assert.Throws<ArgumentNullException>(() => new DeviceViewModel(null!, TestStrings.English, _settings, toasts, NoLog.Instance));
        Assert.Throws<ArgumentNullException>(() => new DeviceViewModel(_ble, null!, _settings, toasts, NoLog.Instance));
        Assert.Throws<ArgumentNullException>(() => new DeviceViewModel(_ble, TestStrings.English, null!, toasts, NoLog.Instance));
        Assert.Throws<ArgumentNullException>(() => new DeviceViewModel(_ble, TestStrings.English, _settings, null!, NoLog.Instance));
        Assert.Throws<ArgumentNullException>(() => new DeviceViewModel(_ble, TestStrings.English, _settings, toasts, null!));
    }

    [Fact]
    public void SetMonitoring_StartsAndStops_AndPersists()
    {
        var phone = BleService.CreateDeviceGuid("00:11:22:33:44:55");

        _vm.SetMonitoring(phone, true, out _);

        Assert.Contains(phone, _settings.Settings.MonitoredDevices);
        Assert.Contains(phone.ToString(), File.ReadAllText(_path));
        Assert.StartsWith("Monitoring ", _vm.StatusText);

        _vm.SetMonitoring(phone, false, out _);

        Assert.DoesNotContain(phone, _settings.Settings.MonitoredDevices);
        Assert.Equal(string.Empty, _vm.StatusText);
    }

    [Fact]
    public void SetMonitoring_ChangesTheSettings_LikeAnyOtherChange()
    {
        var id = Guid.NewGuid();
        var changes = 0;
        using var listening = _settings.Listen(() => changes++);
        var before = _settings.Settings;

        _vm.SetMonitoring(id, true, out _);

        Assert.Equal(1, changes);
        Assert.DoesNotContain(id, before.MonitoredDevices); // a held reference never changes under its holder

        _vm.SetMonitoring(id, false, out _);

        Assert.Equal(2, changes);
    }

    [Fact]
    public void SetMonitoring_LeavesBluetoothToTheSettingsBinding()
    {
        // One owner: nothing here connects the settings to Bluetooth, so Bluetooth must not hear of it.
        _vm.SetMonitoring(Guid.NewGuid(), true, out _);

        Assert.Empty(_ble.GetMonitoredUuids());
    }

    [Fact]
    public void SetMonitoring_SaysWhetherItWasSaved()
    {
        var id = Guid.NewGuid();

        Assert.True(_vm.SetMonitoring(id, true, out var error));
        Assert.Equal("", error);

        File.Delete(_path);
        Directory.CreateDirectory(_path); // a folder where the file should be: saving fails

        Assert.False(_vm.SetMonitoring(id, false, out error));
        Assert.NotEqual("", error);
        Assert.DoesNotContain(id, _settings.Settings.MonitoredDevices); // still applied for this session

        Assert.False(_vm.SetMonitoring(id, true, out error));
        Assert.EndsWith(error, _vm.StatusText.TrimEnd(')'));
    }

    [Fact]
    public void SetMonitoring_WorksForDevicesNotHeardYet()
    {
        var id = Guid.NewGuid();

        _vm.SetMonitoring(id, true, out _);

        Assert.Contains(id, _settings.Settings.MonitoredDevices);
    }
}
