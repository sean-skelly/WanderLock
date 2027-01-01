namespace WanderLock.Test.Proximity;

public class DryRunWorkstationTests
{
    private readonly DryRunWorkstation _workstation = new();

    [Fact]
    public void Lock_SeemsToWork_ButNeverCountsAsLocked() // LOCK-28
    {
        Assert.True(_workstation.Lock());

        Assert.False(_workstation.IsLocked);
        Assert.True(_workstation.IsSimulated);
    }

    [Fact]
    public void DisplayActions_ChangeNothing()
    {
        _workstation.TurnOffDisplay();
        _workstation.WakeDisplay();

        Assert.False(_workstation.IsLocked);
    }
}
