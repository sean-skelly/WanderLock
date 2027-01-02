namespace WanderLock.Proximity;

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
    /// <summary>Ask the plug-in, which has the password (<see cref="IPasswordStore"/>).</summary>
    UnlockAnswer RequestUnlock();
}

/// <summary>
/// The sign-in plug-in's installation: what the tray menu offers to install, update or remove, and what an unlock needs.
/// </summary>
public interface IUnlockSupport
{
    /// <summary>Whether the plug-in is installed, so an unlock request could work.</summary>
    bool IsInstalled { get; }

    /// <summary>This app carries a newer plug-in than the installed one, which may still work: installing it again updates it.</summary>
    bool HasUpdate { get; }

    /// <summary>Installed, but this app can't work with it until it is updated.</summary>
    bool RequiresUpdate { get; }

    /// <summary>The version of the plug-in that this app would install.</summary>
    Version CarriedVersion { get; }
}

/// <summary>An unlock request's result, with what else the log should say about it.</summary>
/// <param name="Problem">The kind of error, if the connection failed in an unusual way, or why the system refused the sign-in
/// (<see cref="UnlockRequestResult.PasswordRejected"/>), if that is known: no message, which could hold private details;
/// otherwise empty.</param>
public readonly record struct UnlockAnswer(UnlockRequestResult Result, string Problem = "");

/// <summary>
/// What became of an unlock request. All but <see cref="Sent"/>, <see cref="PasswordRejected"/> and
/// <see cref="NoPassword"/> say why the plug-in didn't take it.
/// </summary>
public enum UnlockRequestResult
{
    /// <summary>The connection failed in some other way.</summary>
    Failed = 0,
    /// <summary>No plug-in is listening: this session's lock screen hasn't loaded it.</summary>
    NotListening,
    /// <summary>Someone other than Windows owns the pipe, so it was not asked.</summary>
    NotTrusted,
    /// <summary>Windows denied access to the pipe.</summary>
    AccessDenied,
    /// <summary>The plug-in didn't answer in time.</summary>
    NoAnswer,
    /// <summary>The plug-in says that the lock screen isn't asking for a sign-in.</summary>
    NotLocked,
    /// <summary>The plug-in refuses this user: the locked session is someone else's.</summary>
    Refused,
    /// <summary>The plug-in has no password for this user, or can't read it.</summary>
    NoPassword,
    /// <summary>The plug-in took it and asked the lock screen to sign in.</summary>
    Sent,
    /// <summary>The plug-in refuses: a sign-in with the stored password already failed during this lock.</summary>
    PasswordRejected,
}

/// <summary>
/// The PC-side actions the automation engine takes. The BLE device is only an RSSI source;
/// nothing is sent to it (DECISIONS.md 8).
/// </summary>
public interface IWorkstation
{
    /// <summary>Whether the session is currently locked.</summary>
    bool IsLocked { get; }

    /// <summary>
    /// Lock the workstation (Windows+L). Windows only starts the lock here, so it may still come to nothing:
    /// <see cref="CheckLock"/> says what became of it.
    /// </summary>
    /// <returns>False if Windows refused: the session is not locked.</returns>
    bool Lock();

    /// <summary>
    /// What became of the last <see cref="Lock"/> that Windows accepted. Ask about once a second, until it is no longer
    /// <see cref="LockProgress.Started"/>.
    /// </summary>
    LockProgress CheckLock() => LockProgress.None;

    /// <summary>Turn the display off. This alone doesn't lock the PC.</summary>
    void TurnOffDisplay();

    /// <summary>Turn the display back on.</summary>
    void WakeDisplay();

    /// <summary>
    /// True when actions are only reported, not taken (the dry run). Lock events carry it, so nothing reacts to a
    /// lock that didn't happen.
    /// </summary>
    bool IsSimulated => false;
}

/// <summary>What became of a lock that Windows accepted.</summary>
public enum LockProgress
{
    /// <summary>There is nothing to check: no lock was started, or it is only simulated.</summary>
    None = 0,
    /// <summary>Windows hasn't said yet that the session is locked.</summary>
    Started,
    /// <summary>The session was locked (it may have been unlocked again since).</summary>
    Locked,
    /// <summary>It came to nothing: the session is still open.</summary>
    Failed,
}

/// <summary>
/// What locking the PC came to, as opposed to what the settings asked for. Lock news carries it, so nothing reacts to a
/// lock that did not happen.
/// </summary>
public enum AwayOutcome
{
    /// <summary>Nothing happened: Windows refused the lock.</summary>
    None = 0,
    /// <summary>The session is locked.</summary>
    SessionLocked,
    /// <summary>Only the display was turned off.</summary>
    DisplayOff,
}
