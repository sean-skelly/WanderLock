namespace WanderLock.Proximity;

/// <summary>Why the app leaves the PC locked although a device is close.</summary>
public enum UnlockObstacle
{
    /// <summary>The user has not turned unlocking on.</summary>
    TurnedOff,
    /// <summary>A newer version of the app saved the settings, in a format that this one doesn't know.</summary>
    NewerSettings,
    /// <summary>The sign-in plug-in isn't installed.</summary>
    NotInstalled,
    /// <summary>The installed sign-in plug-in doesn't work with this version of the app.</summary>
    NeedsUpdate,
    /// <summary>The display is off, and Wake the Display is too.</summary>
    DisplayOff,
    /// <summary>Win+L, Windows' idle lock and the like, which <see cref="Settings.OtherLockUnlock"/> doesn't let it undo yet.</summary>
    NotLockedByTheApp,
    /// <summary>The close device is followed by name, and those may only lock.</summary>
    DeviceOnlyLocks,
    /// <summary>One device is close, but the lock rule holds because another is away.</summary>
    AnotherDeviceAway,
    /// <summary>One device is close, but all of them have to be.</summary>
    AnotherDeviceNotClose,
    /// <summary>All attempts for this lock are used up.</summary>
    GaveUp,
}

/// <summary>Why nothing is done although the lock rule holds.</summary>
public enum NoLockReason
{
    /// <summary>Neither locking nor turning the display off is chosen for when the user is away.</summary>
    BothActionsOff,
    /// <summary>The app acted on this absence already, and whoever uses the PC now signed in by hand.</summary>
    AlreadyDone,
    /// <summary>The signal is lost, and a lost signal may not lock the PC (<see cref="Settings.LockOnSignalLoss"/>).</summary>
    SignalLossIgnored,
    /// <summary>The signal is no longer weak, but not close either. The engine keeps checking.</summary>
    SignalImproved,
}

/// <summary>
/// One part of the app that reacts to what automation and unlocking did: the status line, notifications, media, the
/// event script, update checks, the log. Every method does nothing unless the part implements it. The parts hear the news
/// through <see cref="AutomationReactions"/>, after the decision path (monitor, engine, unlocker) has acted on it.
/// </summary>
public interface IAutomationReaction
{
    /// <summary>
    /// The engine locked the PC or turned the display off (in a dry run: would have). Told again
    /// (<see cref="AwayAction.IsRepeat"/>) only if <see cref="LockDelayed"/> took it back as <see cref="LockDelay.Unfinished"/>.
    /// </summary>
    void AutomaticallyLocked(AwayAction locked) { }

    /// <summary>A lock is due but held up: once for each cause, until the device is back or the PC locks.</summary>
    void LockDelayed(DelayedAwayAction delayed) { }

    /// <summary>A device is away, but nothing is done; once for each reason, until the device is back or the PC locks.</summary>
    void NotLocked(NoLockReason why, Guid? device) { }

    /// <summary>
    /// Stable close evidence arrived after an automatic lock, or after only the display was turned off: once for each.
    /// The PC may still be locked, or the user may have unlocked it by hand before.
    /// </summary>
    /// <param name="update">The device that came back.</param>
    /// <param name="left">What the return ends, as it was told to <see cref="AutomaticallyLocked"/>.</param>
    /// <param name="wokeDisplay">Whether the engine turned the display back on (in a dry run: would have).</param>
    void UserReturned(PresenceUpdate update, AwayAction left, bool wokeDisplay) { }

    /// <summary>
    /// Windows locked the session, for whatever reason; after <see cref="AutomaticallyLocked"/>, or before it if Windows
    /// was quicker.
    /// </summary>
    /// <param name="byApp">Whether it is the app's own lock, as far as is known by then.</param>
    /// <param name="userHadLeft">For another lock: whether the user counts as gone already, so that coming back is enough
    /// to undo it. Never for the app's own, where it doesn't matter.</param>
    void SessionLocked(bool byApp, bool userHadLeft) { }

    /// <summary>The PC stays locked although a device is close; once per lock for each reason, and not in a dry run.</summary>
    void UnlockHeldBack(UnlockObstacle why) { }

    /// <summary>The app woke the display of the locked PC because a device is close; not told again for a retry.</summary>
    /// <param name="isSimulated">Whether it was a dry run, which would have woken it.</param>
    void LockedDisplayWoken(bool isSimulated) { }

