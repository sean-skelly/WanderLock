namespace WanderLock.Test.Services;

public sealed class SettingsServiceTests
{
    private readonly InMemorySettingsStore _store = new();
    private readonly SettingsService _settingsService;

    public SettingsServiceTests() => _settingsService = new SettingsService(_store, NoLog.Instance);

    [Fact]
    public void Constructor_RejectsNullArguments()
    {
        Assert.Throws<ArgumentNullException>(() => new SettingsService(null!, NoLog.Instance));
        Assert.Throws<ArgumentNullException>(() => new SettingsService(_store, null!));
    }

    [Fact]
    public void GetDefaultSettings_ReturnsValidSettings()
    {
        var settings = SettingsService.GetDefaultSettings();

        Assert.NotNull(settings);
        Assert.True(settings.BackRssiThreshold < 0); // RSSI threshold should be negative
    }

    [Fact]
    public void WithNothingSaved_TheDefaultsApply_AndNothingIsLogged()
    {
        var log = new Mock<ILog>();

        var service = new SettingsService(_store, log.Object);

        Assert.Equal(new Settings().AwayRssiThreshold, service.Settings.AwayRssiThreshold);
        Assert.Null(_store.Json); // saved only once something changes
        log.VerifyNoOtherCalls();
    }

    // ----- Loading -----

    [Fact]
    public void Settings_ReflectsValuesLoadedFromFile()
    {
        _store.Json = /*lang=json,strict*/ """{ "BackRssiThreshold": -55, "NotifyOnLock": false }""";

        var service = new SettingsService(_store, NoLog.Instance);

        Assert.Equal(-55, service.Settings.BackRssiThreshold);
        Assert.False(service.Settings.NotifyOnLock);
    }

    // ----- A damaged file: the bad entries go, everything else stays -----

    [Theory]
    [InlineData("null")]
    [InlineData("{ }")]
    [InlineData(/*lang=json,strict*/ """{ "Name": " " }""")]
    public void ADamagedFollowedDevice_IsLeftOut_AndTheRestKept(string entry)
    {
        _store.Json = $$"""{ "AwayRssiThreshold": -85, "FollowedDevices": [{{entry}}, { "Name": "MyPhone" }] }""";

        var service = new SettingsService(_store, NoLog.Instance);

        Assert.Equal("MyPhone", Assert.Single(service.GetFollowedIdentities()).Name);
        Assert.Equal(-85, service.Settings.AwayRssiThreshold);
    }

    [Theory]
    [InlineData("{ }")]
    [InlineData(/*lang=json,strict*/ """{ "Version": "v1.3.0" }""")]
    [InlineData(/*lang=json,strict*/ """{ "ReleaseUrl": "https://github.com/owner/repo/r" }""")]
    public void ADamagedPendingUpdate_IsForgotten(string update)
    {
        _store.Json = $$"""{ "AwayRssiThreshold": -85, "PendingUpdate": {{update}} }""";

        var service = new SettingsService(_store, NoLog.Instance);

        Assert.Null(service.Settings.PendingUpdate);
        Assert.Equal(-85, service.Settings.AwayRssiThreshold);
    }

    [Fact]
    public void DamagedEntries_AreLogged()
    {
        _store.Json = /*lang=json,strict*/ """{ "FollowedDevices": [null, { "Name": "MyPhone" }], "PendingUpdate": { } }""";
        var log = new Mock<ILog>();

        _ = new SettingsService(_store, log.Object);

        log.Verify(l => l.Write(LogDetail.Normal, "Not understood in the settings, so left as they are and not used: PendingUpdate, FollowedDevices"), Times.Once);
        log.VerifyNoOtherCalls();
    }

    [Fact]
    public void AnUndamagedFile_IsNotAProblem()
    {
        _store.Json = /*lang=json,strict*/ """{ "FollowedDevices": [{ "Name": "MyPhone" }] }""";
        var log = new Mock<ILog>();

        _ = new SettingsService(_store, log.Object);

        log.VerifyNoOtherCalls();
    }

    [Fact]
    public void EachChange_IsLogged()
    {
        var log = new Mock<ILog>();
        var service = new SettingsService(_store, log.Object);

        service.Change(s => s.AwayRssiThreshold = -85);
        service.Change(s => s.AwayRssiThreshold = -90);

        log.Verify(l => l.Write(LogDetail.Normal, "Setting changed: AwayRssiThreshold -80 to -85"), Times.Once);
        log.Verify(l => l.Write(LogDetail.Normal, "Setting changed: AwayRssiThreshold -85 to -90"), Times.Once);
        log.VerifyNoOtherCalls();
    }

    [Fact]
    public void AFailedSave_IsLogged_AndSaysWhy()
    {
        var log = new Mock<ILog>();
        var service = new SettingsService(_store, log.Object);
        _store.WriteError = new IOException("The disk is full.");

        Assert.Equal("The disk is full.", service.Change(s => s.AwayRssiThreshold = -85));

        log.Verify(l => l.Write(LogDetail.Normal, It.Is<string>(m => m.StartsWith("Saving the settings failed, so they apply only until the app stops: "))), Times.Once);
    }

