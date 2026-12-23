namespace BLEUnlock.Test.Services;

public sealed class SettingsServiceTests : IDisposable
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
    public void Constructor_CreatesNewService()
    {
        var service = new SettingsService(_testFilePath, new XorProtector());
        Assert.NotNull(service);
    }

    // ----- Loading -----

    [Fact]
    public void Settings_ReflectsValuesLoadedFromFile()
    {
        WriteSettingsFile(/*lang=json,strict*/ """{ "UnlockRssiThreshold": -55, "AutoCheckUpdates": false }""");

        var service = new SettingsService(_testFilePath, new XorProtector());

        Assert.Equal(-55, service.Settings.UnlockRssiThreshold);
        Assert.False(service.Settings.AutoCheckUpdates);
    }

    [Fact]
    public void Constructor_CorruptFile_FallsBackToDefaults()
    {
        WriteSettingsFile("this is not json");

        var service = new SettingsService(_testFilePath, new XorProtector());

        var defaults = SettingsService.GetDefaultSettings();
        Assert.Equal(defaults.UnlockRssiThreshold, service.Settings.UnlockRssiThreshold);
        Assert.Equal(defaults.LockRssiThreshold, service.Settings.LockRssiThreshold);
    }

    [Fact]
    public void Constructor_AFileThatCantBeOpened_FallsBackToDefaults()
    {
        WriteSettingsFile("""{ "UnlockRssiThreshold": -50 }""");
        using var held = new FileStream(_testFilePath, FileMode.Open, FileAccess.Read, FileShare.None); // another program has it

        var service = new SettingsService(_testFilePath, new XorProtector());

        Assert.Equal(SettingsService.GetDefaultSettings().UnlockRssiThreshold, service.Settings.UnlockRssiThreshold);
    }

    // ----- Saving -----

    [Fact]
    public void Change_CreatesMissingDirectory()
    {
        Assert.False(Directory.Exists(_testDir));

        _settingsService.Change(s => s.NotifyOnLock = false);

        Assert.True(File.Exists(_testFilePath));
    }

    [Fact]
    public void Change_RoundTripsTheSettings()
    {
        _settingsService.Change(s =>
        {
            s.UnlockRssiThreshold = -50;
            s.LockRssiThreshold = -80;
            s.AutoCheckUpdates = false;
            s.SignalTimeout = 9000;
        });

        var reloaded = new SettingsService(_testFilePath, new XorProtector());
        var s = reloaded.Settings;

        Assert.Equal(-50, s.UnlockRssiThreshold);
        Assert.Equal(-80, s.LockRssiThreshold);
        Assert.False(s.AutoCheckUpdates);
        Assert.Equal(9000, s.SignalTimeout);
    }

    // ----- Monitored devices persistence -----

    [Fact]
    public void AMonitoredDevice_IsPersisted_UntilItIsRemoved()
    {
        var uuid = Guid.NewGuid();

        _settingsService.Change(s => s.MonitoringUuids.Add(uuid));
        Assert.Contains(uuid, new SettingsService(_testFilePath, new XorProtector()).Settings.MonitoringUuids);

        _settingsService.Change(s => s.MonitoringUuids.Remove(uuid));
        Assert.DoesNotContain(uuid, new SettingsService(_testFilePath, new XorProtector()).Settings.MonitoringUuids);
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