    /// <summary>The PC was locked, but its display stays on, because the user was back before the lock was confirmed
    /// (or the PC had slept).</summary>
    void DisplayLeftOn() { }

    /// <summary>The session was unlocked, by anyone; after <see cref="Unlocked"/> or <see cref="UnlockedManually"/>.</summary>
    void SessionUnlocked() { }

    /// <summary>The sign-in plug-in was asked to unlock, or in a dry run would have been.</summary>
    void UnlockRequested(UnlockRequest request) { }

    /// <summary>The app should unlock, but the sign-in plug-in didn't take the request; once per lock for each reason.</summary>
    void UnlockNotSent(UnlockAnswer why) { }

    /// <summary>The session unlocked right after a request (the macOS <c>unlocked</c> script event).</summary>
    void Unlocked(UnlockRequest request) { }

    /// <summary>The session was unlocked by hand while unlocking is on (the <c>unlocked-manually</c> script event).</summary>
    void UnlockedManually() { }

    /// <summary>The app should unlock but no password is stored (once per lock).</summary>
    void PasswordMissing() { }

    /// <summary>A sign-in with the stored password failed; no more requests until the next lock (once per lock).</summary>
    void PasswordRejected(UnlockAnswer why) { }
}

/// <summary>
/// Tells each part that reacts to automation and unlocking what happened, in the order the parts are given. A part
/// that throws is reported to <c>failed</c> and the others still hear the news: a toast
/// that can't be shown must not keep media from being paused.
/// </summary>
/// <remarks>The engine and the unlocker report here once they have acted, so the decision path always comes first.</remarks>
public sealed class AutomationReactions : IAutomationReaction
{
    private readonly IAutomationReaction[] _parts;
    private readonly Action<Exception> _failed;

    /// <param name="parts">The parts, in the order they hear the news.</param>
    /// <param name="failed">Told about a part that threw.</param>
    public AutomationReactions(IEnumerable<IAutomationReaction> parts, Action<Exception> failed)
    {
        ArgumentNullException.ThrowIfNull(parts);
        _parts = [.. parts];
        foreach (var part in _parts)
            ArgumentNullException.ThrowIfNull(part, nameof(parts));
        _failed = failed ?? throw new ArgumentNullException(nameof(failed));
    }

    /// <summary>No parts: for an engine or unlocker that nothing reacts to (tests, tools).</summary>
    public static IAutomationReaction None { get; } = new AutomationReactions([], _ => { });

    /// <summary>The parts, in the order they hear the news.</summary>
    public IReadOnlyList<IAutomationReaction> Parts => _parts;

    public void AutomaticallyLocked(AwayAction locked) => Tell(part => part.AutomaticallyLocked(locked));

    public void LockDelayed(DelayedAwayAction delayed) => Tell(part => part.LockDelayed(delayed));

    public void NotLocked(NoLockReason why, Guid? device) => Tell(part => part.NotLocked(why, device));

    public void UserReturned(PresenceUpdate update, AwayAction left, bool wokeDisplay) =>
        Tell(part => part.UserReturned(update, left, wokeDisplay));

    public void SessionLocked(bool byApp, bool userHadLeft) => Tell(part => part.SessionLocked(byApp, userHadLeft));

    public void UnlockHeldBack(UnlockObstacle why) => Tell(part => part.UnlockHeldBack(why));

    public void LockedDisplayWoken(bool isSimulated) => Tell(part => part.LockedDisplayWoken(isSimulated));

    public void DisplayLeftOn() => Tell(part => part.DisplayLeftOn());

    public void SessionUnlocked() => Tell(part => part.SessionUnlocked());

    public void UnlockRequested(UnlockRequest request) => Tell(part => part.UnlockRequested(request));

    public void UnlockNotSent(UnlockAnswer why) => Tell(part => part.UnlockNotSent(why));

    public void Unlocked(UnlockRequest request) => Tell(part => part.Unlocked(request));

    public void UnlockedManually() => Tell(part => part.UnlockedManually());

    public void PasswordMissing() => Tell(part => part.PasswordMissing());

    public void PasswordRejected(UnlockAnswer why) => Tell(part => part.PasswordRejected(why));

    private void Tell(Action<IAutomationReaction> news)
    {
        foreach (var part in _parts)
        {
            try
            {
                news(part);
            }
            catch (Exception ex)
            {
                _failed(ex);
            }
        }
    }
}
