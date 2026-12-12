namespace BLEUnlockWin.Model.Proximity;

/// <summary>
/// Time since the user last used the keyboard or mouse.
/// </summary>
public interface IIdleTimeSource
{
    TimeSpan GetIdleTime();
}

/// <summary>
/// System sleep and wake notifications, raised on the automation thread.
/// </summary>
public interface ISystemPowerEvents
{
    event EventHandler? Suspending;
    event EventHandler? Resumed;
}

/// <summary>
/// The PC-side actions the automation engine takes. The BLE device is only an RSSI source;
/// nothing is sent to it (PLAN §4 Risk 1).
/// </summary>
public interface IWorkstation
{
    /// <summary>Whether the session is currently locked.</summary>
    bool IsLocked { get; }

    /// <summary>Lock the workstation (Windows+L).</summary>
    void Lock();

    /// <summary>Turn the display off without locking.</summary>
    void TurnOffDisplay();

    /// <summary>Turn the display back on.</summary>
    void WakeDisplay();
}
