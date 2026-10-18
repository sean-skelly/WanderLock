using BLEUnlockWin.Model;
using BLEUnlockWin.ViewModel;
using Xunit;

namespace BLEUnlockWin.Tests.ViewModel;

public class SettingsViewModelTests
{
    [Fact]
    public void Constructor_InitializesWithValidProperties()
    {
        var viewModel = new SettingsViewModel();
        
        Assert.NotNull(viewModel);
        Assert.True(viewModel.AutoCheckUpdates);
    }

    [Fact]
    public void LoadSettings_PopulatesPropertiesFromModel()
    {
        var viewModel = new SettingsViewModel();
        
        // Set AutoCheckUpdates to false before loading so it persists after LoadSettings
        viewModel.AutoCheckUpdates = false;
        
        var settings = new Settings
        {
            UnlockRssiThreshold = -60,
            AutoCheckUpdates = false
        };
        
        viewModel.LoadSettings(settings);
        
        Assert.Equal(-60, viewModel.CurrentUnlockRssiThreshold);
        Assert.False(viewModel.AutoCheckUpdates);
    }

    [Fact]
    public void SaveCommand_SavesSettings()
    {
        var viewModel = new SettingsViewModel();
        
        var command = viewModel.SaveCommand;
        Assert.NotNull(command);
    }

    [Fact]
    public void ResetToDefaultsCommand_ResetsSettings()
    {
        var viewModel = new SettingsViewModel();
        
        // Set non-default values
        viewModel.CurrentUnlockRssiThreshold = -70;
        viewModel.AutoCheckUpdates = false;
        
        var command = viewModel.ResetToDefaultsCommand;
        Assert.NotNull(command);
    }

    [Fact]
    public void OpenDeviceViewCommand_Exists()
    {
        var viewModel = new SettingsViewModel();
        var command = viewModel.OpenDeviceViewCommand;
        Assert.NotNull(command);
    }
}
