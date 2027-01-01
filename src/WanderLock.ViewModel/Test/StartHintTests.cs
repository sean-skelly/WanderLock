using System.Globalization;

namespace WanderLock.ViewModel.Test;

/// <summary>The notification at the start: what the app does while no device is chosen, or that it needs an update.</summary>
public class StartHintTests
{
    private readonly Mock<IBleService> _ble = new();
    private readonly Settings _settings = new();

    [Fact]
    public void WithoutADevice_SaysWhatTheAppDoesAndWhatToDo()
    {
        _ble.Setup(b => b.GetMonitoredUuids()).Returns([]);

        var hint = StartHint.For(_ble.Object, _settings, TestStrings.English);

        Assert.NotNull(hint);
        Assert.Equal("WanderLock is running", hint.Title);
        Assert.Equal("Locks this PC when your Bluetooth device moves away.\nClick this icon to choose the device to monitor.", hint.Message);
    }

    [Fact]
    public void WithADevice_ThereIsNone()
    {
        _ble.Setup(b => b.GetMonitoredUuids()).Returns([Guid.NewGuid()]);

        Assert.Null(StartHint.For(_ble.Object, _settings, TestStrings.English));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void WithSettingsFromANewerVersion_SaysThatItIsNeeded(int devices) // SET-7
    {
        _ble.Setup(b => b.GetMonitoredUuids()).Returns([.. Enumerable.Range(0, devices).Select(_ => Guid.NewGuid())]);
        _settings.MarkAsFromNewerVersion();

        var hint = StartHint.For(_ble.Object, _settings, TestStrings.English);

        Assert.NotNull(hint);
        Assert.Equal("Your settings need a newer version of WanderLock", hint.Title);
        Assert.Equal("This version doesn't understand all of them. Until you update, it locks the PC but doesn't unlock it, and it doesn't save changes.", hint.Message);
    }

    /// <summary>Windows cuts off a tray notification after 63 characters of title and 255 of text.</summary>
    [Theory]
    [InlineData("en")]
    [InlineData("da")]
    [InlineData("de")]
    [InlineData("ja")]
    [InlineData("nb")]
    [InlineData("sv")]
    [InlineData("tr")]
    [InlineData("zh-Hans")]
    public void FitsInANotification(string language)
    {
        _ble.Setup(b => b.GetMonitoredUuids()).Returns([]);

        var hint = StartHint.For(_ble.Object, _settings, new ResourceStrings(CultureInfo.GetCultureInfo(language)));

        _settings.MarkAsFromNewerVersion();
        var newerVersion = StartHint.For(_ble.Object, _settings, new ResourceStrings(CultureInfo.GetCultureInfo(language)));

        foreach (var shown in new[] { hint, newerVersion })
        {
            Assert.NotNull(shown);
            Assert.InRange(shown.Title.Length, 1, 63);
            Assert.InRange(shown.Message.Length, 1, 255);
        }
    }
}
