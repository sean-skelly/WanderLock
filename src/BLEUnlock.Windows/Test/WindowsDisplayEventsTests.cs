namespace BLEUnlock.Windows.Test;

/// <summary>
/// Display on/off (macOS displayDidSleep / displayDidWake) from Windows' console display state:
/// 0 off, 1 on, 2 dimmed (still on).
/// </summary>
public class WindowsDisplayEventsTests
{
    [Fact]
    public void StartsOn_AndFollowsTheState_ReportingOnlyWhenItComesOn()
    {
        using var display = new WindowsDisplayEvents(listen: false);
        var cameOn = 0;
        using var listening = display.Listen(() => cameOn++);
        Assert.True(display.IsDisplayOn);

        display.HandleDisplayState(0);
        display.HandleDisplayState(0);
        Assert.False(display.IsDisplayOn);
        Assert.Equal(0, cameOn);

        display.HandleDisplayState(2); // dimmed counts as on
        display.HandleDisplayState(1);

        Assert.True(display.IsDisplayOn);
        Assert.Equal(1, cameOn);
    }
}
