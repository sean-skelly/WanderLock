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
/// Session notifications, raised on the automation thread.
/// </summary>
public interface ISessionEvents
{
    /// <summary>The user's session was unlocked (by anyone: the user, or later this app).</summary>
    event EventHandler? Unlocked;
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

    /// <summary>Start the screensaver (locks only if Windows shows the sign-in screen on resume).</summary>
    void StartScreensaver();

    /// <summary>Turn the display off without locking.</summary>
    void TurnOffDisplay();

    /// <summary>Turn the display back on.</summary>
    void WakeDisplay();
}

/// <summary>
/// How the PC is locked, for automatic locks and Lock Screen Now alike (macOS <c>lockOrSaveScreen</c>).
/// </summary>
public static class LockScreen
{
    /// <summary>
    /// Start the screensaver instead of locking, or lock and then, optionally, turn the screen off.
    /// </summary>
    public static void Perform(IWorkstation workstation, Settings settings)
    {
        ArgumentNullException.ThrowIfNull(workstation);
        ArgumentNullException.ThrowIfNull(settings);

        if (settings.UseScreensaverToLock)
        {
            workstation.StartScreensaver();
            return;
        }

        workstation.Lock();
        if (settings.TurnOffScreenOnLock)
            workstation.TurnOffDisplay();
    }
}
