using System.Text.Json;
using System.Text.Json.Nodes;

namespace WanderLock.Test.Services;

/// <summary>
/// The saved settings when the user switches between versions of the app: nothing is lost, and nothing unlocks because of a
/// setting that this version doesn't understand. The rules are in docs/requirements/functional/settings.md.
/// </summary>
public sealed class SettingsVersionsTests
{
    private static readonly Guid Tag = new("11111111-2222-3333-4444-555555555555");

    private readonly InMemorySettingsStore _store = new();
    private readonly Mock<ILog> _log = new();

    private SettingsService Load(string json, string version = "")
    {
        _store.Json = json;
        return new SettingsService(_store, _log.Object, version);
    }

    private Settings Reload() => new SettingsService(_store, NoLog.Instance).Settings;

    private JsonObject Saved => JsonNode.Parse(_store.Json!)!.AsObject();

    private static void AssertSame(string expected, JsonNode? actual) =>
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), actual), $"Expected {expected}, got {actual?.ToJsonString() ?? "nothing"}");

    private static string Text(Settings settings) => JsonSerializer.Serialize(settings);

    // ----- Earlier versions -----

    [Theory]
    [InlineData(ReleasedSettings.V0_1_0)]
    [InlineData(ReleasedSettings.V0_2_0)]
    public void TheSettingsOfEveryRelease_AreRead_AndStillThereAfterASave(string file) // SET-1, DES-18
    {
        var service = Load(file, "9.9.9");
        Check(service.Settings);

        service.Change(s => s.LockOnSignalLoss = false);

        Check(Reload());
        _log.Verify(l => l.Write(It.IsAny<LogDetail>(), It.Is<string>(m => !m.StartsWith("Setting changed"))), Times.Never);

        static void Check(Settings s)
        {
            Assert.Equal((-65, -85, 30_000, 120_000, 30_000), (s.BackRssiThreshold, s.AwayRssiThreshold, s.AwayAfter, s.SignalTimeout, s.InUseFor));
            Assert.Equal((BackDeviceRule.AllClose, AwayDeviceRule.AnyAway, OtherLockUnlock.Never, LogDetail.Detailed),
                (s.BackDeviceRule, s.AwayDeviceRule, s.OtherLockUnlock, s.LogDetail));
            Assert.True(s.LockWhenAway && s.TurnOffDisplayWhenAway && s.PreventLockWhileInUse && s.PauseMediaWhileLocked && s.CheckForUpdatesAutomatically);
            Assert.False(s.UnlockWhenBack || s.WakeDisplayWhenBack || s.UnlockWithDevicesFollowedByName || s.NotifyOnLock);
            Assert.Null(s.MinimumRssi);
            Assert.Equal(new DateTimeOffset(2026, 12, 31, 9, 30, 0, TimeSpan.FromHours(1)), s.LastUpdateCheck);
            Assert.Equal(("v9.9.9", "1.2.1"), (s.PendingUpdate?.Version, s.PendingUpdate?.ImportantBefore));
            Assert.Equal(new FollowedDevice("MyPhone", 76, "iPhone19,3"), Assert.Single(s.FollowedDevices));
            Assert.Equal([Tag, DeviceIdentity.IdForName("MyPhone")], s.MonitoredDevices);
        }
    }

    [Theory]
    [InlineData(ReleasedSettings.V0_2_0, "0.3.0", true)] // it doesn't say who saved it, so it was before 0.3.0
    [InlineData(/*lang=json,strict*/ """{ "SavedBy": "0.3.0", "AwayAfter": 9000 }""", "0.3.1", true)]
    [InlineData(/*lang=json,strict*/ """{ "SavedBy": "0.3.0-beta.1", "AwayAfter": 9000 }""", "0.3.0", true)]
    [InlineData(/*lang=json,strict*/ """{ "SavedBy": 3, "AwayAfter": 9000 }""", "0.3.0", true)] // who knows
    [InlineData(/*lang=json,strict*/ """{ "SavedBy": "0.3.0", "AwayAfter": 9000 }""", "0.3.0", false)]
    [InlineData(/*lang=json,strict*/ """{ "SavedBy": "0.4.0", "AwayAfter": 9000 }""", "0.3.0", false)]
    [InlineData(null, "0.3.0", false)]
    public void TheSettingsOfAnEarlierVersion_AreCopied_BeforeTheFirstSave(string? file, string version, bool isCopied) // SET-2
    {
        _store.Json = file;
        var service = new SettingsService(_store, NoLog.Instance, version);
        Assert.Null(_store.Previous); // nothing is replaced yet

        service.Change(s => s.NotifyOnLock = false);
        service.Change(s => s.AwayAfter = 20_000);

        Assert.Equal(isCopied ? file : null, _store.Previous); // and not what the first save wrote
        Assert.Null(_store.Backup);
    }

    [Fact]
    public void IfTheCopyFails_TheSettingsOfTheEarlierVersionStay() // SET-2
    {
        var service = Load(ReleasedSettings.V0_2_0, "0.3.0");
        _store.ReadError = new IOException("Another program has it.");

        Assert.Equal("Another program has it.", service.Change(s => s.NotifyOnLock = true));
        Assert.Equal(ReleasedSettings.V0_2_0, _store.Json);

        _store.ReadError = null;
        Assert.Empty(service.Change(s => s.AwayAfter = 20_000));
        Assert.Equal(ReleasedSettings.V0_2_0, _store.Previous);
        Assert.True(Reload().NotifyOnLock); // the earlier change is saved too
    }

    // ----- Later versions, in a format that this one knows -----

    [Fact]
    public void WhatThisVersionDoesNotKnow_IsSavedUnchanged() // SET-3, DES-18
    {
        var service = Load(ReleasedSettings.Future);

        service.Change(s => s.AwayAfter = 20_000);

        AssertSame(/*lang=json,strict*/ """{ "From": "22:00", "To": "07:00", "Days": [1, 2, 3] }""", Saved["QuietHours"]);
        Assert.Contains("\"Precision\": 1.50", _store.Json);
        Assert.Equal(20_000, Reload().AwayAfter);
    }

    [Fact]
    public void WhatItDoesNotKnowAboutADevice_IsKept_WhileTheDeviceIs() // SET-3, SET-4
    {
        var service = Load(ReleasedSettings.Future);
        Assert.Equal("MyPhone", Assert.Single(service.Settings.FollowedDevices).Name);
        Assert.Equal([Tag], service.Settings.MonitoredDevices);

        service.Change(s => s.Follow("MyWatch", null));
        service.Change(s => s.MonitoredDevices.Clear());

        AssertSame(/*lang=json,strict*/ """
            [
              { "Name": "MyPhone", "CompanyId": 76, "Model": "iPhone19,3", "Color": "blue" },
              { "Name": "MyWatch", "CompanyId": null, "Model": "" },
              { "Key": "made-up" }
            ]
            """, Saved["FollowedDevices"]);
        AssertSame(/*lang=json,strict*/ """[{ "Kind": "Watch" }]""", Saved["MonitoredDevices"]);

        service.Change(s => s.Unfollow("MyPhone"));
        Assert.DoesNotContain("blue", _store.Json);
        Assert.Equal("MyWatch", Assert.Single(Reload().FollowedDevices).Name);
    }

    // ----- A setting that can't be understood -----

    [Fact]
    public void ASettingThatIsNotUnderstood_FallsBackAlone_AndStaysInTheFile_UntilItIsChanged() // SET-4
    {
        var service = Load(ReleasedSettings.Future);
        Assert.Equal((-65, -85), (service.Settings.BackRssiThreshold, service.Settings.AwayRssiThreshold));
        Assert.Equal((AwayDeviceRule.AllAway, LogDetail.Normal), (service.Settings.AwayDeviceRule, service.Settings.LogDetail));

        service.Change(s => s.AwayAfter = 20_000);
        AssertSame("7", Saved["AwayDeviceRule"]);
        AssertSame("\"Everything\"", Saved["LogDetail"]);

        service.Change(s => s.LogDetail = LogDetail.Detailed);
        AssertSame("7", Saved["AwayDeviceRule"]);
        AssertSame("2", Saved["LogDetail"]);
        Assert.Equal(LogDetail.Detailed, Reload().LogDetail);
    }

    [Fact]
    public void WhichSettingsAreNotUnderstood_IsLogged_WithoutTheirValues() // SET-4
    {
        Load(ReleasedSettings.Future);

        _log.Verify(l => l.Write(LogDetail.Normal,
            "Not understood in the settings, so left as they are and not used: AwayDeviceRule, OtherLockUnlock, LogDetail, MonitoredDevices, FollowedDevices"), Times.Once);
        _log.VerifyNoOtherCalls();
    }

    [Fact]
    public void AChangedSignalLevel_IsKept_EvenIfTheOtherOneWasNotUnderstood() // SET-4
    {
        var service = Load(/*lang=json,strict*/ """{ "BackRssiThreshold": -90, "AwayRssiThreshold": -50 }"""); // they contradict each other

        service.Change(s => s.AwayAfter = 20_000);
        AssertSame("-50", Saved["AwayRssiThreshold"]);

        service.Change(s => s.BackRssiThreshold = -45); // with the -50 in the file, this would be valid, but not what the menu shows
        var reloaded = Reload();
        Assert.Equal((-45, -80), (reloaded.BackRssiThreshold, reloaded.AwayRssiThreshold));
    }

    [Theory]
    [InlineData("true")]
    [InlineData("\"made-up\"")]
    [InlineData("[1]")]
    [InlineData("{ }")]
    [InlineData("-3")]
    [InlineData("99999999999")]
    public void NoValueOfAnySetting_TakesAnotherSettingWithIt(string value) // SET-4
    {
        foreach (var name in JsonSerializer.SerializeToNode(new Settings())!.AsObject().Select(p => p.Key))
        {
            var file = JsonNode.Parse(ReleasedSettings.V0_2_0)!.AsObject();
            file[name] = JsonNode.Parse(value);
            var service = Load(file.ToJsonString());

            // Both signal levels fall back if they contradict each other.
            string[] mayDiffer = name.EndsWith("RssiThreshold") ? ["BackRssiThreshold", "AwayRssiThreshold"] : [name];
            var expected = JsonNode.Parse(ReleasedSettings.V0_2_0)!.AsObject();
            var actual = JsonNode.Parse(Text(service.Settings))!.AsObject();
            foreach (var other in expected.Select(p => p.Key).Except(mayDiffer))
                Assert.True(JsonNode.DeepEquals(expected[other], actual[other]), $"{name} {value} changed {other}");

            service.Change(s => s.LockOnSignalLoss = !s.LockOnSignalLoss);
            Assert.Equal(Text(service.Settings), Text(Reload())); // the file says what the app does
        }
    }

    [Theory]
    [InlineData("\"made-up\"")]
    [InlineData("null")]
    [InlineData("99")]
    public void AnUnlockSettingThatIsNotUnderstood_UnlocksLeast(string value) // SET-5
    {
        var settings = Load($$"""
            {
              "UnlockWhenBack": {{value}}, "WakeDisplayWhenBack": {{value}}, "OtherLockUnlock": {{value}}, "BackDeviceRule": {{value}},
              "UnlockWithDevicesFollowedByName": {{value}}
            }
            """).Settings;

        Assert.False(settings.UnlockWhenBack || settings.WakeDisplayWhenBack || settings.UnlockWithDevicesFollowedByName);
        Assert.Equal((OtherLockUnlock.Never, BackDeviceRule.AllClose), (settings.OtherLockUnlock, settings.BackDeviceRule));
    }

    [Theory]
    [InlineData(/*lang=json,strict*/ """{ "UnlockEnabled": "made-up" }""")]
    [InlineData(/*lang=json,strict*/ """{ "WakeWithoutUnlocking": "made-up" }""")]
    public void AnUnlockSettingWithAnOldName_UnlocksLeastToo(string file) => Assert.False(Load(file).Settings.UnlockWhenBack); // SET-5

    [Fact]
    public void UnlockingThatFellBack_CanBeTurnedOnAgain() // SET-4, SET-5
    {
        var service = Load(/*lang=json,strict*/ """{ "UnlockWhenBack": "made-up" }""");

        service.Change(s => s.UnlockWhenBack = true);

        Assert.True(Reload().UnlockWhenBack);
    }

    // ----- Old names -----

    [Fact]
    public void WithTheOldAndTheNewName_TheNewOneCounts_AndTheOldOneGoes() // DES-17
    {
        var service = Load(/*lang=json,strict*/ """{ "AwayAfter": 20000, "DelayToLock": 5000, "UnlockEnabled": true, "UnlockWhenBack": false }""");
        Assert.Equal((20_000, false), (service.Settings.AwayAfter, service.Settings.UnlockWhenBack));

        service.Change(s => s.NotifyOnLock = false);

        Assert.DoesNotContain("DelayToLock", _store.Json);
        Assert.DoesNotContain("UnlockEnabled", _store.Json);
        Assert.Equal((20_000, false), (Reload().AwayAfter, Reload().UnlockWhenBack));
    }

    [Fact]
    public void AnOptionThatWasReplaced_DoesNotOverrideWhatReplacedIt() // DES-17
    {
        var settings = Load(/*lang=json,strict*/ """
            {
              "UnlockStrategy": 1, "TurnOffScreenOnLock": true, "TurnOffDisplayWhenAway": false, "LockWhenAway": true,
              "WakeWithoutUnlocking": true, "UnlockWhenBack": true
            }
            """).Settings;

        Assert.True(settings.LockWhenAway && settings.UnlockWhenBack);
        Assert.False(settings.TurnOffDisplayWhenAway);
    }

    // ----- What the file says about itself -----

    [Fact]
    public void TheFile_SaysWhichVersionSavedIt_AndItsFormat() // SET-6
    {
        foreach (var file in new[] { null, ReleasedSettings.V0_1_0, ReleasedSettings.Future })
        {
            _store.Json = file;

            new SettingsService(_store, NoLog.Instance, "0.3.0").Change(s => s.NotifyOnLock = !s.NotifyOnLock);

            Assert.Equal(["Format", "SavedBy"], Saved.Select(p => p.Key).Take(2)); // at the top, for whoever opens it
            AssertSame("1", Saved["Format"]);
            AssertSame("\"0.3.0\"", Saved["SavedBy"]);
        }
    }

    // ----- A newer format -----

    [Theory]
    [InlineData("2")]
    [InlineData("99999999999")]
    [InlineData("\"2b\"")]
    [InlineData("null")]
    public void AFileInANewerFormat_IsNeverChanged(string format) // SET-7
    {
        var file = ReleasedSettings.Future.Replace("\"Format\": 1,", $"\"Format\": {format},");
        var service = Load(file, "0.3.0");

        Assert.Empty(service.Change(s => s.AwayAfter = 20_000));

        Assert.Equal(file, _store.Json);
        Assert.Null(_store.Previous);
        Assert.Null(_store.Backup);
        Assert.Equal(20_000, service.Settings.AwayAfter); // until the app stops
        Assert.True(service.Settings.IsFromNewerVersion);
    }

    [Fact]
    public void AFileInANewerFormat_StillGivesWhatIsUnderstood_ButDoesNotUnlock() // SET-7
    {
        var settings = Load(ReleasedSettings.Future.Replace("\"Format\": 1,", "\"Format\": 2,")).Settings;

        Assert.Equal((-65, -85), (settings.BackRssiThreshold, settings.AwayRssiThreshold));
        Assert.Equal([Tag], settings.MonitoredDevices);
        Assert.True(settings.LockWhenAway);
        Assert.False(settings.MayUnlock);
        _log.Verify(l => l.Write(LogDetail.Normal,
            "The settings are from a newer version of the app, which is needed to change them. Until then, nothing is saved or unlocked"), Times.Once);
    }

    [Theory]
    [InlineData(ReleasedSettings.V0_1_0)] // without a format
    [InlineData(ReleasedSettings.Future)] // another version, but the same format
    public void AFileInAKnownFormat_IsNotFromANewerVersion(string file) => // SET-6
        Assert.False(Load(file).Settings.IsFromNewerVersion);
}
