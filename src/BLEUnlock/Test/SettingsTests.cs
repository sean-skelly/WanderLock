using System.Text.Json;

namespace BLEUnlock.Test;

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

    [Fact]
    public void UnlockDefaults_MatchMacApp()
    {
        var settings = new Settings();

        Assert.False(settings.WakeOnProximity);      // "wakeOnProximity", off unless set
        Assert.False(settings.WakeWithoutUnlocking); // "wakeWithoutUnlocking"
    }

    [Fact]
    public void UnlockOptions_SurviveCloneAndJson()
    {
        var settings = new Settings { WakeOnProximity = true, WakeWithoutUnlocking = true, UnlockWithDevicesFollowedByName = true };

        var copy = settings.Clone();
        var json = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(settings))!;

        Assert.True(copy.WakeOnProximity && copy.WakeWithoutUnlocking && copy.UnlockWithDevicesFollowedByName);
        Assert.True(json.WakeOnProximity && json.WakeWithoutUnlocking && json.UnlockWithDevicesFollowedByName);
    }

    [Fact]
    public void DevicesFollowedByName_OnlyLockByDefault()
    {
        // PLAN §6 decision 16: a name can be copied, so unlocking with such a device is the user's choice.
        var settings = new Settings();
        settings.Follow("MyPhone", 0x004C);
        var followed = settings.FollowedDevices[0].Id;
        var fixedAddress = Guid.Parse("00000000-0000-0000-0000-000000000002");

        Assert.False(settings.UnlockWithDevicesFollowedByName);
        Assert.False(settings.MayUnlockWith(followed));
        Assert.True(settings.MayUnlockWith(fixedAddress));

        settings.UnlockWithDevicesFollowedByName = true;

        Assert.True(settings.MayUnlockWith(followed));
        Assert.True(settings.MayUnlockWith(fixedAddress));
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

    [Theory]
    [InlineData(UnlockStrategy.LockWorkstation, true)]
    [InlineData(UnlockStrategy.BlankScreen, false)]
    // A value this version doesn't know (a hand-edited file): the engine locks with it, so it counts as a lock.
    [InlineData((UnlockStrategy)99, true)]
    public void LocksSession_IsTrue_ForEveryStrategyButTurningTheDisplayOff(UnlockStrategy strategy, bool locks)
    {
        Assert.Equal(locks, strategy.LocksSession());
    }

    [Theory]
    [InlineData(0, -80, 5000, 60000, -70, nameof(Settings.UnlockRssiThreshold))]
    [InlineData(-60, -80, -1, 60000, -70, nameof(Settings.DelayToLock))]
    [InlineData(-60, -80, 5000, 0, -70, nameof(Settings.SignalTimeout))]
    [InlineData(-60, -80, 5000, 60000, 0, nameof(Settings.MinimumRssi))]
    [InlineData(-90, -50, 5000, 60000, -70, nameof(Settings.UnlockRssiThreshold), nameof(Settings.LockRssiThreshold))] // only wrong together
    [InlineData(0, -50, 5000, 60000, -70, nameof(Settings.UnlockRssiThreshold), nameof(Settings.LockRssiThreshold))] // wrong once the first is reset
    [InlineData(-55, -75, 1, 1, -1)]
    public void ResetInvalidValues_ResetsThoseValues_AndNoOthers(int unlock, int lockRssi, int delay, int timeout, int minimum,
        params string[] expected)
    {
        var settings = new Settings
        {
            UnlockRssiThreshold = unlock,
            LockRssiThreshold = lockRssi,
            DelayToLock = delay,
            SignalTimeout = timeout,
            MinimumRssi = minimum,
            UnlockEnabled = false,
        };
        var before = settings.Clone();

        settings.ResetInvalidValues();

        settings.Validate();
        var defaults = new Settings();
        foreach (var property in typeof(Settings).GetProperties().Where(p => p.CanWrite && p.PropertyType.IsValueType))
        {
            var source = expected.Contains(property.Name) ? defaults : before;
            Assert.True(Equals(property.GetValue(source), property.GetValue(settings)), property.Name);
        }
    }
}
