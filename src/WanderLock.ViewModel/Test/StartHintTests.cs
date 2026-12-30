using System.Globalization;

namespace WanderLock.ViewModel.Test;

/// <summary>The notification at the start while no device is chosen: what the app does, and what to do next.</summary>
public class StartHintTests
{
    private readonly Mock<IBleService> _ble = new();

    [Fact]
    public void WithoutADevice_SaysWhatTheAppDoesAndWhatToDo()
    {
        _ble.Setup(b => b.GetMonitoredUuids()).Returns([]);

        var hint = StartHint.For(_ble.Object, TestStrings.English);

        Assert.NotNull(hint);
        Assert.Equal("WanderLock is running", hint.Title);
        Assert.Equal("Locks this PC when your Bluetooth device moves away.\nClick this icon to choose the device to monitor.", hint.Message);
    }

    [Fact]
    public void WithADevice_ThereIsNone()
    {
        _ble.Setup(b => b.GetMonitoredUuids()).Returns([Guid.NewGuid()]);

        Assert.Null(StartHint.For(_ble.Object, TestStrings.English));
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

        var hint = StartHint.For(_ble.Object, new ResourceStrings(CultureInfo.GetCultureInfo(language)));

        Assert.NotNull(hint);
        Assert.InRange(hint.Title.Length, 1, 63);
        Assert.InRange(hint.Message.Length, 1, 255);
    }
}
