using BLEUnlockWin.Platform;
using Xunit;

namespace BLEUnlockWin.Tests.Platform;

public class DryRunWorkstationTests
{
    private readonly DryRunWorkstation _workstation = new();
    private readonly List<string> _actions = new();

    public DryRunWorkstationTests()
    {
        _workstation.ActionSimulated += (_, action) => _actions.Add(action);
    }

    [Fact]
    public void Lock_ReportsInsteadOfLocking_AndNeverCountsAsLocked()
    {
        _workstation.Lock();

        Assert.Equal(["Lock workstation"], _actions);
        Assert.False(_workstation.IsLocked);
    }

    [Fact]
    public void DisplayActions_AreReported()
    {
        _workstation.TurnOffDisplay();
        _workstation.WakeDisplay();

        Assert.Equal(["Turn display off", "Wake display"], _actions);
    }
}
