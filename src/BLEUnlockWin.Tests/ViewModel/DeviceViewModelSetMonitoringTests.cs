using BLEUnlockWin.Model.Services;
using BLEUnlockWin.ViewModel;
using Xunit;

namespace BLEUnlockWin.Tests.ViewModel;

/// <summary>
/// <see cref="DeviceViewModel.SetMonitoring"/>: the single path for starting and stopping monitoring,
/// shared by the status window and the tray menu.
/// </summary>
public class DeviceViewModelSetMonitoringTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), "BLEUnlockWinTests", Guid.NewGuid().ToString("N"), "settings.json");
    private readonly BleService _ble = new(TimeSpan.Zero);
    private readonly SettingsService _settings;
    private readonly DeviceViewModel _vm;

    public DeviceViewModelSetMonitoringTests()
    {
        _settings = new SettingsService(_path, new XorProtector());
        _vm = new DeviceViewModel(_ble, TestStrings.English, _settings);
    }

    public void Dispose()
    {
        _vm.Dispose();
        _settings.Dispose();
        Directory.Delete(Path.GetDirectoryName(_path)!, recursive: true);
    }

    [Fact]
    public async Task SetMonitoring_StartsAndStops_PersistsAndUpdatesListedDevices()
    {
        await _vm.ScanAsync();
        var phone = _vm.Devices.First();
        _vm.Device = phone;
        var changed = new List<string?>();
        _vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        _vm.SetMonitoring(phone.Uuid, true);

        Assert.True(_ble.IsMonitoring(phone.Uuid));
        Assert.True(phone.IsMonitored);
        Assert.Contains(phone.Uuid, _settings.Settings.MonitoringUuids);
        Assert.Contains(phone.Uuid.ToString(), File.ReadAllText(_path));
        Assert.Contains(nameof(DeviceViewModel.IsMonitored), changed);

        _vm.SetMonitoring(phone.Uuid, false);

        Assert.False(_ble.IsMonitoring(phone.Uuid));
        Assert.False(phone.IsMonitored);
        Assert.DoesNotContain(phone.Uuid, _settings.Settings.MonitoringUuids);
    }

    [Fact]
    public void SetMonitoring_WorksForDevicesNotInTheList()
    {
        var id = Guid.NewGuid();

        _vm.SetMonitoring(id, true);

        Assert.True(_ble.IsMonitoring(id));
        Assert.Contains(id, _settings.Settings.MonitoringUuids);
    }
}
