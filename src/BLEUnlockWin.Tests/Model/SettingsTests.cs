using System.Text.Json;
using BLEUnlockWin.Model;
using BLEUnlockWin.Model.Services;
using Xunit;

namespace BLEUnlockWin.Tests.Model;

/// <summary>
/// Settings defaults follow the macOS app (BLE.swift); validation guards the automation engine's inputs.
/// </summary>
public class SettingsTests
{
    [Fact]
    public void Defaults_MatchMacApp()
    {
        var settings = new Settings();

        Assert.Equal(-60, settings.UnlockRssiThreshold);
        Assert.Equal(-80, settings.LockRssiThreshold);
        Assert.Equal(5000, settings.DelayToLock);
        Assert.Equal(60000, settings.SignalTimeout);
        Assert.True(settings.LockOnSignalLoss);
        Assert.False(settings.PreventLockWhileActive);
        Assert.Equal(UnlockDeviceLogic.AnyClose, settings.UnlockDeviceLogic);
        Assert.Equal(LockDeviceLogic.AllAway, settings.LockDeviceLogic);
        Assert.Equal(UnlockStrategy.LockWorkstation, settings.UnlockStrategy); // PLAN §4 Risk 1: default A
    }

    [Fact]
    public void Phase9Defaults_MatchMacApp()
    {
        var settings = new Settings();

        Assert.Equal(-70, settings.MinimumRssi);        // BLE.swift thresholdRSSI
        Assert.False(settings.TurnOffScreenOnLock);     // "sleepDisplay"
        Assert.False(settings.UseScreensaverToLock);    // "screensaver"
        Assert.False(settings.PauseMediaWhileLocked);   // "pauseItunes"
        Assert.True(settings.NotifyOnLock);             // the macOS app always notifies
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    public void Validate_RejectsANonNegativeMinimumRssi(int minimum)
    {
        var ex = Assert.Throws<ArgumentOutOfRangeException>(new Settings { MinimumRssi = minimum }.Validate);
        Assert.Equal(nameof(Settings.MinimumRssi), ex.ParamName);
    }

    [Fact]
    public void Validate_AllowsNoMinimumRssi()
    {
        new Settings { MinimumRssi = null }.Validate();
    }

    [Fact]
    public void UpdateSettings_CopiesPhase9Settings()
    {
        var path = Path.Combine(Path.GetTempPath(), "BLEUnlockWinTests", Guid.NewGuid().ToString("N"), "settings.json");
        using var service = new SettingsService(path, new BleService(TimeSpan.Zero));

        service.UpdateSettings(new Settings
        {
            MinimumRssi = null,
            TurnOffScreenOnLock = true,
            UseScreensaverToLock = true,
            PauseMediaWhileLocked = true,
            NotifyOnLock = false,
        });

        var s = service.Settings;
        Assert.Null(s.MinimumRssi);
        Assert.True(s.TurnOffScreenOnLock);
        Assert.True(s.UseScreensaverToLock);
        Assert.True(s.PauseMediaWhileLocked);
        Assert.False(s.NotifyOnLock);
    }

    [Fact]
    public void NoMinimumRssi_RoundTripsThroughJson()
    {
        var loaded = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(new Settings { MinimumRssi = null }))!;

        Assert.Null(loaded.MinimumRssi);
    }

    [Fact]
    public void GetDefaultSettings_MatchesNewSettings()
    {
        var defaults = SettingsService.GetDefaultSettings();

        Assert.Equal(
            JsonSerializer.Serialize(new Settings()),
            JsonSerializer.Serialize(defaults));
    }

    [Fact]
    public void Validate_AcceptsDefaults()
    {
        new Settings().Validate();
    }

    [Theory]
    [InlineData(0, -80, 5000, 60000, nameof(Settings.UnlockRssiThreshold))]
    [InlineData(-60, -50, 5000, 60000, nameof(Settings.LockRssiThreshold))]
    [InlineData(-60, -80, -1, 60000, nameof(Settings.DelayToLock))]
    [InlineData(-60, -80, 5000, 0, nameof(Settings.SignalTimeout))]
    public void Validate_RejectsOutOfRangeValues(int unlock, int lockRssi, int delay, int timeout, string expectedParam)
    {
        var settings = new Settings
        {
            UnlockRssiThreshold = unlock,
            LockRssiThreshold = lockRssi,
            DelayToLock = delay,
            SignalTimeout = timeout,
        };

        var ex = Assert.Throws<ArgumentOutOfRangeException>(settings.Validate);
        Assert.Equal(expectedParam, ex.ParamName);
    }

    [Fact]
    public void Validate_AllowsZeroDelayToLock()
    {
        new Settings { DelayToLock = 0 }.Validate();
    }

    [Fact]
    public void DurationProperties_ConvertMilliseconds()
    {
        var settings = new Settings { DelayToLock = 1500, SignalTimeout = 30000 };

        Assert.Equal(TimeSpan.FromSeconds(1.5), settings.DelayToLockDuration);
        Assert.Equal(TimeSpan.FromSeconds(30), settings.SignalTimeoutDuration);
    }

    [Fact]
    public void DurationProperties_AreNotSerialized()
    {
        var json = JsonSerializer.Serialize(new Settings());

        Assert.DoesNotContain("Duration", json);
    }

    [Fact]
    public void Enums_RoundTripThroughJson()
    {
        var json = JsonSerializer.Serialize(new Settings
        {
            UnlockDeviceLogic = UnlockDeviceLogic.AllClose,
            LockDeviceLogic = LockDeviceLogic.AnyAway,
        });

        var loaded = JsonSerializer.Deserialize<Settings>(json)!;

        Assert.Equal(UnlockDeviceLogic.AllClose, loaded.UnlockDeviceLogic);
        Assert.Equal(LockDeviceLogic.AnyAway, loaded.LockDeviceLogic);
    }

    [Fact]
    public void UpdateSettings_CopiesAutomationSettings()
    {
        var path = Path.Combine(Path.GetTempPath(), "BLEUnlockWinTests", Guid.NewGuid().ToString("N"), "settings.json");
        using var service = new SettingsService(path, new BleService(TimeSpan.Zero));

        service.UpdateSettings(new Settings
        {
            DelayToLock = 1234,
            LockOnSignalLoss = false,
            PreventLockWhileActive = true,
            UnlockDeviceLogic = UnlockDeviceLogic.AllClose,
            LockDeviceLogic = LockDeviceLogic.AnyAway,
            UnlockStrategy = UnlockStrategy.BlankScreen,
        });

        var s = service.Settings;
        Assert.Equal(UnlockStrategy.BlankScreen, s.UnlockStrategy);
        Assert.Equal(1234, s.DelayToLock);
        Assert.False(s.LockOnSignalLoss);
        Assert.True(s.PreventLockWhileActive);
        Assert.Equal(UnlockDeviceLogic.AllClose, s.UnlockDeviceLogic);
        Assert.Equal(LockDeviceLogic.AnyAway, s.LockDeviceLogic);
    }
}
