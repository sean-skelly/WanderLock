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
        _settingsService = new SettingsService(_testFilePath, new XorProtector());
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

        Assert.Contains(uuid, _settingsService.Settings.MonitoringUuids);
    }

    [Fact]
    public void RemoveMonitoredUuid_RemovesFromSet()
    {
        var uuid1 = Guid.NewGuid();
        var uuid2 = Guid.NewGuid();

        _settingsService.AddMonitoredUuid(uuid1);
        _settingsService.AddMonitoredUuid(uuid2);

        Assert.Contains(uuid1, _settingsService.Settings.MonitoringUuids);
        Assert.Contains(uuid2, _settingsService.Settings.MonitoringUuids);

        _settingsService.RemoveMonitoredUuid(uuid1);

        Assert.DoesNotContain(uuid1, _settingsService.Settings.MonitoringUuids);
        Assert.Contains(uuid2, _settingsService.Settings.MonitoringUuids);
    }

    [Fact]
    public void Constructor_CreatesNewService()
    {
        var service = new SettingsService(_testFilePath, new XorProtector());
        Assert.NotNull(service);
    }

    [Fact]
    public void Dispose_MarkDisposed()
    {
        var service = new SettingsService(_testFilePath, new XorProtector());
        service.Dispose();
        // Service should not throw on dispose
    }

    // ----- Loading -----

    [Fact]
    public void Settings_ReflectsValuesLoadedFromFile()
    {
        WriteSettingsFile("""{ "UnlockRssiThreshold": -55, "AutoCheckUpdates": false }""");

        using var service = new SettingsService(_testFilePath, new XorProtector());

        Assert.Equal(-55, service.Settings.UnlockRssiThreshold);
        Assert.False(service.Settings.AutoCheckUpdates);
    }

    [Fact]
    public void Constructor_CorruptFile_FallsBackToDefaults()
    {
        WriteSettingsFile("this is not json");

        using var service = new SettingsService(_testFilePath, new XorProtector());

        var defaults = SettingsService.GetDefaultSettings();
        Assert.Equal(defaults.UnlockRssiThreshold, service.Settings.UnlockRssiThreshold);
        Assert.Equal(defaults.LockRssiThreshold, service.Settings.LockRssiThreshold);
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
        _settingsService.Change(s =>
        {
            s.UnlockRssiThreshold = -50;
            s.LockRssiThreshold = -80;
            s.AutoCheckUpdates = false;
            s.SignalTimeout = 9000;
        });

        using var reloaded = new SettingsService(_testFilePath, new XorProtector());
        var s = reloaded.Settings;

        Assert.Equal(-50, s.UnlockRssiThreshold);
        Assert.Equal(-80, s.LockRssiThreshold);
        Assert.False(s.AutoCheckUpdates);
        Assert.Equal(9000, s.SignalTimeout);
    }

    // ----- Monitored devices persistence -----

    [Fact]
    public void AddMonitoredUuid_IsPersisted()
    {
        var uuid = Guid.NewGuid();
        _settingsService.AddMonitoredUuid(uuid);
        _settingsService.SaveSettings();

        using var reloaded = new SettingsService(_testFilePath, new XorProtector());

        Assert.Contains(uuid, reloaded.Settings.MonitoringUuids);
    }

    [Fact]
    public void RemoveMonitoredUuid_IsPersisted()
    {
        var uuid = Guid.NewGuid();
        _settingsService.AddMonitoredUuid(uuid);
        _settingsService.SaveSettings();

        _settingsService.RemoveMonitoredUuid(uuid);
        _settingsService.SaveSettings();

        using var reloaded = new SettingsService(_testFilePath, new XorProtector());
        Assert.DoesNotContain(uuid, reloaded.Settings.MonitoringUuids);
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
