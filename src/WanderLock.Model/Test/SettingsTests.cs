using System.Text.Json;

namespace WanderLock.Test;

/// <summary>
/// Settings defaults follow the macOS app (BLE.swift); validation guards the automation engine's inputs.
/// </summary>
public class SettingsTests
{
    [Fact]
    public void Defaults_MatchMacApp() // LOCK-1, LOCK-2, LOCK-4, LOCK-6
    {
        var settings = new Settings();

        Assert.Equal(-60, settings.BackRssiThreshold);
        Assert.Equal(-80, settings.AwayRssiThreshold);
        Assert.Equal(60000, settings.SignalTimeout);
        Assert.True(settings.LockOnSignalLoss);
        Assert.Equal(BackDeviceRule.AnyClose, settings.BackDeviceRule);
        Assert.Equal(AwayDeviceRule.AllAway, settings.AwayDeviceRule);
        Assert.True(settings.LockWhenAway); // DECISIONS.md 8: lock
    }

    [Fact]
    public void Phase9Defaults_MatchMacApp() // LOCK-17, LOCK-26
    {
        var settings = new Settings();

        Assert.Equal(-70, settings.MinimumRssi);        // BLE.swift thresholdRSSI
        Assert.False(settings.TurnOffDisplayWhenAway);  // "sleepDisplay"
        Assert.False(settings.PauseMediaWhileLocked);   // "pauseItunes"
        Assert.True(settings.NotifyOnLock);             // the macOS app always notifies
    }

    [Fact]
    public void LockingWhileInUse_IsPrevented_ByDefault() // LOCK-8; "preventLockWhileActive" is off on the Mac
    {
        Assert.True(new Settings().PreventLockWhileInUse);
        Assert.Equal(15_000, new Settings().InUseFor); // the Mac has no time of its own for it: it takes Away After
    }

    [Fact]
    public void AwayAfter_DecidesWhenToLock_ByDefault() // LOCK-2, LOCK-9; DECISIONS.md 24; it is 5 seconds on the Mac
    {
        var settings = new Settings();

        Assert.Equal(15_000, settings.AwayAfter);
        Assert.True(settings.InUseFor <= settings.AwayAfter);
    }

    [Theory]
    [InlineData(/*lang=json,strict*/ """{ "PreventLockWhileInUse": false }""", false)]
    [InlineData(/*lang=json,strict*/ """{ "PreventLockWhileInUse": true }""", true)]
    public void AFileSavedBeforeInUseFor_KeepsTheChoice_WithTheDefaultTime(string json, bool prevents)
    {
        var settings = JsonSerializer.Deserialize<Settings>(json)!;

        Assert.Equal(prevents, settings.PreventLockWhileInUse);
        Assert.Equal(15_000, settings.InUseFor);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void AnInUseTimeThatIsNotPositive_IsReset(int milliseconds)
    {
        var settings = new Settings { InUseFor = milliseconds };
        Assert.Equal(nameof(Settings.InUseFor), Assert.Throws<ArgumentOutOfRangeException>(settings.Validate).ParamName);

        settings.ResetInvalidValues();

        Assert.Equal(15_000, settings.InUseFor);
    }

    [Fact]
    public void WhenBack_WakesAndUnlocks_ByDefault()
    {
        var settings = new Settings();

        Assert.True(settings.WakeDisplayWhenBack && settings.UnlockWhenBack); // "wakeOnProximity" is off on the Mac
        Assert.Equal(OtherLockUnlock.AwayAndBack, settings.OtherLockUnlock);
    }

    [Fact]
    public void UnlockOptions_SurviveCloneAndJson()
    {
        var settings = new Settings { WakeDisplayWhenBack = true, TurnOffDisplayWhenAway = true, UnlockWithDevicesFollowedByName = true };

        var copy = settings.Clone();
        var json = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(settings))!;

        Assert.True(copy.WakeDisplayWhenBack && copy.TurnOffDisplayWhenAway && copy.UnlockWithDevicesFollowedByName);
        Assert.True(json.WakeDisplayWhenBack && json.TurnOffDisplayWhenAway && json.UnlockWithDevicesFollowedByName);
    }

    [Fact]
    public void DevicesFollowedByName_OnlyLockByDefault()
    {
        // DECISIONS.md 16: a name can be copied, so unlocking with such a device is the user's choice.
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
    [InlineData(0, -80, 5000, 60000, nameof(Settings.BackRssiThreshold))]
    [InlineData(-60, -50, 5000, 60000, nameof(Settings.AwayRssiThreshold))]
    [InlineData(-60, -80, -1, 60000, nameof(Settings.AwayAfter))]
    [InlineData(-60, -80, 5000, 0, nameof(Settings.SignalTimeout))]
    public void Validate_RejectsOutOfRangeValues(int unlock, int lockRssi, int delay, int timeout, string expectedParam)
    {
        var settings = new Settings
        {
            BackRssiThreshold = unlock,
            AwayRssiThreshold = lockRssi,
            AwayAfter = delay,
            SignalTimeout = timeout,
        };

        var ex = Assert.Throws<ArgumentOutOfRangeException>(settings.Validate);
        Assert.Equal(expectedParam, ex.ParamName);
    }

    [Fact]
    public void Validate_AllowsZeroAwayAfter()
    {
        new Settings { AwayAfter = 0 }.Validate();
    }

    [Fact]
    public void DurationProperties_ConvertMilliseconds()
    {
        var settings = new Settings { AwayAfter = 1500, SignalTimeout = 30000 };

        Assert.Equal(TimeSpan.FromSeconds(1.5), settings.AwayAfterDuration);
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
            BackDeviceRule = BackDeviceRule.AllClose,
            AwayDeviceRule = AwayDeviceRule.AnyAway,
        });

