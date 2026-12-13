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

    /// <summary>
    /// True when actions are only reported, not taken (the dry run). Lock events carry it, so nothing reacts to a
    /// lock that didn't happen.
    /// </summary>
    bool IsSimulated => false;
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

/// <summary>
/// Lock Screen Now (the macOS AppDelegate's lockNow): locks with the current lock options, even during the dry
/// run, then raises <see cref="Locked"/> so media can be paused (and, with real unlock, the engine can wait for
/// the device to go away before unlocking again).
/// </summary>
public sealed class ManualLock
{
    private readonly IWorkstation _workstation;
    private readonly Func<Settings> _settings;

    /// <param name="workstation">The real workstation: the user asked for this lock.</param>
    /// <param name="settings">The current settings, read at each lock.</param>
    public ManualLock(IWorkstation workstation, Func<Settings> settings)
    {
        _workstation = workstation ?? throw new ArgumentNullException(nameof(workstation));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    }

    /// <summary>Raised after each <see cref="LockNow"/>.</summary>
    public event EventHandler? Locked;

    public void LockNow()
    {
        LockScreen.Perform(_workstation, _settings());
        Locked?.Invoke(this, EventArgs.Empty);
    }
}
