using System.Text.RegularExpressions;

namespace BLEUnlock.Test.Services;

/// <summary>
/// Devices followed by name are saved with the settings (name and maker) and handed to <see cref="BleService"/>
/// at startup and after each change (PLAN §4 Risk 4 step 4).
/// </summary>
public sealed partial class FollowedDeviceStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BLEUnlockWinTests", Guid.NewGuid().ToString("N"));
    private string SettingsPath => Path.Combine(_dir, "settings.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    private SettingsService OpenSettings() => new(SettingsPath, new XorProtector(), NoLog.Instance);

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

        Assert.DoesNotContain("\"Id\"", File.ReadAllText(SettingsPath)); // it follows from the name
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
        Directory.CreateDirectory(_dir);
        File.WriteAllText(SettingsPath, $$"""{ "FollowedDevices": [ { "Name": "MyPhone", "CompanyId": 76{{model}} } ] }""");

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
        Assert.False(File.Exists(SettingsPath));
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
        var json = File.ReadAllText(SettingsPath);
        File.WriteAllText(SettingsPath, AwayAfterSetting().Replace(json, "\"AwayAfter\": -5"));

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
