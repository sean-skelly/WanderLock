namespace BLEUnlock.Proximity;

/// <summary>
/// Stands in for the real workstation in a dry run (the default until real readings have been checked): records each
/// action instead of performing it, so automation can never lock the PC or turn off its screen.
/// </summary>
/// <param name="isScreensaverSet">Whether Windows has a screensaver to start, asked each time: without one the real
/// workstation can't start it, and the PC is locked instead.</param>
public sealed class DryRunWorkstation(Func<bool> isScreensaverSet) : IWorkstation
{
    /// <summary>How many recent actions <see cref="Actions"/> keeps, so a long simulation doesn't grow without limit.</summary>
    public const int MaxActions = 100;

    private readonly Func<bool> _isScreensaverSet = isScreensaverSet ?? throw new ArgumentNullException(nameof(isScreensaverSet));
    private readonly List<string> _actions = [];

    /// <summary>A short description of each action that would have been taken, oldest first (the most recent
    /// <see cref="MaxActions"/>).</summary>
    public IReadOnlyList<string> Actions => _actions;

    /// <summary>Always false: nothing is ever actually locked.</summary>
    public bool IsLocked => false;

    /// <summary>Always true: actions are reported, never taken.</summary>
    public bool IsSimulated => true;

    public bool Lock() => Record("Lock workstation");

    public bool StartScreensaver() => _isScreensaverSet() && Record("Start screensaver");

    public void TurnOffDisplay() => Record("Turn display off");

    public void WakeDisplay() => Record("Wake display");

    /// <returns>True: the dry run reports that the action would have worked.</returns>
    private bool Record(string action)
    {
        if (_actions.Count == MaxActions)
            _actions.RemoveAt(0);
        _actions.Add(action);
        return true;
    }
}
