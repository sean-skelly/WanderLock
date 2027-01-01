namespace WanderLock.Test.Services;

/// <summary>
/// Settings files saved before the menu was regrouped (<see cref="RetiredSettings"/>): the options that are gone are
/// turned into the ones that replaced them, so the app goes on doing what the user chose.
/// </summary>
public sealed class RetiredSettingsTests
{
    private readonly InMemorySettingsStore _store = new();

    private SettingsService Load(string json)
    {
        _store.Json = json;
        return new SettingsService(_store, NoLog.Instance);
    }

    [Theory]
    // what was saved -> lock, turn off the display, wake the display
    [InlineData(/*lang=json,strict*/ """{ "WakeOnProximity": false, "UnlockStrategy": 0 }""", true, false, false)]
    [InlineData(/*lang=json,strict*/ """{ "WakeOnProximity": false, "UnlockStrategy": 0, "TurnOffScreenOnLock": true }""", true, true, false)]
    [InlineData(/*lang=json,strict*/ """{ "WakeOnProximity": false, "UnlockStrategy": 1 }""", false, true, true)] // the display only, and it came back on at the return
    [InlineData(/*lang=json,strict*/ """{ "WakeOnProximity": false, "UnlockStrategy": 1, "UnlockEnabled": false }""", false, true, false)] // it stayed off
    [InlineData(/*lang=json,strict*/ """{ "WakeOnProximity": false, "UnlockStrategy": 1, "TurnOffScreenOnLock": true }""", false, true, true)]
    [InlineData(/*lang=json,strict*/ """{ "WakeOnProximity": false, "UnlockStrategy": 0, "LockEnabled": false, "TurnOffScreenOnLock": true }""", false, false, false)]
    [InlineData(/*lang=json,strict*/ """{ "WakeOnProximity": false, "UnlockStrategy": 1, "LockEnabled": false }""", false, false, false)] // disabled: nothing happened
    [InlineData(/*lang=json,strict*/ """{ "WakeOnProximity": false, "UseScreensaverToLock": true }""", true, false, false)] // the screensaver is gone: the PC is locked
    [InlineData(/*lang=json,strict*/ """{ "WakeOnProximity": false, "UseScreensaverToLock": true, "TurnOffScreenOnLock": true }""", true, false, false)] // it was greyed out
    [InlineData(/*lang=json,strict*/ """{ "WakeOnProximity": false, "unlockstrategy": 1 }""", false, true, true)] // names are read in any case, like the others
    public void WhatHappensWhenAway_StaysTheSame(string json, bool locks, bool turnsOffDisplay, bool wakes)
    {
        var settings = Load(json).Settings;

        Assert.Equal(locks, settings.LockWhenAway);
        Assert.Equal(turnsOffDisplay, settings.TurnOffDisplayWhenAway);
        Assert.Equal(wakes, settings.WakeDisplayWhenBack);
    }

    [Theory]
    [InlineData(/*lang=json,strict*/ """{ "WakeWithoutUnlocking": true, "WakeOnProximity": true }""", false, true)]
    [InlineData(/*lang=json,strict*/ """{ "WakeOnProximity": false, "WakeWithoutUnlocking": true }""", false, false)]
    [InlineData(/*lang=json,strict*/ """{ "WakeWithoutUnlocking": false, "WakeOnProximity": true }""", true, true)]
    [InlineData(/*lang=json,strict*/ """{ "WakeOnProximity": false, "UnlockEnabled": false }""", false, false)]
    public void WakeWithoutUnlocking_IsUnlockingTurnedOff(string json, bool unlocks, bool wakes)
    {
        var settings = Load(json).Settings;

        Assert.Equal(unlocks, settings.UnlockWhenBack);
        Assert.Equal(wakes, settings.WakeDisplayWhenBack);
    }

    [Theory]
    [InlineData(/*lang=json,strict*/ """{ "UnlockRssiThreshold": -70, "LockRssiThreshold": -75 }""", -70, -75)]
    [InlineData(/*lang=json,strict*/ """{ "UnlockRssiThreshold": -55 }""", -55, -80)]
    [InlineData(/*lang=json,strict*/ """{ "LockRssiThreshold": -90 }""", -60, -90)]
    [InlineData(/*lang=json,strict*/ """{ "UnlockRssiThreshold": -80, "LockRssiThreshold": -70 }""", -60, -80)] // contradictory: both defaults
    [InlineData(/*lang=json,strict*/ """{ "BackRssiThreshold": -65, "AwayRssiThreshold": -85 }""", -65, -85)]
    public void TheSignalLevels_AreKeptUnderTheirNewNames(string json, int back, int away)
    {
        var service = Load(json);

        Assert.Equal(back, service.Settings.BackRssiThreshold);
        Assert.Equal(away, service.Settings.AwayRssiThreshold);

        service.Change(s => s.AwayAfter = 15_000);
        Assert.DoesNotContain("LockRssiThreshold", _store.Json, StringComparison.OrdinalIgnoreCase);
        var reloaded = new SettingsService(_store, NoLog.Instance).Settings;
        Assert.Equal((back, away), (reloaded.BackRssiThreshold, reloaded.AwayRssiThreshold));
    }

