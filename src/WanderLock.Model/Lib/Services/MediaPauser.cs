namespace WanderLock.Services;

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
/// turned off).
/// </summary>
/// <param name="settings">The current settings, read at each lock.</param>
public sealed class MediaPauser(IMediaSessions media, Func<Settings> settings, ILog log) : IAutomationReaction
{
    private readonly IMediaSessions _media = media ?? throw new ArgumentNullException(nameof(media));
    private readonly Func<Settings> _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    private readonly ILog _log = log ?? throw new ArgumentNullException(nameof(log));
    private readonly HashSet<string> _paused = [];
    private bool _resumeOnReturn; // only the display is off: no session unlock will come
    private Task _pausing = Task.CompletedTask; // pauses still waiting for Windows' answer; a resume waits for them

    // Now only an unlock brings the user back, also when only the display was turned off before.
    public void SessionLocked(bool byApp) => _resumeOnReturn = false;

    public void AutomaticallyLocked(AwayAction locked)
    {
        if (locked.IsSimulated)
            return;
        _resumeOnReturn = locked.Outcome != AwayOutcome.SessionLocked;
        Pause();
    }

    // With a locked session the user is back only once it is unlocked; without one, as soon as the engine reports it.
    public void UserReturned(PresenceUpdate update, bool wokeDisplay)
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
            var paused = await _media.PausePlayingAsync();
            foreach (var session in paused)
                _paused.Add(session);
            if (paused.Count > 0)
                _log.Info($"Paused media in {paused.Count} app(s)");
            else
                _log.Detail($"No media was playing, so none was paused");
        }
        catch (Exception ex)
        {
            // Media control is a convenience: never let it disturb locking.
            _log.Problem("Pausing media failed", ex);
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
            _log.Info($"Resumed media in {sessions.Count} app(s)");
        }
        catch (Exception ex)
        {
            _log.Problem("Resuming media failed", ex);
        }
    }
}
