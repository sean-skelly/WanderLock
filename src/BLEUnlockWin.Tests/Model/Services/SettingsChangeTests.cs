using BLEUnlockWin.Model;
using BLEUnlockWin.Model.Services;
using Xunit;

namespace BLEUnlockWin.Tests.Model.Services;

/// <summary>
/// <see cref="SettingsService.Change"/> is the one way to change settings: it validates, replaces the settings
/// as a whole, raises <see cref="SettingsService.SettingsChanged"/> and saves.
/// </summary>
public class SettingsChangeTests : IDisposable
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
        using var service = new SettingsService(SettingsPath, new XorProtector());
        var raised = 0;
        service.SettingsChanged += (_, _) =>
        {
            raised++;
            Assert.Equal(-85, service.Settings.LockRssiThreshold); // already applied when raised
        };

        service.Change(s => s.LockRssiThreshold = -85);

        Assert.Equal(1, raised);
        using var reloaded = new SettingsService(SettingsPath, new XorProtector());
        Assert.Equal(-85, reloaded.Settings.LockRssiThreshold);
    }

    [Fact]
    public void Change_ReplacesTheSettingsObject()
    {
        using var service = new SettingsService(SettingsPath, new XorProtector());
        var before = service.Settings;

        service.Change(s => s.NotifyOnLock = false);

        Assert.NotSame(before, service.Settings);
        Assert.True(before.NotifyOnLock); // a held reference never changes under its holder
    }

    [Fact]
    public void Change_KeepsEverySetting()
    {
        using var service = new SettingsService(SettingsPath, new XorProtector());
        service.AddMonitoredUuid(Guid.NewGuid());

        service.Change(s =>
        {
            s.DelayToLock = 1234;
            s.UnlockStrategy = UnlockStrategy.BlankScreen;
            s.MinimumRssi = null;
            s.LockEnabled = false;
        });

        using var reloaded = new SettingsService(SettingsPath, new XorProtector());
        var r = reloaded.Settings;
        Assert.Equal(1234, r.DelayToLock);
        Assert.Equal(UnlockStrategy.BlankScreen, r.UnlockStrategy);
        Assert.Null(r.MinimumRssi);
        Assert.False(r.LockEnabled);
        Assert.Single(r.MonitoringUuids);
    }

    [Fact]
    public void Change_Invalid_ThrowsAndChangesNothing()
    {
        using var service = new SettingsService(SettingsPath, new XorProtector());
        var raised = 0;
        service.SettingsChanged += (_, _) => raised++;

        Assert.Throws<ArgumentOutOfRangeException>(() => service.Change(s => s.LockRssiThreshold = -10));

        Assert.Equal(new Settings().LockRssiThreshold, service.Settings.LockRssiThreshold);
        Assert.Equal(0, raised);
        Assert.False(File.Exists(SettingsPath));
    }

    [Fact]
    public void Change_WhenSavingFails_StillAppliesAndRaises_ThenThrows()
    {
        Directory.CreateDirectory(SettingsPath); // a folder where the file should be: writing it fails
        using var service = new SettingsService(SettingsPath, new XorProtector());
        var raised = 0;
        service.SettingsChanged += (_, _) => raised++;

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
            $$"""{ "UnlockRssiThreshold": -90, "LockRssiThreshold": -50, "MonitoringUuids": ["{{device}}"] }""");

        using var service = new SettingsService(SettingsPath, new XorProtector());

        Assert.Equal(new Settings().UnlockRssiThreshold, service.Settings.UnlockRssiThreshold);
        Assert.Equal(new Settings().LockRssiThreshold, service.Settings.LockRssiThreshold);
        Assert.Contains(device, service.Settings.MonitoringUuids);
    }
}
