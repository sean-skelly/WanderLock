namespace WanderLock.Test.Services;

/// <summary>The settings as log lines: every value, but only the number of devices.</summary>
public class SettingsTextTests
{
    [Fact]
    public void AChange_NamesTheSettingWithBothValues()
    {
        var before = new Settings { AwayRssiThreshold = -70 };
        var after = before.Clone();
        after.AwayRssiThreshold = -75;
        after.NotifyOnLock = false;
        after.MinimumRssi = null;
        after.LogDetail = LogDetail.Detailed;

        Assert.Equal(["AwayRssiThreshold -70 to -75", "MinimumRssi -70 to none", "NotifyOnLock True to False", "LogDetail Normal to Detailed"],
            SettingsText.Changes(before, after));
    }

    [Fact]
    public void Devices_AreOnlyCounted()
    {
        var before = new Settings();
        var after = before.Clone();
        after.MonitoredDevices.Add(Guid.NewGuid());
        after.Follow("MyPhone", null);

        Assert.Equal(["MonitoredDevices 0 to 1", "FollowedDevices 0 to 1"], SettingsText.Changes(before, after));
        Assert.DoesNotContain("MyPhone", SettingsText.All(after));
    }

    [Fact]
    public void NoChange_GivesNothing() => Assert.Empty(SettingsText.Changes(new Settings(), new Settings()));

    [Fact]
    public void All_HoldsEverySwitchNumberAndChoice()
    {
        var text = SettingsText.All(new Settings());

        foreach (var property in typeof(Settings).GetProperties().Where(p => p.GetSetMethod() is not null))
        {
            var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            if (type.IsEnum || type == typeof(bool) || type == typeof(int))
                Assert.Contains(property.Name + " ", text);
        }
    }
}
