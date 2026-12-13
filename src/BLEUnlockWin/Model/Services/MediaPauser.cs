using System.Diagnostics;
using BLEUnlockWin.Model.Proximity;

namespace BLEUnlockWin.Model.Services;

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
public sealed class MediaPauser : IDisposable
{
    private readonly ProximityAutomationEngine _engine;
    private readonly ManualLock _manualLock;
    private readonly ISessionEvents _session;
    private readonly IMediaSessions _media;
    private readonly Func<Settings> _settings;
    private readonly HashSet<string> _paused = new();
    private UnlockStrategy? _lastStrategy;
    private bool _disposed;

    /// <param name="settings">The current settings, read at each lock.</param>
    public MediaPauser(ProximityAutomationEngine engine, ManualLock manualLock, ISessionEvents session, IMediaSessions media,
        Func<Settings> settings)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _manualLock = manualLock ?? throw new ArgumentNullException(nameof(manualLock));
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _media = media ?? throw new ArgumentNullException(nameof(media));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));

        _engine.AutomaticallyLocked += OnAutomaticallyLocked;
        _engine.UserReturned += OnUserReturned;
        _session.Unlocked += OnUnlocked;
        _manualLock.Locked += OnManualLock;
    }

    // A lock the user asked for (Lock Screen Now) is always real.
    private void OnManualLock(object? sender, EventArgs e)
    {
        _lastStrategy = UnlockStrategy.LockWorkstation;
        _ = PauseAsync();
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _engine.AutomaticallyLocked -= OnAutomaticallyLocked;
        _engine.UserReturned -= OnUserReturned;
        _session.Unlocked -= OnUnlocked;
        _manualLock.Locked -= OnManualLock;
    }

    private void OnAutomaticallyLocked(object? sender, AutomaticLockEventArgs e)
    {
        if (e.IsSimulated)
            return;
        _lastStrategy = e.Strategy;
        _ = PauseAsync();
    }

    // With a real lock the user is back only once the session is unlocked; a display that was only
    // turned off is back on as soon as the engine reports the return.
    private void OnUserReturned(object? sender, PresenceUpdate e)
    {
        if (_lastStrategy == UnlockStrategy.BlankScreen)
            _ = ResumeAsync();
    }

    private void OnUnlocked(object? sender, EventArgs e) => _ = ResumeAsync();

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
        _lastStrategy = null;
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
