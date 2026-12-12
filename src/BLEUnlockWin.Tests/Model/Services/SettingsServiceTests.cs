using BLEUnlockWin.Model.Services;
using BLEUnlockWin.Model;
using Xunit;

namespace BLEUnlockWin.Tests.Model.Services;

public class SettingsServiceTests : IDisposable
{
    // Each test gets its own directory so tests never share (or clobber) a settings file.
    private readonly string _testDir = Path.Combine(Path.GetTempPath(), "BLEUnlockWinTests", Guid.NewGuid().ToString("N"));
    private readonly string _testFilePath;
    private readonly SettingsService _settingsService;

    public SettingsServiceTests()
    {
        _testFilePath = Path.Combine(_testDir, "settings.json");
        _settingsService = new SettingsService(_testFilePath);
    }

    public void Dispose()
    {
        _settingsService.Dispose();
        if (Directory.Exists(_testDir))
            Directory.Delete(_testDir, recursive: true);
    }

    private void WriteSettingsFile(string json)
    {
        Directory.CreateDirectory(_testDir);
        File.WriteAllText(_testFilePath, json);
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

        Assert.Same(instance1, instance2);
    }

    [Fact]
    public void Dispose_MarkDisposed()
    {
        var service = new SettingsService();
        service.Dispose();
        // Service should not throw on dispose
    }

    // ----- Loading -----

    [Fact]
    public void Settings_ReflectsValuesLoadedFromFile()
    {
        WriteSettingsFile("""{ "UnlockRssiThreshold": -55, "AutoCheckUpdates": false }""");

        using var service = new SettingsService(_testFilePath);

        Assert.Equal(-55, service.Settings.UnlockRssiThreshold);
        Assert.False(service.Settings.AutoCheckUpdates);
    }

    [Fact]
    public void LoadSettings_ReturnsSameValuesAsSettingsProperty()
    {
        WriteSettingsFile("""{ "LockRssiThreshold": -88 }""");

        using var service = new SettingsService(_testFilePath);

        Assert.Same(service.Settings, service.LoadSettings());
        Assert.Equal(-88, service.LoadSettings().LockRssiThreshold);
    }

    [Fact]
    public void Constructor_CorruptFile_FallsBackToDefaults()
    {
        WriteSettingsFile("this is not json");

        using var service = new SettingsService(_testFilePath);

        var defaults = SettingsService.GetDefaultSettings();
        Assert.Equal(defaults.UnlockRssiThreshold, service.Settings.UnlockRssiThreshold);
        Assert.Equal(defaults.LockRssiThreshold, service.Settings.LockRssiThreshold);
    }

    [Fact]
    public void LoadFromFile_ReloadsChangesMadeOnDisk()
    {
        _settingsService.SaveSettings();
        WriteSettingsFile("""{ "UnlockRssiThreshold": -42 }""");

        _settingsService.LoadFromFile();

        Assert.Equal(-42, _settingsService.Settings.UnlockRssiThreshold);
    }

    // ----- Saving -----

    [Fact]
    public void SaveSettings_CreatesMissingDirectory()
    {
        Assert.False(Directory.Exists(_testDir));

        _settingsService.SaveSettings();

        Assert.True(File.Exists(_testFilePath));
    }

    [Fact]
    public void SaveSettings_RoundTripsAllSettings()
    {
        _settingsService.UpdateSettings(new Settings
        {
            UnlockRssiThreshold = -50,
            LockRssiThreshold = -80,
            AutoCheckUpdates = false,
            UseLegacyProtocol = true,
            SelectedMode = "Custom",
            AutoConnectEnabled = false,
            SignalTimeout = 9000
        });
        _settingsService.SaveSettings();

        using var reloaded = new SettingsService(_testFilePath);
        var s = reloaded.Settings;

        Assert.Equal(-50, s.UnlockRssiThreshold);
        Assert.Equal(-80, s.LockRssiThreshold);
        Assert.False(s.AutoCheckUpdates);
        Assert.True(s.UseLegacyProtocol);
        Assert.Equal("Custom", s.SelectedMode);
        Assert.False(s.AutoConnectEnabled);
        Assert.Equal(9000, s.SignalTimeout);
    }

