namespace BLEUnlock.Proximity;

/// <summary>
/// Time since the user last used the keyboard or mouse.
/// </summary>
public interface IIdleTimeSource
{
    TimeSpan GetIdleTime();
}

/// <summary>
/// System sleep and wake notifications, reported on the automation thread to the one listener (the automation host).
/// </summary>
public interface ISystemPowerEvents
{
    /// <summary>Report sleep and wake to the callbacks until the returned handle is disposed.</summary>
    /// <exception cref="InvalidOperationException">Someone already listens.</exception>
    IDisposable Listen(Action suspending, Action resumed);
}

/// <summary>
/// Session locks and unlocks, reported on the automation thread to the one listener (the unlocker, which tells the
/// parts that react to an unlock).
/// </summary>
public interface ISessionEvents
{
    /// <summary>
    /// Report each session lock (by anyone: this app, Win+L, or the idle timeout) and unlock (by anyone: the user, or
    /// this app's sign-in plug-in) until the returned handle is disposed.
    /// </summary>
    /// <exception cref="InvalidOperationException">Someone already listens.</exception>
    IDisposable Listen(Action locked, Action unlocked);
}

/// <summary>
/// Whether the display is on (macOS <c>displaySleep</c>); the display coming on is reported on the automation thread
/// to the one listener (the unlocker).
/// </summary>
public interface IDisplayEvents
{
    bool IsDisplayOn { get; }

    /// <summary>Report each time the display comes on, until the returned handle is disposed.</summary>
    /// <exception cref="InvalidOperationException">Someone already listens.</exception>
    IDisposable Listen(Action displayOn);
}

/// <summary>
/// Asks the sign-in plug-in (credential provider) to sign the locked session in. Whether it is installed at all is
/// <see cref="IUnlockSupport"/>.
/// </summary>
public interface IUnlockRequester
{
    /// <summary>Hand the password to the plug-in.</summary>
    UnlockRequestResult RequestUnlock(string password);
}

/// <summary>
/// The sign-in plug-in's installation: what the tray menu offers to install, update or remove, and what an unlock needs.
/// </summary>
public interface IUnlockSupport
{
    /// <summary>Whether the plug-in is installed, so an unlock request could work.</summary>
    bool IsInstalled { get; }

    /// <summary>
    /// Installed, but not the plug-in this app carries (the app was updated and the plug-in wasn't): installing it
    /// again updates it.
    /// </summary>
    bool NeedsUpdate { get; }
}

/// <summary>What became of an unlock request.</summary>
public enum UnlockRequestResult
{
    /// <summary>Not delivered: no plug-in listening, the session isn't locked, or the pipe wasn't trusted.</summary>
    NotSent,
    /// <summary>The plug-in took it and asked the lock screen to sign in.</summary>
    Sent,
    /// <summary>The plug-in refuses: a sign-in with the stored password already failed during this lock.</summary>
    PasswordRejected,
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
    /// <returns>False if Windows refused: the session is not locked.</returns>
    bool Lock();

    /// <summary>
    /// Start the screensaver. Windows locks the session with it only if it is set to show the sign-in screen on resume.
    /// </summary>
    /// <returns>False if there is no screensaver to start.</returns>
    bool StartScreensaver();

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
/// What locking the PC came to, as opposed to what the settings asked for. Lock news carries it, so nothing reacts to a
/// lock that did not happen.
/// </summary>
public enum LockOutcome
{
    /// <summary>Nothing happened: Windows refused the lock.</summary>
    None = 0,
    /// <summary>The session is locked.</summary>
    SessionLocked,
    /// <summary>
    /// The screensaver runs. Windows may lock the session with it, at once or some seconds later, or not at all;
    /// <see cref="ISessionEvents"/> tells.
    /// </summary>
    ScreensaverStarted,
    /// <summary>Only the display was turned off.</summary>
    DisplayOff,
}

/// <summary>
/// How the PC is locked, for automatic locks and Lock Screen Now alike (macOS <c>lockOrSaveScreen</c>).
/// </summary>
public static class LockScreen
{
    /// <summary>
    /// Start the screensaver instead of locking, or lock and then, optionally, turn the screen off. Without a screensaver
    /// to start it locks too: the PC must not stay open.
    /// </summary>
    /// <returns>What came of it; <see cref="LockOutcome.None"/> if it did not work.</returns>
    public static LockOutcome LockAsConfigured(this IWorkstation workstation, Settings settings)
    {
        ArgumentNullException.ThrowIfNull(workstation);
        ArgumentNullException.ThrowIfNull(settings);

        if (settings.UseScreensaverToLock && workstation.StartScreensaver())
            return LockOutcome.ScreensaverStarted;

        if (!workstation.Lock())
            return LockOutcome.None; // and leave the screen on: turned off, the PC would look locked
        if (settings.TurnOffScreenOnLock)
            workstation.TurnOffDisplay();
        return LockOutcome.SessionLocked;
    }
}

/// <summary>
/// Lock Screen Now (the macOS AppDelegate's lockNow): locks with the current lock options, even during the dry
/// run, then reports it to its one listener, the unlocker: with real unlock it waits for the device to go away
/// before unlocking again, and it tells the parts that react (media is paused).
/// </summary>
/// <param name="workstation">The real workstation: the user asked for this lock.</param>
/// <param name="settings">The current settings, read at each lock.</param>
public sealed class ManualLock(IWorkstation workstation, Func<Settings> settings)
{
    private readonly IWorkstation _workstation = workstation ?? throw new ArgumentNullException(nameof(workstation));
    private readonly Func<Settings> _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    private readonly SingleListener<Action<LockOutcome>> _listener = new();

    /// <summary>Report each <see cref="LockNow"/> that worked, and what it came to, until the returned handle is disposed.</summary>
    /// <exception cref="InvalidOperationException">Someone already listens.</exception>
    public IDisposable Listen(Action<LockOutcome> locked) => _listener.Listen(locked);

    public void LockNow()
    {
        var outcome = _workstation.LockAsConfigured(_settings());
        if (outcome != LockOutcome.None)
            _listener.Current?.Invoke(outcome);
    }
}