    [Fact]
    public void RenamedOptions_AreKept()
    {
        var device = Guid.NewGuid();
        var service = Load($$"""
            {
              "DelayToLock": 30000, "LockEnabled": false, "UnlockEnabled": false, "WakeOnProximity": false, "UnlockDeviceLogic": 1,
              "LockDeviceLogic": 1, "PreventLockWhileActive": false, "MonitoringUuids": ["{{device}}"]
            }
            """);

        Check(service.Settings);
        service.Change(s => s.LogDetail = LogDetail.Detailed); // saved under the new names, and read again
        Assert.DoesNotContain("DelayToLock", _store.Json);
        Check(new SettingsService(_store, NoLog.Instance).Settings);

        void Check(Settings settings)
        {
            Assert.Equal(30_000, settings.AwayAfter);
            Assert.False(settings.LockWhenAway || settings.UnlockWhenBack);
            Assert.False(settings.WakeDisplayWhenBack || settings.PreventLockWhileInUse); // on by default
            Assert.Equal(BackDeviceRule.AllClose, settings.BackDeviceRule);
            Assert.Equal(AwayDeviceRule.AnyAway, settings.AwayDeviceRule);
            Assert.Equal([device], settings.MonitoredDevices);
        }
    }

    [Theory]
    [InlineData(300_000, 60_000)] // 2 and 5 minutes were choices until 2026-12-30
    [InlineData(120_000, 60_000)]
    [InlineData(60_000, 60_000)]
    [InlineData(30_000, 30_000)] // the default until then: kept, as it may have been chosen
    [InlineData(5_000, 5_000)]
    public void AnInUseTimeAboveAMinute_BecomesAMinute(int saved, int expected) // LOCK-10
    {
        var service = Load($$"""{ "InUseFor": {{saved}}, "PreventLockWhileInUse": false, "AwayAfter": 300000 }""");

        Assert.Equal(expected, service.Settings.InUseFor);
        Assert.False(service.Settings.PreventLockWhileInUse); // off stays off
        Assert.Equal(300_000, service.Settings.AwayAfter); // this one still offers 5 minutes
    }

    [Theory]
    [InlineData(/*lang=json,strict*/ """{ "AutoCheckUpdates": true }""")] // every beta saved it like this, with the menu entry hidden
    [InlineData(/*lang=json,strict*/ """{ "AutoCheckUpdates": false }""")]
    [InlineData("{ }")]
    public void AutomaticUpdateChecks_AreOffUntilTheUserTurnsThemOn(string saved) // UPD-1
    {
        var service = Load(saved);
        Assert.False(service.Settings.CheckForUpdatesAutomatically);

        service.Change(s => s.CheckForUpdatesAutomatically = true);

        Assert.DoesNotContain("AutoCheckUpdates", _store.Json);
        Assert.True(new SettingsService(_store, NoLog.Instance).Settings.CheckForUpdatesAutomatically); // what the user chose is kept
    }

    [Fact]
    public void UnlockAfterADelay_GoesBackToTheDefault()
    {
        // It could unlock a PC with nobody there. Its number is not used again, so it can't turn into another choice.
        Assert.Equal(OtherLockUnlock.AwayAndBack, Load(/*lang=json,strict*/ """{ "OtherLockUnlock": 2 }""").Settings.OtherLockUnlock);
    }

    [Theory]
    [InlineData(/*lang=json,strict*/ """[{ "IdentityAddress": "00:11:22:33:44:55", "Name": "MyPhone", "ProtectedIrk": "AAAA" }]""")]
    [InlineData("[null]")]
    [InlineData("null")]
    public void PairedDevices_AreForgotten_AndTheRestKept(string paired)
    {
        // Nothing in the app ever filled them: Windows recognises a paired phone itself.
        var service = Load($$"""{ "PairedDevices": {{paired}}, "AwayRssiThreshold": -85 }""");

        service.Change(s => s.AwayAfter = 15_000);

        Assert.DoesNotContain("PairedDevices", _store.Json);
        Assert.Equal(-85, service.Settings.AwayRssiThreshold);
    }

    [Fact]
    public void AFileSavedByThisVersion_IsReadAsItIs()
    {
        var service = Load(/*lang=json,strict*/ """{ "UnlockStrategy": 1, "WakeWithoutUnlocking": true }""");

        service.Change(s =>
        {
            s.LockWhenAway = true;
            s.UnlockWhenBack = true;
            s.WakeDisplayWhenBack = false;
        });

        var json = _store.Json;
        Assert.DoesNotContain("UnlockStrategy", json);
        Assert.DoesNotContain("WakeWithoutUnlocking", json);
        var reloaded = new SettingsService(_store, NoLog.Instance).Settings;
        Assert.True(reloaded.LockWhenAway && reloaded.TurnOffDisplayWhenAway && reloaded.UnlockWhenBack);
        Assert.False(reloaded.WakeDisplayWhenBack);
    }
}
