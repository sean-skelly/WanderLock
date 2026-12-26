using System.Diagnostics;

namespace BLEUnlock.Services;

/// <summary>
/// The media sessions Windows knows about (System Media Transport Controls).
/// </summary>
public interface IMediaSessions
{
    /// <summary>Pause every playing session; returns the ones that were paused.</summary>
    Task<IReadOnlyList<string>> PausePlayingAsync();

    /// <summary>Resume the given sessions, if they are still paused.</summary>
    Task ResumeAsync(IReadOnlyCollection<string> sessions);
}

/// <summary>
/// Pause media while locked (macOS "Pause Now Playing while Locked", AppDelegate.pauseNowPlaying and
/// playNowPlaying): pause what is playing when the app locks the PC or turns the display off, and resume only
/// that after the session is unlocked, or when the user returns to a PC that was never locked (only the display was
/// turned off, or the screensaver ran).
/// </summary>
/// <param name="settings">The current settings, read at each lock.</param>
public sealed class MediaPauser(IMediaSessions media, Func<Settings> settings) : IAutomationReaction
{
    private readonly IMediaSessions _media = media ?? throw new ArgumentNullException(nameof(media));
    private readonly Func<Settings> _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    private readonly HashSet<string> _paused = [];
    private bool _resumeOnReturn; // the last lock has not locked the session: only the display is off, or the screensaver runs
    private Task _pausing = Task.CompletedTask; // pauses still waiting for Windows' answer; a resume waits for them

    // A lock the user asked for (Lock Screen Now) is always real. A screensaver may lock nothing, though, and nobody
    // reports when it ends, so with it media waits for SessionLocked: paused now, it might never be resumed.
    public void ManuallyLocked(LockOutcome outcome)
    {
        _resumeOnReturn = false;
        if (outcome != LockOutcome.ScreensaverStarted)
            Pause();
    }

    // Now only an unlock brings the user back, also when it was the screensaver or a display turned off before.
    public void SessionLocked(LockKind kind)
    {
        _resumeOnReturn = false;
        if (kind == LockKind.Manual)
            Pause(); // finds nothing left to pause, unless Lock Screen Now started the screensaver
    }

    public void AutomaticallyLocked(AutomaticLock locked)
    {
        if (locked.IsSimulated)
            return;
        _resumeOnReturn = locked.Outcome != LockOutcome.SessionLocked;
        Pause();
    }

    // With a locked session the user is back only once it is unlocked; without one, as soon as the engine reports it.
    public void UserReturned(PresenceUpdate update)
    {
        if (_resumeOnReturn)
            _ = ResumeAsync();
    }

    public void SessionUnlocked() => _ = ResumeAsync();

    private void Pause() => _pausing = Task.WhenAll(_pausing, PauseAsync());

    private async Task PauseAsync()
    {
        if (!_settings().PauseMediaWhileLocked)
            return;
        try
        {
            foreach (var session in await _media.PausePlayingAsync())
                _paused.Add(session);
        }
        catch (Exception ex)
        {
            // Media control is a convenience: never let it disturb locking.
            Debug.WriteLine($"[Media] Pause failed: {ex.Message}");
        }
    }

    private async Task ResumeAsync()
    {
        _resumeOnReturn = false;
        await _pausing; // an unlock right after the lock: resume what that pause paused, not leave it paused
        if (_paused.Count == 0)
            return;
        var sessions = _paused.ToList();
        _paused.Clear();
        try
        {
            await _media.ResumeAsync(sessions);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Media] Resume failed: {ex.Message}");
        }
    }
}
