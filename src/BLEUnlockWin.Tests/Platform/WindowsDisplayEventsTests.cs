using BLEUnlockWin.Platform;
using Xunit;

namespace BLEUnlockWin.Tests.Platform;

/// <summary>
/// Display on/off (macOS displayDidSleep / displayDidWake) from Windows' console display state:
/// 0 off, 1 on, 2 dimmed (still on).
/// </summary>
public class WindowsDisplayEventsTests
{
    [Fact]
    public void StartsOn_AndFollowsTheState_RaisingOnlyOnChanges()
    {
        using var display = new WindowsDisplayEvents(listen: false);
        var events = new List<string>();
        display.DisplayOn += (_, _) => events.Add("on");
        display.DisplayOff += (_, _) => events.Add("off");
        Assert.True(display.IsDisplayOn);

        display.HandleDisplayState(0);
        display.HandleDisplayState(0);
        Assert.False(display.IsDisplayOn);

        display.HandleDisplayState(2); // dimmed counts as on
        display.HandleDisplayState(1);

        Assert.True(display.IsDisplayOn);
        Assert.Equal(["off", "on"], events);
    }
}
