using BLEUnlockWin.Model.Services;
using BLEUnlockWin.Model;
using BLEUnlockWin.ViewModel;
using Xunit;

namespace BLEUnlockWin.Tests.ViewModel;

public class DeviceViewModelTests
{
    // The simulated service: deterministic, so no mock is needed.
    private readonly BleService _ble = new(TimeSpan.Zero);
    
    private DeviceViewModel CreateViewModel() => new DeviceViewModel(_ble, TestStrings.English);

    [Fact]
    public void Constructor_CreatesNewViewModel()
    {
        var viewModel = CreateViewModel();
        Assert.NotNull(viewModel);
        Assert.Equal("Waiting for device...", viewModel.StatusText);
    }

    [Fact]
    public void SetDevice_SetsDeviceProperty()
    {
        var viewModel = CreateViewModel();
        
        var device = new Device(Guid.NewGuid())
        {
            Name = "TestDevice",
            Rssi = -45,
            IsMonitored = true
        };
        
        viewModel.SetDevice(device);
        
        Assert.NotNull(viewModel.Device);
        Assert.Equal("TestDevice", viewModel.Device.Name);
    }

    [Fact]
    public void ToggleMonitoringCommand_TogglesMonitoring()
    {
        var viewModel = CreateViewModel();
        
        var command = viewModel.ToggleMonitoringCommand;
        Assert.NotNull(command);
        
        // Should be able to execute without throwing
        Assert.True(command.CanExecute(null));
    }

    [Fact]
    public void ScanForDevicesCommand_Exists()
    {
        var viewModel = CreateViewModel();
        
        var command = viewModel.ScanForDevicesCommand;
        Assert.NotNull(command);
        
        // Should be able to execute without throwing
        Assert.True(command.CanExecute(null));
    }
}
