namespace BLEUnlock.Test.Proximity;

public class DryRunWorkstationTests
{
    private readonly DryRunWorkstation _workstation = new();

    [Fact]
    public void Lock_ReportsInsteadOfLocking_AndNeverCountsAsLocked()
    {
        _workstation.Lock();

        Assert.Equal(["Lock workstation"], _workstation.Actions);
        Assert.False(_workstation.IsLocked);
    }

    [Fact]
    public void DisplayActions_AreReported()
    {
        _workstation.TurnOffDisplay();
        _workstation.WakeDisplay();

        Assert.Equal(["Turn display off", "Wake display"], _workstation.Actions);
    }

    [Fact]
    public void Actions_KeepOnlyTheMostRecent_SoALongSimulationDoesNotGrowWithoutLimit()
    {
        for (var i = 0; i < DryRunWorkstation.MaxActions; i++)
            _workstation.Lock();

        _workstation.WakeDisplay();

        Assert.Equal(DryRunWorkstation.MaxActions, _workstation.Actions.Count);
        Assert.Equal("Wake display", _workstation.Actions[^1]);
    }
}
