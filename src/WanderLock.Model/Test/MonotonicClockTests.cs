namespace WanderLock.Test;

/// <summary>
/// <see cref="MonotonicClock"/> is the engine's time source: it never goes back, whatever the PC's clock does.
/// </summary>
public class MonotonicClockTests
{
    [Fact]
    public void MonotonicClock_NeverGoesBackwards()
    {
        var first = MonotonicClock.Now();
        var second = MonotonicClock.Now();

        Assert.True(second >= first);
        Assert.True(first > TimeSpan.Zero);
    }
}
