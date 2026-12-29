namespace BLEUnlock.Proximity;

/// <summary>Who locked the session, which decides what may undo the lock.</summary>
public enum LockKind
{
    /// <summary>The engine locked it because the device went away.</summary>
    Automatic,
    /// <summary>A lock the app didn't make: Win+L, Windows' idle lock, or one from before the app started.</summary>
    Other,
    /// <summary>The dry run: the engine would have locked it.</summary>
    Simulated,
}

/// <summary>
/// One lock, from when the session locks until it unlocks: whether the device's presence may undo it, and what the
/// unlocker has tried. <see cref="ProximityUnlocker"/> makes a new one for each lock, so nothing (attempts, a rejected
/// password, "the device went away") carries over from the lock before.
/// </summary>
/// <param name="kind">Who locked it.</param>
/// <param name="lockedAt">When, on the unlocker's clock.</param>
public sealed class SessionLock(LockKind kind, TimeSpan lockedAt)
{
    private bool _deviceWentAway;
    private bool _userWokeTheScreen;
    private bool _passwordRejected;
    private bool _warnedNoPassword;
    private UnlockRequestResult _reportedFailure = UnlockRequestResult.Sent; // none yet
    private readonly HashSet<UnlockObstacle> _reportedObstacles = [];
    private int _attempts;
    private TimeSpan? _lastAttemptAt;
    private (UnlockRequest Request, TimeSpan At)? _lastRequest;

    /// <summary>Who locked it. Windows may report a lock before the app's own event says that it was the app's.</summary>
    public LockKind Kind { get; set; } = kind;

    public TimeSpan LockedAt { get; } = lockedAt;

    /// <summary>
    /// Whether this lock's own rule lets the device's presence undo it (PLAN §6 decision 15).
    /// </summary>
    /// <param name="otherLocks">The user's choice for locks the app didn't make.</param>
#pragma warning disable IDE0055 // aligned by hand
    public bool MayBeUndone(OtherLockUnlock otherLocks) => Kind switch
    {
        LockKind.Automatic => true,
        LockKind.Simulated => true,
        LockKind.Other     => otherLocks switch
        {
            OtherLockUnlock.AwayAndBack => _deviceWentAway,
            OtherLockUnlock.ScreenWake  => _deviceWentAway || _userWokeTheScreen,
            _                           => false,
        },
        // Fail closed: a lock kind added later is not undone.
        _                  => false,
    };
#pragma warning restore IDE0055

    /// <summary>
    /// The device is away: the Win+L rule is satisfied on its return, which also earns a fresh set of attempts.
    /// </summary>
    public void DeviceWentAway()
    {
        _deviceWentAway = true;
        _attempts = 0;
        _lastAttemptAt = null;
    }

    /// <summary>Someone at the PC, not the app, turned the display on.</summary>
    public void UserWokeTheScreen() => _userWokeTheScreen = true;

    /// <summary>Whether the plug-in may be asked now: not too often, not too soon, and not after a rejected password.</summary>
    public bool MayAttempt(TimeSpan now) =>
        !_passwordRejected && _attempts < ProximityUnlocker.MaxAttempts
        && (_lastAttemptAt is not { } last || now - last >= ProximityUnlocker.RetryInterval);

    /// <summary>The last attempt has had its time, and there won't be another. After a rejected password that was said already.</summary>
    public bool HasGivenUp(TimeSpan now) =>
        !_passwordRejected && _attempts >= ProximityUnlocker.MaxAttempts
        && _lastAttemptAt is { } last && now - last >= ProximityUnlocker.RetryInterval;

    public void AttemptMade(TimeSpan now)
    {
        _attempts++;
        _lastAttemptAt = now;
    }

    /// <summary>
    /// The stored password failed: no more attempts during this lock (Windows locks accounts out after repeated failures),
    /// and the request it was used for doesn't explain a later unlock.
    /// </summary>
    public void PasswordWasRejected()
    {
        _passwordRejected = true;
        _lastRequest = null;
    }

    /// <summary>True the first time: the missing password is reported once per lock.</summary>
    public bool ShouldWarnAboutMissingPassword()
    {
        var first = !_warnedNoPassword;
        _warnedNoPassword = true;
        return first;
    }

    /// <summary>True for a reason that differs from the last one reported: a retry that fails the same way isn't news.</summary>
    public bool ShouldReportNotSent(UnlockRequestResult why)
    {
        var isNews = why != _reportedFailure;
        _reportedFailure = why;
        return isNews;
    }

    /// <summary>True the first time for each reason the PC stays locked; never for a dry run, which locks nothing.</summary>
    public bool ShouldReport(UnlockObstacle why) => Kind != LockKind.Simulated && _reportedObstacles.Add(why);

    /// <summary>The plug-in was asked to unlock.</summary>
    public void Requested(UnlockRequest request, TimeSpan now) => _lastRequest = (request, now);

    /// <summary>The app's request that explains an unlock at this time, or null: someone unlocked by hand.</summary>
    public UnlockRequest? RequestBehindUnlockAt(TimeSpan now) =>
        _lastRequest is { } last && now - last.At <= ProximityUnlocker.UnlockAttribution ? last.Request : null;
}
