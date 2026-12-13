using BLEUnlockWin.Model.Proximity;

namespace BLEUnlockWin.Platform;

/// <summary>
/// Stands in for <see cref="WindowsWorkstation"/> while Bluetooth is simulated: reports each action instead
/// of performing it, so fixed simulated RSSI values can never lock the real PC or turn off its screen.
/// </summary>
public sealed class DryRunWorkstation : IWorkstation
{
    /// <summary>Raised with a short description of each action that would have been taken.</summary>
    public event EventHandler<string>? ActionSimulated;

    /// <summary>Always false: nothing is ever actually locked.</summary>
    public bool IsLocked => false;

    /// <summary>Always true: actions are reported, never taken.</summary>
    public bool IsSimulated => true;

    public void Lock() => ActionSimulated?.Invoke(this, "Lock workstation");

    public void StartScreensaver() => ActionSimulated?.Invoke(this, "Start screensaver");

    public void TurnOffDisplay() => ActionSimulated?.Invoke(this, "Turn display off");

    public void WakeDisplay() => ActionSimulated?.Invoke(this, "Wake display");
}
