namespace WanderLock.Windows.Test;

/// <summary>
/// <see cref="WindowsIdleTimeSource"/> reads the keyboard and mouse idle time from Windows.
/// </summary>
public class WindowsIdleTimeSourceTests
{
    [Fact]
    public void IdleTime_IsNonNegative()
    {
        var idle = new WindowsIdleTimeSource().GetIdleTime();

        Assert.True(idle >= TimeSpan.Zero);
    }
}
