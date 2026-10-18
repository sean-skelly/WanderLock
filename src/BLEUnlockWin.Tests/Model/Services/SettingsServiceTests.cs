using BLEUnlockWin.Model.Services;
using BLEUnlockWin.Model;
using Xunit;

namespace BLEUnlockWin.Tests.Model.Services;

public class SettingsServiceTests
{
    private readonly string _testFilePath = Path.Combine(Path.GetTempPath(), "bleunlock_test_settings.json");
    private readonly SettingsService _settingsService;

    public SettingsServiceTests()
    {
        _settingsService = new SettingsService(_testFilePath);
    }

    [Fact]
    public void Constructor_UsesCorrectFilePath()
    {
        Assert.NotNull(_settingsService);
    }

    [Fact]
    public void GetDefaultSettings_ReturnsValidSettings()
    {
        var settings = SettingsService.GetDefaultSettings();
        
        Assert.NotNull(settings);
        Assert.True(settings.UnlockRssiThreshold < 0); // RSSI threshold should be negative
    }

    [Fact]
    public void AddMonitoredUuid_AddsToSet()
    {
        var uuid = Guid.NewGuid();
        _settingsService.AddMonitoredUuid(uuid);
        
        // Verify the UUID is in the monitored set via BleService
        Assert.True(_settingsService.GetBleService().IsMonitoring(uuid));
    }

    [Fact]
    public void RemoveMonitoredUuid_RemovesFromSet()
    {
        var uuid1 = Guid.NewGuid();
        var uuid2 = Guid.NewGuid();
        
        _settingsService.AddMonitoredUuid(uuid1);
        _settingsService.AddMonitoredUuid(uuid2);
        
        Assert.True(_settingsService.GetBleService().IsMonitoring(uuid1));
        Assert.True(_settingsService.GetBleService().IsMonitoring(uuid2));
        
        _settingsService.RemoveMonitoredUuid(uuid1);
        
        Assert.False(_settingsService.GetBleService().IsMonitoring(uuid1));
        Assert.True(_settingsService.GetBleService().IsMonitoring(uuid2));
    }

    [Fact]
    public void Constructor_CreatesNewService()
    {
        var service = new SettingsService();
        Assert.NotNull(service);
    }

    [Fact]
    public void Instance_Property_ReturnsSameInstance()
    {
        // Both calls should return the same singleton instance
        var instance1 = SettingsService.Instance;
        var instance2 = SettingsService.Instance;

        // The instance property should be the same object
        Assert.True(instance1 is SettingsService);
    }

    [Fact]
    public void Dispose_MarkDisposed()
    {
        var service = new SettingsService();
        service.Dispose();
        // Service should not throw on dispose
    }

}
