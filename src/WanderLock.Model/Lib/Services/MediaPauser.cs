namespace WanderLock.Services;

/// <summary>
/// The media sessions Windows knows about (System Media Transport Controls).
/// </summary>
public interface IMediaSessions
{
    /// <summary>Pause every playing session; returns the ones that were paused.</summary>
    Task<IReadOnlyList<string>> PausePlayingAsync();

    /// <summary>Resume the given sessions, if they are still paused.</summary>
    Task<MediaResume> ResumeAsync(IReadOnlyCollection<string> sessions);
}

/// <summary>What came of resuming media. A session in neither list was started or stopped by the user meanwhile.</summary>
/// <param name="Resumed">The sessions that play again.</param>
/// <param name="NotReady">Those that Windows doesn't list, or that can't play yet: worth another try.</param>
public sealed record MediaResume(IReadOnlyList<string> Resumed, IReadOnlyList<string> NotReady);

/// <summary>
/// Pause media while locked (macOS "Pause Now Playing while Locked", AppDelegate.pauseNowPlaying and
/// playNowPlaying): pause what is playing when the app locks the PC or turns the display off, and resume only
/// that after the session is unlocked, or when the user returns to a PC that was never locked (only the display was
/// turned off).
/// </summary>
/// <remarks>
/// Browsers take a paused video out of Windows' media controls while the PC is locked, and notice the unlock up to a
/// second late. So what isn't there right after the unlock is looked for again, for <see cref="ResumeWindow"/>.
/// </remarks>
/// <param name="settings">The current settings, read at each lock.</param>
/// <param name="delay">Waits before looking again; <see cref="Task.Delay(TimeSpan)"/> by default.</param>
public sealed class MediaPauser(IMediaSessions media, Func<Settings> settings, ILog log, Func<TimeSpan, Task>? delay = null)
    : IAutomationReaction
{
    /// <summary>How long after the unlock to look for media that isn't back yet.</summary>
    public static readonly TimeSpan ResumeWindow = TimeSpan.FromSeconds(5);

    /// <summary>How long to wait before looking again.</summary>
    public static readonly TimeSpan ResumeInterval = TimeSpan.FromMilliseconds(250);

    private readonly IMediaSessions _media = media ?? throw new ArgumentNullException(nameof(media));
    private readonly Func<Settings> _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    private readonly ILog _log = log ?? throw new ArgumentNullException(nameof(log));
    private readonly Func<TimeSpan, Task> _delay = delay ?? Task.Delay;
    private readonly HashSet<string> _paused = [];
    private bool _resumeOnReturn; // only the display is off: no session unlock will come
    private int _locks; // counted, so that a resume still looking for its media notices a new lock
    private Task _pausing = Task.CompletedTask; // pauses still waiting for Windows' answer; a resume waits for them

    // Now only an unlock brings the user back, also when only the display was turned off before.
    public void SessionLocked(bool byApp, bool userHadLeft)
    {
        _locks++;
        _resumeOnReturn = false;
    }

    public void AutomaticallyLocked(AwayAction locked)
    {
        if (locked.IsSimulated)
            return;
        _locks++;
        _resumeOnReturn = locked.Outcome != AwayOutcome.SessionLocked;
        Pause();
    }

    // With a locked session the user is back only once it is unlocked; without one, as soon as the engine reports it.
    public void UserReturned(PresenceUpdate update, AwayAction left, bool wokeDisplay)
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
        var locks = _locks;
        await _pausing; // an unlock right after the lock: resume what that pause paused, not leave it paused
        if (_paused.Count == 0)
            return;
        IReadOnlyList<string> sessions = [.. _paused];
        _paused.Clear();
        try
        {
            for (var waited = TimeSpan.Zero; ; waited += ResumeInterval)
            {
                if (_locks != locks) // locked again: the rest is for the next unlock
                {
                    _paused.UnionWith(sessions);
                    return;
                }
                var result = await _media.ResumeAsync(sessions);
                if (result.Resumed.Count > 0)
                    _log.Info($"Resumed media in {result.Resumed.Count} app(s)");
                sessions = result.NotReady;
                if (sessions.Count == 0)
                    return;
                if (waited >= ResumeWindow)
                {
                    _log.Info($"Media in {sessions.Count} app(s) didn't resume");
                    return;
                }
                await _delay(ResumeInterval);
            }
        }
        catch (Exception ex)
        {
            _log.Problem("Resuming media failed", ex);
        }
    }
}