    [Fact]
    public void AFileThatCantBeRead_IsLogged()
    {
        _store.Json = "this is not json";
        var log = new Mock<ILog>();

        _ = new SettingsService(_store, log.Object);

        log.Verify(l => l.Write(LogDetail.Normal, It.Is<string>(m => m.StartsWith("The settings file can't be read, so the defaults apply: JsonException"))), Times.Once);
    }

    [Fact]
    public void Constructor_CorruptFile_FallsBackToDefaults()
    {
        _store.Json = "this is not json";

        var service = new SettingsService(_store, NoLog.Instance);

        var defaults = SettingsService.GetDefaultSettings();
        Assert.Equal(defaults.BackRssiThreshold, service.Settings.BackRssiThreshold);
        Assert.Equal(defaults.AwayRssiThreshold, service.Settings.AwayRssiThreshold);
    }

    [Fact]
    public void Constructor_AFileThatCantBeOpened_FallsBackToDefaults()
    {
        _store.Json = /*lang=json,strict*/ """{ "BackRssiThreshold": -50 }""";
        _store.ReadError = new IOException("Another program has it.");

        var service = new SettingsService(_store, NoLog.Instance);

        Assert.Equal(SettingsService.GetDefaultSettings().BackRssiThreshold, service.Settings.BackRssiThreshold);
    }

    // ----- A file that can't be read: the next save replaces it, so it is backed up -----

    [Fact]
    public void WhatCantBeRead_IsBackedUp_BeforeTheFirstSaveReplacesIt()
    {
        _store.Json = """{ "MonitoredDevices": ["1a2b3c4d-""";
        var log = new Mock<ILog>();
        var service = new SettingsService(_store, log.Object);
        Assert.Null(_store.Backup); // nothing is lost until something is saved

        service.Change(s => s.AwayRssiThreshold = -85);
        service.Change(s => s.AwayRssiThreshold = -90);

        Assert.Equal("""{ "MonitoredDevices": ["1a2b3c4d-""", _store.Backup); // and not what the first save wrote
        Assert.Equal(-90, new SettingsService(_store, NoLog.Instance).Settings.AwayRssiThreshold);
        log.Verify(l => l.Write(LogDetail.Normal, "Backed up the settings file that couldn't be read"), Times.Once);
    }

    [Fact]
    public void AFileHeldAtTheStart_IsBackedUp_OnceItIsFree()
    {
        _store.Json = /*lang=json,strict*/ """{ "BackRssiThreshold": -50 }""";
        _store.ReadError = new IOException("Another program has it.");
        var service = new SettingsService(_store, NoLog.Instance);

        _store.ReadError = null;
        service.Change(s => s.NotifyOnLock = false);

        Assert.Equal(/*lang=json,strict*/ """{ "BackRssiThreshold": -50 }""", _store.Backup);
    }

    [Fact]
    public void WhatCantBeBackedUp_IsNotReplaced()
    {
        _store.Json = /*lang=json,strict*/ """{ "BackRssiThreshold": -50 }""";
        _store.ReadError = new IOException("Another program has it.");
        var service = new SettingsService(_store, NoLog.Instance);

        Assert.Equal("Another program has it.", service.Change(s => s.NotifyOnLock = false));

        Assert.Equal(/*lang=json,strict*/ """{ "BackRssiThreshold": -50 }""", _store.Json);
        Assert.False(service.Settings.NotifyOnLock); // applied until the app stops, like any change that can't be saved
    }

    [Theory]
    [InlineData(null)]
    [InlineData(/*lang=json,strict*/ """{ "BackRssiThreshold": -50 }""")]
    public void WithoutAProblem_NoBackupIsMade(string? saved)
    {
        _store.Json = saved;

        new SettingsService(_store, NoLog.Instance).Change(s => s.NotifyOnLock = false);

        Assert.Null(_store.Backup);
    }

    // ----- Saving -----

    [Fact]
    public void Change_RoundTripsTheSettings()
    {
        _settingsService.Change(s =>
        {
            s.BackRssiThreshold = -50;
            s.AwayRssiThreshold = -80;
            s.CheckForUpdatesAutomatically = true;
            s.SignalTimeout = 9000;
        });

        var reloaded = new SettingsService(_store, NoLog.Instance);
        var s = reloaded.Settings;

        Assert.Equal(-50, s.BackRssiThreshold);
        Assert.Equal(-80, s.AwayRssiThreshold);
        Assert.True(s.CheckForUpdatesAutomatically);
        Assert.Equal(9000, s.SignalTimeout);
    }

    // ----- Monitored devices persistence -----

    [Fact]
    public void AMonitoredDevice_IsPersisted_UntilItIsRemoved()
    {
        var uuid = Guid.NewGuid();

        _settingsService.Change(s => s.MonitoredDevices.Add(uuid));
        Assert.Contains(uuid, new SettingsService(_store, NoLog.Instance).Settings.MonitoredDevices);

        _settingsService.Change(s => s.MonitoredDevices.Remove(uuid));
        Assert.DoesNotContain(uuid, new SettingsService(_store, NoLog.Instance).Settings.MonitoredDevices);
    }
}