        var loaded = JsonSerializer.Deserialize<Settings>(json)!;

        Assert.Equal(BackDeviceRule.AllClose, loaded.BackDeviceRule);
        Assert.Equal(AwayDeviceRule.AnyAway, loaded.AwayDeviceRule);
    }

    [Fact]
    public void ValidCopy_IsIndependent_AndRefusesInvalidSettings()
    {
        var settings = new Settings();
        var copy = settings.ValidCopy();
        settings.LockWhenAway = false;
        settings.AwayAfter = -1;

        Assert.True(copy.LockWhenAway);
        Assert.Throws<ArgumentOutOfRangeException>(settings.ValidCopy);
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    public void ActsWhenAway_IsFalse_OnlyWithNothingToDo(bool locks, bool turnsOffDisplay, bool acts)
    {
        Assert.Equal(acts, new Settings { LockWhenAway = locks, TurnOffDisplayWhenAway = turnsOffDisplay }.ActsWhenAway);
    }

    [Theory]
    [InlineData(2)] // "after a delay", which earlier versions had
    [InlineData(99)]
    public void AnUnknownChoiceForOtherLocks_IsReset(int choice)
    {
        var settings = new Settings { OtherLockUnlock = (OtherLockUnlock)choice };
        Assert.Equal(nameof(Settings.OtherLockUnlock), Assert.Throws<ArgumentOutOfRangeException>(settings.Validate).ParamName);

        settings.ResetInvalidValues();

        Assert.Equal(OtherLockUnlock.AwayAndBack, settings.OtherLockUnlock);
    }

    [Fact]
    public void AnUnknownBackDeviceRule_IsReset()
    {
        var settings = new Settings { BackDeviceRule = (BackDeviceRule)7 };
        Assert.Equal(nameof(Settings.BackDeviceRule), Assert.Throws<ArgumentOutOfRangeException>(settings.Validate).ParamName);

        settings.ResetInvalidValues();

        Assert.Equal(BackDeviceRule.AnyClose, settings.BackDeviceRule);
    }

    [Fact]
    public void AnUnknownAwayDeviceRule_IsReset()
    {
        var settings = new Settings { AwayDeviceRule = (AwayDeviceRule)7 };
        Assert.Equal(nameof(Settings.AwayDeviceRule), Assert.Throws<ArgumentOutOfRangeException>(settings.Validate).ParamName);

        settings.ResetInvalidValues();

        Assert.Equal(AwayDeviceRule.AllAway, settings.AwayDeviceRule);
    }

    [Fact]
    public void AnUnknownLogDetail_IsReset()
    {
        var settings = new Settings { LogDetail = (LogDetail)7 };
        Assert.Equal(nameof(Settings.LogDetail), Assert.Throws<ArgumentOutOfRangeException>(settings.Validate).ParamName);

        settings.ResetInvalidValues();

        Assert.Equal(LogDetail.Normal, settings.LogDetail);
    }

    [Theory]
    [InlineData(0, -80, 5000, 60000, -70, nameof(Settings.BackRssiThreshold))]
    [InlineData(-60, -80, -1, 60000, -70, nameof(Settings.AwayAfter))]
    [InlineData(-60, -80, 5000, 0, -70, nameof(Settings.SignalTimeout))]
    [InlineData(-60, -80, 5000, 60000, 0, nameof(Settings.MinimumRssi))]
    [InlineData(-90, -50, 5000, 60000, -70, nameof(Settings.BackRssiThreshold), nameof(Settings.AwayRssiThreshold))] // only wrong together
    [InlineData(0, -50, 5000, 60000, -70, nameof(Settings.BackRssiThreshold), nameof(Settings.AwayRssiThreshold))] // wrong once the first is reset
    [InlineData(-55, -75, 1, 1, -1)]
    public void ResetInvalidValues_ResetsThoseValues_AndNoOthers(int unlock, int lockRssi, int delay, int timeout, int minimum,
        params string[] expected)
    {
        var settings = new Settings
        {
            BackRssiThreshold = unlock,
            AwayRssiThreshold = lockRssi,
            AwayAfter = delay,
            SignalTimeout = timeout,
            MinimumRssi = minimum,
            UnlockWhenBack = false,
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
