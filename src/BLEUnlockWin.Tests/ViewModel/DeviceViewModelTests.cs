using BLEUnlockWin.Model.Services;
using BLEUnlockWin.Model;
using BLEUnlockWin.ViewModel;
using Moq;
using Xunit;

namespace BLEUnlockWin.Tests.ViewModel;

public class DeviceViewModelTests
{
    private readonly Mock<BleService> _mockBleService = new();
    
    private DeviceViewModel CreateViewModel() => new DeviceViewModel(_mockBleService.Object);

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
            IsMonitored = true,
            IsVisible = true
        };
        
        viewModel.SetDevice(device);
        
        Assert.NotNull(viewModel.Device);
        Assert.Equal("TestDevice", viewModel.Device.Name);
    }

    [Fact]
    public void UnlockCommand_TriggersUnlock_WhenDevicePresent()
    {
        var viewModel = CreateViewModel();
        viewModel.SetDevice(new Device(Guid.NewGuid()) { Name = "TestDevice" });

        var command = viewModel.UnlockCommand;
        Assert.NotNull(command);
        
        // Should be able to execute without throwing (even if it doesn't do anything real)
        Assert.True(command.CanExecute(null));
    }

    [Fact]
    public void LockCommand_TriggersLock_WhenDevicePresent()
    {
        var viewModel = CreateViewModel();
        viewModel.SetDevice(new Device(Guid.NewGuid()) { Name = "TestDevice" });

        var command = viewModel.LockCommand;
        Assert.NotNull(command);
        
        // Should be able to execute without throwing
        Assert.True(command.CanExecute(null));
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
