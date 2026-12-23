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
/// that after the session is unlocked, or when the user returns to a display that was only turned off.
/// </summary>
/// <param name="settings">The current settings, read at each lock.</param>
public sealed class MediaPauser(IMediaSessions media, Func<Settings> settings) : IAutomationReaction
{
    private readonly IMediaSessions _media = media ?? throw new ArgumentNullException(nameof(media));
    private readonly Func<Settings> _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    private readonly HashSet<string> _paused = [];
    private bool _onlyDisplayOff; // the last lock only turned the display off
    private Task _pausing = Task.CompletedTask; // pauses still waiting for Windows' answer; a resume waits for them

    // A lock the user asked for (Lock Screen Now) is always real.
    public void ManuallyLocked()
    {
        _onlyDisplayOff = false;
        Pause();
    }

    public void AutomaticallyLocked(AutomaticLock locked)
    {
        if (locked.IsSimulated)
            return;
        _onlyDisplayOff = !locked.LockedSession;
        Pause();
    }

    // With a real lock the user is back only once the session is unlocked; a display that was only
    // turned off is back on as soon as the engine reports the return.
    public void UserReturned(PresenceUpdate update)
    {
        if (_onlyDisplayOff)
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
        _onlyDisplayOff = false;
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