    [Fact]
    public void UpdateSettings_DoesNotChangeMonitoredDevices()
    {
        var uuid = Guid.NewGuid();
        _settingsService.AddMonitoredUuid(uuid);

        _settingsService.UpdateSettings(new Settings()); // has an empty MonitoringUuids set

        Assert.Contains(uuid, _settingsService.Settings.MonitoringUuids);
        Assert.True(_settingsService.GetBleService().IsMonitoring(uuid));
    }

    [Fact]
    public void ResetToDefaults_RestoresDefaultsButKeepsMonitoredDevices()
    {
        var uuid = Guid.NewGuid();
        _settingsService.AddMonitoredUuid(uuid);
        _settingsService.UpdateSettings(new Settings { UnlockRssiThreshold = -40, LockRssiThreshold = -90 });

        _settingsService.ResetToDefaults();

        using var reloaded = new SettingsService(_testFilePath);
        var defaults = SettingsService.GetDefaultSettings();
        Assert.Equal(defaults.UnlockRssiThreshold, reloaded.Settings.UnlockRssiThreshold);
        Assert.Equal(defaults.LockRssiThreshold, reloaded.Settings.LockRssiThreshold);
        Assert.Contains(uuid, reloaded.Settings.MonitoringUuids);
    }

    // ----- Monitored devices persistence -----

    [Fact]
    public void AddMonitoredUuid_IsPersistedAndRestoredIntoBleService()
    {
        var uuid = Guid.NewGuid();
        _settingsService.AddMonitoredUuid(uuid);
        _settingsService.SaveSettings();

        var freshBle = new BleService();
        using var reloaded = new SettingsService(_testFilePath, freshBle);

        Assert.Contains(uuid, reloaded.Settings.MonitoringUuids);
        Assert.True(freshBle.IsMonitoring(uuid));
    }

    [Fact]
    public void RemoveMonitoredUuid_IsPersisted()
    {
        var uuid = Guid.NewGuid();
        _settingsService.AddMonitoredUuid(uuid);
        _settingsService.SaveSettings();

        _settingsService.RemoveMonitoredUuid(uuid);
        _settingsService.SaveSettings();

        using var reloaded = new SettingsService(_testFilePath);
        Assert.DoesNotContain(uuid, reloaded.Settings.MonitoringUuids);
        Assert.False(reloaded.GetBleService().IsMonitoring(uuid));
    }

    // ----- Shared BleService -----

    [Fact]
    public void Constructor_UsesInjectedBleService()
    {
        var ble = new BleService();
        using var service = new SettingsService(_testFilePath, ble);
        var uuid = Guid.NewGuid();

        service.AddMonitoredUuid(uuid);

        Assert.Same(ble, service.GetBleService());
        Assert.True(ble.IsMonitoring(uuid));
    }

    [Fact]
    public void Dispose_DoesNotDisposeInjectedBleService()
    {
        var ble = new BleService();
        var uuid = Guid.NewGuid();
        ble.UpdateMacToUuidMapping("AA:BB:CC:DD:EE:FF", uuid);
        var service = new SettingsService(_testFilePath, ble);

        service.Dispose();

        // BleService.Dispose() clears the MAC map; an injected service must be left alone.
        Assert.Equal(uuid, ble.GetUuidFromMac("AA:BB:CC:DD:EE:FF"));
    }

    // ----- Default location -----

    [Fact]
    public void DefaultFilePath_IsUnderApplicationData()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        Assert.StartsWith(appData, SettingsService.DefaultFilePath);
        Assert.Equal(Path.Combine(appData, "BLEUnlockWin", "settings.json"), SettingsService.DefaultFilePath);
    }
}
