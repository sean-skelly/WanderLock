using System.ComponentModel;
using BLEUnlockWin.Model;
using BLEUnlockWin.Model.Services;
using BLEUnlockWin.ViewModel;
using Xunit;

namespace BLEUnlockWin.Tests.ViewModel;

/// <summary>
/// Tests for the device list → select → monitor flow that MainWindow binds to.
/// </summary>
public class DeviceViewModelMonitoringTests : IDisposable
{
    private readonly string _testDir = Path.Combine(Path.GetTempPath(), "BLEUnlockWinTests", Guid.NewGuid().ToString("N"));
    private readonly BleService _ble = new(TimeSpan.Zero);

    private string SettingsPath => Path.Combine(_testDir, "settings.json");

    public void Dispose()
    {
        if (Directory.Exists(_testDir))
            Directory.Delete(_testDir, recursive: true);
    }

    private DeviceViewModel CreateViewModel() => new(_ble, TestStrings.English);

    private static List<string> RecordPropertyChanges(INotifyPropertyChanged source)
    {
        var changed = new List<string>();
        source.PropertyChanged += (_, e) => changed.Add(e.PropertyName!);
        return changed;
    }

    // ----- Scanning -----

    [Fact]
    public async Task ScanAsync_PopulatesDevices()
    {
        var viewModel = CreateViewModel();

        await viewModel.ScanAsync();

        Assert.NotEmpty(viewModel.Devices);
    }

    [Fact]
    public async Task ScanAsync_ReplacesPreviousResultsInsteadOfAppending()
    {
        var viewModel = CreateViewModel();

        await viewModel.ScanAsync();
        var count = viewModel.Devices.Count;
        await viewModel.ScanAsync();

        Assert.Equal(count, viewModel.Devices.Count);
    }

    [Fact]
    public async Task ScanAsync_PreservesSelectionByUuid()
    {
        var viewModel = CreateViewModel();
        await viewModel.ScanAsync();
        var selected = viewModel.Devices[1];
        viewModel.Device = selected;

        await viewModel.ScanAsync();

        Assert.NotNull(viewModel.Device);
        Assert.Equal(selected.Uuid, viewModel.Device.Uuid);
        Assert.Contains(viewModel.Device, viewModel.Devices);
    }

    [Fact]
    public async Task ScanAsync_DoesNotStopMonitoring()
    {
        var viewModel = CreateViewModel();
        await viewModel.ScanAsync();
        viewModel.Device = viewModel.Devices[0];
        viewModel.ToggleMonitoringCommand.Execute(null);

        await viewModel.ScanAsync();

        Assert.True(_ble.IsMonitoring(viewModel.Devices[0].Uuid));
        Assert.True(viewModel.IsMonitored);
    }

    [Fact]
    public async Task ScanAsync_ReportsDeviceCountInStatus()
    {
        var viewModel = CreateViewModel();

        await viewModel.ScanAsync();

        Assert.Contains(viewModel.Devices.Count.ToString(), viewModel.StatusText);
    }

    // ----- Selection -----

    [Fact]
    public async Task SelectingDevice_DoesNotStartMonitoring()
    {
        var viewModel = CreateViewModel();
        await viewModel.ScanAsync();

        viewModel.Device = viewModel.Devices[0];

        Assert.False(_ble.IsMonitoring(viewModel.Devices[0].Uuid));
        Assert.False(viewModel.IsMonitored);
    }

    [Fact]
    public void SelectingDevice_RaisesChangeNotificationsAfterStateIsUpdated()
    {
        var viewModel = CreateViewModel();
        var device = new Device(Guid.NewGuid()) { Name = "Phone", Rssi = -48 };
        string? statusAtNotification = null;
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DeviceViewModel.StatusText))
                statusAtNotification = viewModel.StatusText;
        };
        var changed = RecordPropertyChanges(viewModel);

        viewModel.Device = device;

        Assert.Equal("Found: Phone", statusAtNotification);
        Assert.Contains(nameof(DeviceViewModel.Device), changed);
        Assert.Contains(nameof(DeviceViewModel.Rssi), changed);
        Assert.Contains(nameof(DeviceViewModel.IsMonitored), changed);
        Assert.Equal(-48, viewModel.Rssi);
    }

    // ----- Monitoring toggle -----

    [Fact]
    public async Task ToggleMonitoringCommand_StartsAndStopsMonitoringSelectedDevice()
    {
        var viewModel = CreateViewModel();
        await viewModel.ScanAsync();
        var device = viewModel.Devices[0];
        viewModel.Device = device;
        var changed = RecordPropertyChanges(viewModel);

        viewModel.ToggleMonitoringCommand.Execute(null);

        Assert.True(_ble.IsMonitoring(device.Uuid));
        Assert.True(viewModel.IsMonitored);
        Assert.True(device.IsMonitored);
        Assert.Contains(nameof(DeviceViewModel.IsMonitored), changed);
        Assert.Contains(nameof(DeviceViewModel.MonitoringStatusText), changed);
        Assert.Contains(nameof(DeviceViewModel.ToggleMonitoringText), changed);

        viewModel.ToggleMonitoringCommand.Execute(null);

        Assert.False(_ble.IsMonitoring(device.Uuid));
        Assert.False(viewModel.IsMonitored);
        Assert.False(device.IsMonitored);
    }

    [Fact]
    public void ToggleMonitoringCommand_WithNoDevice_DoesNothingAndPromptsForSelection()
    {
        var viewModel = CreateViewModel();

        viewModel.ToggleMonitoringCommand.Execute(null);

        Assert.Empty(_ble.GetMonitoredUuids());
        Assert.Contains("select", viewModel.StatusText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MonitoringTexts_ReflectMonitoringState()
    {
        var viewModel = CreateViewModel();
        await viewModel.ScanAsync();
        viewModel.Device = viewModel.Devices[0];

        Assert.Equal("Not monitoring", viewModel.MonitoringStatusText);
        Assert.Equal("Start Monitoring", viewModel.ToggleMonitoringText);

        viewModel.ToggleMonitoringCommand.Execute(null);

        Assert.Equal("Monitoring", viewModel.MonitoringStatusText);
        Assert.Equal("Stop Monitoring", viewModel.ToggleMonitoringText);
    }

    [Fact]
    public async Task ToggleMonitoringCommand_PersistsThroughSettingsService()
    {
        using var settings = new SettingsService(SettingsPath, new XorProtector());
        var viewModel = new DeviceViewModel(_ble, TestStrings.English, settings);
        await viewModel.ScanAsync();
        var device = viewModel.Devices[0];
        viewModel.Device = device;

        viewModel.ToggleMonitoringCommand.Execute(null);

        using var reloaded = new SettingsService(SettingsPath, new XorProtector());
        Assert.Contains(device.Uuid, reloaded.Settings.MonitoringUuids);

        viewModel.ToggleMonitoringCommand.Execute(null);

        using var reloadedAgain = new SettingsService(SettingsPath, new XorProtector());
        Assert.DoesNotContain(device.Uuid, reloadedAgain.Settings.MonitoringUuids);
    }
}
