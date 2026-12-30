namespace WanderLock.Proximity;

/// <summary>
/// Stands in for the real workstation in a dry run (<c>--dry-run</c>, or simulated Bluetooth): every action seems to
/// work and does nothing, so automation can never lock the PC or turn off its screen. What it would have done is
/// reported like a real lock, marked as simulated (<see cref="AwayAction.IsSimulated"/>).
/// </summary>
public sealed class DryRunWorkstation : IWorkstation
{
    /// <summary>Always false: nothing is ever actually locked.</summary>
    public bool IsLocked => false;

    /// <summary>Always true: actions are reported, never taken.</summary>
    public bool IsSimulated => true;

    public bool Lock() => true;

    public void TurnOffDisplay() { }

    public void WakeDisplay() { }
}
