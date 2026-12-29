namespace BLEUnlock.Test.Services;

/// <summary>
/// <see cref="SettingsService.Change"/> is the one way to change settings: it validates, replaces the settings
/// as a whole, reports the change to its listener (<see cref="SettingsService.Listen"/>) and saves.
/// </summary>
public sealed class SettingsChangeTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BLEUnlockWinTests", Guid.NewGuid().ToString("N"));
    private string SettingsPath => Path.Combine(_dir, "settings.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void Change_AppliesRaisesAndSaves()
    {
        var service = new SettingsService(SettingsPath, new XorProtector(), NoLog.Instance);
        var raised = 0;
        using var listening = service.Listen(() =>
        {
            raised++;
            Assert.Equal(-85, service.Settings.AwayRssiThreshold); // already applied when reported
        });

        service.Change(s => s.AwayRssiThreshold = -85);

        Assert.Equal(1, raised);
        var reloaded = new SettingsService(SettingsPath, new XorProtector(), NoLog.Instance);
        Assert.Equal(-85, reloaded.Settings.AwayRssiThreshold);
    }

    [Fact]
    public void Change_ReplacesTheSettingsObject()
    {
        var service = new SettingsService(SettingsPath, new XorProtector(), NoLog.Instance);
        var before = service.Settings;

        service.Change(s => s.NotifyOnLock = false);

        Assert.NotSame(before, service.Settings);
        Assert.True(before.NotifyOnLock); // a held reference never changes under its holder
    }

    [Fact]
    public void Change_KeepsEverySetting()
    {
        var service = new SettingsService(SettingsPath, new XorProtector(), NoLog.Instance);
        service.Change(s => s.MonitoredDevices.Add(Guid.NewGuid()));

        service.Change(s =>
        {
            s.AwayAfter = 1234;
            s.TurnOffDisplayWhenAway = true;
            s.MinimumRssi = null;
            s.LockWhenAway = false;
        });

        var reloaded = new SettingsService(SettingsPath, new XorProtector(), NoLog.Instance);
        var r = reloaded.Settings;
        Assert.Equal(1234, r.AwayAfter);
        Assert.True(r.TurnOffDisplayWhenAway);
        Assert.Null(r.MinimumRssi);
        Assert.False(r.LockWhenAway);
        Assert.Single(r.MonitoredDevices);
    }

    [Fact]
    public void Change_Invalid_ThrowsAndChangesNothing()
    {
        var service = new SettingsService(SettingsPath, new XorProtector(), NoLog.Instance);
        var raised = 0;
        using var listening = service.Listen(() => raised++);

        Assert.Throws<ArgumentOutOfRangeException>(() => service.Change(s => s.AwayRssiThreshold = -10));

        Assert.Equal(new Settings().AwayRssiThreshold, service.Settings.AwayRssiThreshold);
        Assert.Equal(0, raised);
        Assert.False(File.Exists(SettingsPath));
    }

    [Fact]
    public void Change_WhenSavingFails_StillAppliesAndRaises_ThenThrows()
    {
        Directory.CreateDirectory(SettingsPath); // a folder where the file should be: writing it fails
        var service = new SettingsService(SettingsPath, new XorProtector(), NoLog.Instance);
        var raised = 0;
        using var listening = service.Listen(() => raised++);

        var error = Record.Exception(() => service.Change(s => s.NotifyOnLock = false));
        Assert.True(error is IOException or UnauthorizedAccessException, error?.GetType().Name);

        Assert.False(service.Settings.NotifyOnLock);
        Assert.Equal(1, raised);
    }

    [Fact]
    public void Load_InvalidValues_FallBackToDefaults_KeepingDevices()
    {
        var device = Guid.NewGuid();
        Directory.CreateDirectory(_dir);
        File.WriteAllText(SettingsPath,
            $$"""{ "BackRssiThreshold": -90, "AwayRssiThreshold": -50, "MonitoredDevices": ["{{device}}"] }""");

        var service = new SettingsService(SettingsPath, new XorProtector(), NoLog.Instance);

        Assert.Equal(new Settings().BackRssiThreshold, service.Settings.BackRssiThreshold);
        Assert.Equal(new Settings().AwayRssiThreshold, service.Settings.AwayRssiThreshold);
        Assert.Contains(device, service.Settings.MonitoredDevices);
    }

    [Fact]
    public void Load_AnInvalidValue_ResetsOnlyThatValue()
    {
        // Resetting everything would turn unlocking back on for a user who turned it off.
        Directory.CreateDirectory(_dir);
        File.WriteAllText(SettingsPath,
            /*lang=json,strict*/ """{ "UnlockWhenBack": false, "PauseMediaWhileLocked": true, "AwayAfter": 9000, "MinimumRssi": 5 }""");

        var settings = new SettingsService(SettingsPath, new XorProtector(), NoLog.Instance).Settings;

        Assert.Equal(new Settings().MinimumRssi, settings.MinimumRssi);
        Assert.False(settings.UnlockWhenBack);
        Assert.True(settings.PauseMediaWhileLocked);
        Assert.Equal(9000, settings.AwayAfter);
    }
}
