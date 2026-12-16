namespace BLEUnlock.Proximity;

/// <summary>
/// Stands in for the real workstation in a dry run (the default until real readings have been checked): records each
/// action instead of performing it, so automation can never lock the PC or turn off its screen.
/// </summary>
public sealed class DryRunWorkstation : IWorkstation
{
    /// <summary>How many recent actions <see cref="Actions"/> keeps, so a long simulation doesn't grow without limit.</summary>
    public const int MaxActions = 100;

    private readonly List<string> _actions = [];

    /// <summary>A short description of each action that would have been taken, oldest first (the most recent
    /// <see cref="MaxActions"/>).</summary>
    public IReadOnlyList<string> Actions => _actions;

    /// <summary>Always false: nothing is ever actually locked.</summary>
    public bool IsLocked => false;

    /// <summary>Always true: actions are reported, never taken.</summary>
    public bool IsSimulated => true;

    public void Lock() => Record("Lock workstation");

    public void StartScreensaver() => Record("Start screensaver");

    public void TurnOffDisplay() => Record("Turn display off");

    public void WakeDisplay() => Record("Wake display");

    private void Record(string action)
    {
        if (_actions.Count == MaxActions)
            _actions.RemoveAt(0);
        _actions.Add(action);
    }
}
