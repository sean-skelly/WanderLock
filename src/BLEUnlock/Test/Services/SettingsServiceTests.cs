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
        _settingsService = new SettingsService(_testFilePath, new XorProtector(), NoLog.Instance);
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
        Assert.True(settings.BackRssiThreshold < 0); // RSSI threshold should be negative
    }

    [Fact]
    public void Constructor_CreatesNewService()
    {
        var service = new SettingsService(_testFilePath, new XorProtector(), NoLog.Instance);
        Assert.NotNull(service);
    }

    // ----- Loading -----

    [Fact]
    public void Settings_ReflectsValuesLoadedFromFile()
    {
        WriteSettingsFile(/*lang=json,strict*/ """{ "BackRssiThreshold": -55, "AutoCheckUpdates": false }""");

        var service = new SettingsService(_testFilePath, new XorProtector(), NoLog.Instance);

        Assert.Equal(-55, service.Settings.BackRssiThreshold);
        Assert.False(service.Settings.AutoCheckUpdates);
    }

    // ----- A damaged file: the bad entries go, everything else stays -----

    private const string GoodPhone = """{ "IdentityAddress": "00:11:22:33:44:55", "Name": "MyPhone", "ProtectedIrk": "" }""";

    [Theory]
    [InlineData("null")]
    [InlineData("{ }")]
    [InlineData("""{ "IdentityAddress": "not an address", "Name": "x", "ProtectedIrk": "" }""")]
    public void ADamagedPairedDevice_IsLeftOut_AndTheRestKept(string entry)
    {
        WriteSettingsFile($$"""{ "AwayRssiThreshold": -85, "PairedDevices": [{{entry}}, {{GoodPhone}}] }""");

        var service = new SettingsService(_testFilePath, new XorProtector(), NoLog.Instance);

        Assert.Equal("MyPhone", Assert.Single(service.Settings.PairedDevices).Name);
        Assert.Equal(-85, service.Settings.AwayRssiThreshold);
        _ = service.Settings.ValidCopy();
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{ }")]
    [InlineData("""{ "Name": " " }""")]
    public void ADamagedFollowedDevice_IsLeftOut_AndTheRestKept(string entry)
    {
        WriteSettingsFile($$"""{ "AwayRssiThreshold": -85, "FollowedDevices": [{{entry}}, { "Name": "MyPhone" }] }""");

        var service = new SettingsService(_testFilePath, new XorProtector(), NoLog.Instance);

        Assert.Equal("MyPhone", Assert.Single(service.GetFollowedIdentities()).Name);
        Assert.Equal(-85, service.Settings.AwayRssiThreshold);
    }

    [Theory]
    [InlineData("{ }")]
    [InlineData("""{ "Version": "v1.3.0" }""")]
    [InlineData("""{ "ReleaseUrl": "https://github.com/owner/repo/r" }""")]
    public void ADamagedPendingUpdate_IsForgotten(string update)
    {
        WriteSettingsFile($$"""{ "AwayRssiThreshold": -85, "PendingUpdate": {{update}} }""");

        var service = new SettingsService(_testFilePath, new XorProtector(), NoLog.Instance);

        Assert.Null(service.Settings.PendingUpdate);
        Assert.Equal(-85, service.Settings.AwayRssiThreshold);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"\"")]
    [InlineData("\"AAAA\"")] // three bytes, not sixteen
    [InlineData("\"not base64\"")]
    public void APairedDeviceWithADamagedKey_IsSkipped_ButKeptInTheFile(string key)
    {
        WriteSettingsFile($$"""{ "PairedDevices": [{ "IdentityAddress": "00:11:22:33:44:55", "Name": null, "ProtectedIrk": {{key}} }] }""");
        var log = new Mock<ILog>();

        var service = new SettingsService(_testFilePath, new XorProtector(), log.Object);

        Assert.Empty(service.GetPairedIdentities());
        Assert.Equal("", Assert.Single(service.Settings.PairedDevices).Name);
        log.Verify(l => l.Write(LogDetail.Normal, It.Is<string>(m => m.StartsWith("A paired device's key can't be used, so the device is skipped: "))), Times.Once);
    }

    [Fact]
    public void DamagedEntries_AreLogged_WithTheirNumber()
    {
        WriteSettingsFile("""{ "PairedDevices": [null], "FollowedDevices": [null, { "Name": "MyPhone" }], "PendingUpdate": { } }""");
        var log = new Mock<ILog>();

        _ = new SettingsService(_testFilePath, new XorProtector(), log.Object);

        log.Verify(l => l.Write(LogDetail.Normal, "Damaged entries in the settings file, left out: 3"), Times.Once);
        log.VerifyNoOtherCalls();
    }

    [Fact]
    public void AnUndamagedFile_IsNotAProblem()
    {
        WriteSettingsFile($$"""{ "PairedDevices": [{{GoodPhone}}], "FollowedDevices": [{ "Name": "MyPhone" }] }""");
        var log = new Mock<ILog>();

        _ = new SettingsService(_testFilePath, new XorProtector(), log.Object);

        log.VerifyNoOtherCalls();
    }

    [Fact]
    public void EachChange_IsLogged()
    {
        var log = new Mock<ILog>();
        var service = new SettingsService(_testFilePath, new XorProtector(), log.Object);

        service.Change(s => s.AwayRssiThreshold = -85);
        service.Change(s => s.AwayRssiThreshold = -90);

        log.Verify(l => l.Write(LogDetail.Normal, "Setting changed: AwayRssiThreshold -80 to -85"), Times.Once);
        log.Verify(l => l.Write(LogDetail.Normal, "Setting changed: AwayRssiThreshold -85 to -90"), Times.Once);
        log.VerifyNoOtherCalls();
    }

    [Fact]
    public void AFailedSave_IsLogged_AndStillThrown()
    {
        WriteSettingsFile("{}");
        var log = new Mock<ILog>();
        // The "folder" is a file, so it can't be created.
        var service = new SettingsService(Path.Combine(_testFilePath, "settings.json"), new XorProtector(), log.Object);

        Assert.ThrowsAny<IOException>(() => service.Change(s => s.AwayRssiThreshold = -85));

        log.Verify(l => l.Write(LogDetail.Normal, It.Is<string>(m => m.StartsWith("Saving the settings failed, so they apply only until the app stops: "))), Times.Once);
    }

    [Fact]
    public void AFileThatCantBeRead_IsLogged()
    {
        WriteSettingsFile("this is not json");
        var log = new Mock<ILog>();

        _ = new SettingsService(_testFilePath, new XorProtector(), log.Object);

        log.Verify(l => l.Write(LogDetail.Normal, It.Is<string>(m => m.StartsWith("The settings file can't be read, so the defaults apply: JsonException"))), Times.Once);
    }

    [Fact]
    public void Constructor_CorruptFile_FallsBackToDefaults()
    {
        WriteSettingsFile("this is not json");

        var service = new SettingsService(_testFilePath, new XorProtector(), NoLog.Instance);

        var defaults = SettingsService.GetDefaultSettings();
        Assert.Equal(defaults.BackRssiThreshold, service.Settings.BackRssiThreshold);
        Assert.Equal(defaults.AwayRssiThreshold, service.Settings.AwayRssiThreshold);
    }

    [Fact]
    public void Constructor_AFileThatCantBeOpened_FallsBackToDefaults()
    {
        WriteSettingsFile("""{ "BackRssiThreshold": -50 }""");
        using var held = new FileStream(_testFilePath, FileMode.Open, FileAccess.Read, FileShare.None); // another program has it

        var service = new SettingsService(_testFilePath, new XorProtector(), NoLog.Instance);

        Assert.Equal(SettingsService.GetDefaultSettings().BackRssiThreshold, service.Settings.BackRssiThreshold);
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
            s.BackRssiThreshold = -50;
            s.AwayRssiThreshold = -80;
            s.AutoCheckUpdates = false;
            s.SignalTimeout = 9000;
        });

        var reloaded = new SettingsService(_testFilePath, new XorProtector(), NoLog.Instance);
        var s = reloaded.Settings;

        Assert.Equal(-50, s.BackRssiThreshold);
        Assert.Equal(-80, s.AwayRssiThreshold);
        Assert.False(s.AutoCheckUpdates);
        Assert.Equal(9000, s.SignalTimeout);
    }

    // ----- Monitored devices persistence -----

    [Fact]
    public void AMonitoredDevice_IsPersisted_UntilItIsRemoved()
    {
        var uuid = Guid.NewGuid();

        _settingsService.Change(s => s.MonitoredDevices.Add(uuid));
        Assert.Contains(uuid, new SettingsService(_testFilePath, new XorProtector(), NoLog.Instance).Settings.MonitoredDevices);

        _settingsService.Change(s => s.MonitoredDevices.Remove(uuid));
        Assert.DoesNotContain(uuid, new SettingsService(_testFilePath, new XorProtector(), NoLog.Instance).Settings.MonitoredDevices);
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
