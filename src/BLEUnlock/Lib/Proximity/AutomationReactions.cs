using System.Diagnostics;

namespace BLEUnlock.Proximity;

/// <summary>
/// One part of the app that reacts to what automation and unlocking did: the status line, notifications, media, the
/// event script, update checks. Every method does nothing unless the part implements it. The parts hear the news
/// through <see cref="AutomationReactions"/>, after the decision path (monitor, engine, unlocker) has acted on it.
/// </summary>
public interface IAutomationReaction
{
    /// <summary>The engine locked the PC or turned the display off (in a dry run: would have).</summary>
    void AutomaticallyLocked(AutomaticLock locked) { }

    /// <summary>Stable close evidence arrived after an automatic lock or screen blank.</summary>
    void UserReturned(PresenceUpdate update) { }

    /// <summary>Lock Screen Now locked the PC, or started the screensaver.</summary>
    void ManuallyLocked(LockOutcome outcome) { }

    /// <summary>
    /// Windows locked the session, for whatever reason; after <see cref="AutomaticallyLocked"/> or
    /// <see cref="ManuallyLocked"/>, or before it if Windows was quicker (<paramref name="kind"/> is then
    /// <see cref="LockKind.Other"/>).
    /// </summary>
    void SessionLocked(LockKind kind) { }

    /// <summary>The session was unlocked, by anyone; after <see cref="Unlocked"/> or <see cref="Intruded"/>.</summary>
    void SessionUnlocked() { }

    /// <summary>The sign-in plug-in was asked to unlock, or in a dry run would have been.</summary>
    void UnlockRequested(UnlockRequest request) { }

    /// <summary>The session unlocked right after a request (the macOS <c>unlocked</c> script event).</summary>
    void Unlocked(UnlockRequest request) { }

    /// <summary>The session was unlocked by hand while unlocking is on (the macOS <c>intruded</c> script event).</summary>
    void Intruded() { }

    /// <summary>The app should unlock but no password is stored (once per lock).</summary>
    void PasswordMissing() { }

    /// <summary>A sign-in with the stored password failed; no more requests until the next lock (once per lock).</summary>
    void PasswordRejected() { }
}

/// <summary>
/// Tells each part that reacts to automation and unlocking what happened, in the order the parts are given. A part
/// that throws is reported to <c>failed</c> (by default the debug log) and the others still hear the news: a toast
/// that can't be shown must not keep media from being paused.
/// </summary>
/// <remarks>The engine and the unlocker report here once they have acted, so the decision path always comes first.</remarks>
public sealed class AutomationReactions : IAutomationReaction
{
    private readonly IAutomationReaction[] _parts;
    private readonly Action<Exception> _failed;

    /// <param name="parts">The parts, in the order they hear the news.</param>
    /// <param name="failed">Told about a part that threw; the debug log by default.</param>
    public AutomationReactions(IEnumerable<IAutomationReaction> parts, Action<Exception>? failed = null)
    {
        ArgumentNullException.ThrowIfNull(parts);
        _parts = [.. parts];
        foreach (var part in _parts)
            ArgumentNullException.ThrowIfNull(part, nameof(parts));
        _failed = failed ?? (ex => Debug.WriteLine($"[Reactions] {ex}"));
    }

    /// <summary>No parts: for an engine or unlocker that nothing reacts to (tests, tools).</summary>
    public static IAutomationReaction None { get; } = new AutomationReactions([]);

    /// <summary>The parts, in the order they hear the news.</summary>
    public IReadOnlyList<IAutomationReaction> Parts => _parts;

    public void AutomaticallyLocked(AutomaticLock locked) => Tell(part => part.AutomaticallyLocked(locked));

    public void UserReturned(PresenceUpdate update) => Tell(part => part.UserReturned(update));

    public void ManuallyLocked(LockOutcome outcome) => Tell(part => part.ManuallyLocked(outcome));

    public void SessionLocked(LockKind kind) => Tell(part => part.SessionLocked(kind));

    public void SessionUnlocked() => Tell(part => part.SessionUnlocked());

    public void UnlockRequested(UnlockRequest request) => Tell(part => part.UnlockRequested(request));

    public void Unlocked(UnlockRequest request) => Tell(part => part.Unlocked(request));

    public void Intruded() => Tell(part => part.Intruded());

    public void PasswordMissing() => Tell(part => part.PasswordMissing());

    public void PasswordRejected() => Tell(part => part.PasswordRejected());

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
