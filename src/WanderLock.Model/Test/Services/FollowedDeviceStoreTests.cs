using System.Text.RegularExpressions;

namespace WanderLock.Test.Services;

/// <summary>
/// Devices followed by name are saved with the settings (name and maker) and handed to <see cref="BleService"/>
/// at startup and after each change (DECISIONS.md 20).
/// </summary>
public sealed partial class FollowedDeviceStoreTests
{
    private readonly InMemorySettingsStore _store = new();

    private SettingsService OpenSettings() => new(_store, NoLog.Instance);

    /// <summary>The saved lock delay, with its value.</summary>
    [GeneratedRegex("\"AwayAfter\"\\s*:\\s*\\d+")]
    private static partial Regex AwayAfterSetting();

    [Fact]
    public void AFollowedDevice_IsSaved_AndRestoredAtStartup()
    {
        OpenSettings().Change(s => s.Follow("MyPhone", DeviceNaming.AppleCompanyId));

        var reopened = OpenSettings();
        Assert.Equal(new FollowedDevice("MyPhone", DeviceNaming.AppleCompanyId),
            Assert.Single(reopened.Settings.FollowedDevices));
        Assert.Equal([new FollowedIdentity("MyPhone", DeviceNaming.AppleCompanyId)], reopened.GetFollowedIdentities());
    }

    [Fact]
    public void TheId_IsNotSaved()
    {
        OpenSettings().Change(s => s.Follow("MyPhone", DeviceNaming.AppleCompanyId));

        Assert.DoesNotContain("\"Id\"", _store.Json); // it follows from the name
    }

    [Fact]
    public void TheModel_IsSavedToo()
    {
        OpenSettings().Change(s => s.Follow("MyPhone", DeviceNaming.AppleCompanyId, "iPhone19,3"));

        var reopened = OpenSettings();
        Assert.Equal("iPhone19,3", Assert.Single(reopened.Settings.FollowedDevices).Model);
        Assert.Equal("iPhone19,3", Assert.Single(reopened.GetFollowedIdentities()).Model);
    }

    [Theory]
    [InlineData(""", "Model": null""")] // as saved by earlier versions
    [InlineData("")]
    public void ASavedDeviceWithoutAModel_HasAnEmptyOne(string model)
    {
        _store.Json = $$"""{ "FollowedDevices": [ { "Name": "MyPhone", "CompanyId": 76{{model}} } ] }""";

        var settings = OpenSettings();

        Assert.Equal("", Assert.Single(settings.Settings.FollowedDevices).Model);
        Assert.Equal("", Assert.Single(settings.GetFollowedIdentities()).Model);
    }

    [Fact]
    public void AddingTheSameNameAgain_ReplacesIt()
    {
        var settings = OpenSettings();

        settings.Change(s => s.Follow("MyPhone", null));
        settings.Change(s => s.Follow("MyPhone", DeviceNaming.AppleCompanyId));

        Assert.Equal(DeviceNaming.AppleCompanyId, Assert.Single(settings.Settings.FollowedDevices).CompanyId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Follow_RejectsABlankName_AndChangesNothing(string name)
    {
        var settings = OpenSettings();

        Assert.Throws<ArgumentException>(() => settings.Change(s => s.Follow(name, null)));

        Assert.Empty(settings.Settings.FollowedDevices);
        Assert.Null(_store.Json);
    }

    [Fact]
    public void Unfollow_ForgetsIt()
    {
        var settings = OpenSettings();
        settings.Change(s => s.Follow("MyPhone", null));

        settings.Change(s => s.Unfollow("MyPhone"));

        var reopened = OpenSettings();
        Assert.Empty(reopened.Settings.FollowedDevices);
    }

    [Fact]
    public void FollowAndUnfollow_ReportAChange()
    {
        var settings = OpenSettings();
        var changes = 0;
        using var listening = settings.Listen(() => changes++);

        settings.Change(s => s.Follow("MyPhone", null));
        settings.Change(s => s.Unfollow("MyPhone"));

        Assert.Equal(2, changes);
    }

    [Fact]
    public void AnInvalidSettingsFile_KeepsTheFollowedDevices()
    {
        OpenSettings().Change(s => s.Follow("MyPhone", null));
        _store.Json = AwayAfterSetting().Replace(_store.Json!, "\"AwayAfter\": -5");

        var reopened = OpenSettings();

        Assert.Single(reopened.Settings.FollowedDevices);
    }

    [Fact]
    public void Clone_CopiesTheFollowedDevices()
    {
        var original = new Settings();
        original.FollowedDevices.Add(new FollowedDevice("MyPhone", null));

        var copy = original.Clone();
        copy.FollowedDevices.Clear();

        Assert.Single(original.FollowedDevices);
    }

    [Fact]
    public void TheBinding_HandsFollowedDevicesToBluetooth_AtStartupAndAfterChanges()
    {
        var settings = OpenSettings();
        settings.Change(s => s.Follow("MyPhone", null));
        using var ble = new BleService(new SimulatedAdvertisementSource(), NoLog.Instance);

        using var binding = new SettingsBinding(settings, ble, TestEngine.Create(settings.Settings));
        Assert.Equal("MyPhone", ble.GetDeviceName(DeviceIdentity.IdForName("MyPhone")));

        settings.Change(s => s.Follow("Sam's Watch", null));
        Assert.Equal("Sam's Watch", ble.GetDeviceName(DeviceIdentity.IdForName("Sam's Watch")));
    }
}
