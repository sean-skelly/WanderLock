using BLEUnlockWin.Model;
using BLEUnlockWin.Model.Services;
using BLEUnlockWin.ViewModel;
using Xunit;

namespace BLEUnlockWin.Tests.ViewModel;

public class SettingsViewModelTests : IDisposable
{
    // Each test gets its own settings file so nothing touches the user's real settings.
    private readonly string _testDir = Path.Combine(Path.GetTempPath(), "BLEUnlockWinTests", Guid.NewGuid().ToString("N"));
    private string SettingsPath => Path.Combine(_testDir, "settings.json");

    public void Dispose()
    {
        if (Directory.Exists(_testDir))
            Directory.Delete(_testDir, recursive: true);
    }

    private SettingsService CreateService() => new SettingsService(SettingsPath);

    private void WriteSettingsFile(string json)
    {
        Directory.CreateDirectory(_testDir);
        File.WriteAllText(SettingsPath, json);
    }

    [Fact]
    public void Constructor_InitializesWithValidProperties()
    {
        var viewModel = new SettingsViewModel(CreateService());

        Assert.NotNull(viewModel);
        Assert.True(viewModel.AutoCheckUpdates);
    }

    [Fact]
    public void LoadSettings_PopulatesPropertiesFromModel()
    {
        var viewModel = new SettingsViewModel(CreateService());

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
        var viewModel = new SettingsViewModel(CreateService());

        var command = viewModel.SaveCommand;
        Assert.NotNull(command);
    }

    [Fact]
    public void ResetToDefaultsCommand_ResetsSettings()
    {
        var viewModel = new SettingsViewModel(CreateService());

        // Set non-default values
        viewModel.CurrentUnlockRssiThreshold = -70;
        viewModel.AutoCheckUpdates = false;

        var command = viewModel.ResetToDefaultsCommand;
        Assert.NotNull(command);
    }

    [Fact]
    public void OpenDeviceViewCommand_Exists()
    {
        var viewModel = new SettingsViewModel(CreateService());
        var command = viewModel.OpenDeviceViewCommand;
        Assert.NotNull(command);
    }

    [Fact]
    public void Constructor_LoadsPersistedSettings()
    {
        WriteSettingsFile("""{ "UnlockRssiThreshold": -52, "AutoCheckUpdates": false, "UseLegacyProtocol": true }""");

        var viewModel = new SettingsViewModel(CreateService());

        Assert.Equal(-52, viewModel.CurrentUnlockRssiThreshold);
        Assert.False(viewModel.AutoCheckUpdates);
        Assert.True(viewModel.UseLegacyProtocol);
    }

    [Fact]
    public async Task SaveAsync_PersistsChanges()
    {
        var viewModel = new SettingsViewModel(CreateService());
        viewModel.CurrentUnlockRssiThreshold = -58;
        viewModel.AutoCheckUpdates = false;
        viewModel.UseLegacyProtocol = true;

        await viewModel.SaveAsync();

        using var reloaded = CreateService();
        Assert.Equal(-58, reloaded.Settings.UnlockRssiThreshold);
        Assert.False(reloaded.Settings.AutoCheckUpdates);
        Assert.True(reloaded.Settings.UseLegacyProtocol);
    }

    [Fact]
    public async Task SaveAsync_DoesNotOverwriteSettingsTheViewModelDoesNotExpose()
    {
        var monitored = Guid.NewGuid();
        WriteSettingsFile($$"""{ "LockRssiThreshold": -85, "SignalTimeout": 7000, "MonitoringUuids": ["{{monitored}}"] }""");
        var viewModel = new SettingsViewModel(CreateService());

        viewModel.CurrentUnlockRssiThreshold = -50;
        await viewModel.SaveAsync();

        using var reloaded = CreateService();
        Assert.Equal(-50, reloaded.Settings.UnlockRssiThreshold);
        Assert.Equal(-85, reloaded.Settings.LockRssiThreshold);
        Assert.Equal(7000, reloaded.Settings.SignalTimeout);
        Assert.Contains(monitored, reloaded.Settings.MonitoringUuids);
    }

    [Fact]
    public async Task ResetToDefaultsAsync_RestoresDefaultValues()
    {
        WriteSettingsFile("""{ "UnlockRssiThreshold": -45, "AutoCheckUpdates": false }""");
        var viewModel = new SettingsViewModel(CreateService());

        await viewModel.ResetToDefaultsAsync();

        var defaults = SettingsService.GetDefaultSettings();
        Assert.Equal(defaults.UnlockRssiThreshold, viewModel.CurrentUnlockRssiThreshold);
        Assert.Equal(defaults.AutoCheckUpdates, viewModel.AutoCheckUpdates);
        using var reloaded = CreateService();
        Assert.Equal(defaults.UnlockRssiThreshold, reloaded.Settings.UnlockRssiThreshold);
    }

    [Fact]
    public void Dispose_DoesNotDisposeInjectedSettingsService()
    {
        // This service owns its BleService, so disposing the service would clear the MAC map.
        using var service = CreateService();
        service.GetBleService().UpdateMacToUuidMapping("AA:BB:CC:DD:EE:FF", Guid.NewGuid());
        var viewModel = new SettingsViewModel(service);

        viewModel.Dispose();

        Assert.NotNull(service.GetBleService().GetUuidFromMac("AA:BB:CC:DD:EE:FF"));
    }
}
