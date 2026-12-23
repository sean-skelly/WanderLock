using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Windows.Media.Control;
using PlaybackStatus = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace BLEUnlock.Windows;

/// <summary>One media session, as <see cref="SmtcMediaSessions"/> decides about it.</summary>
public interface IMediaSession
{
    /// <summary>The app playing it, which is how the session is found again after the lock.</summary>
    string AppId { get; }

    /// <summary>Whether it is playing, paused or stopped; null when the app gives no playback information.</summary>
    PlaybackStatus? Status { get; }

    Task<bool> TryPauseAsync();

    Task<bool> TryPlayAsync();
}

/// <summary>
/// Media sessions through the System Media Transport Controls: every app that shows in the Windows media
/// flyout (Spotify, browsers, Media Player, …), identified by its app ID.
/// </summary>
/// <param name="sessions">The current sessions; those in the Windows media flyout by default.</param>
public sealed class SmtcMediaSessions(Func<Task<IReadOnlyList<IMediaSession>>> sessions) : IMediaSessions
{
    private readonly Func<Task<IReadOnlyList<IMediaSession>>> _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));

    public SmtcMediaSessions()
        : this(SmtcSession.CurrentAsync)
    {
    }

    public async Task<IReadOnlyList<string>> PausePlayingAsync()
    {
        var paused = new List<string>();
        foreach (var session in await _sessions())
        {
            if (session.Status != PlaybackStatus.Playing)
                continue;
            if (await session.TryPauseAsync())
                paused.Add(session.AppId);
            else
                Debug.WriteLine($"[Media] Could not pause {session.AppId}");
        }
        return paused;
    }

    public async Task ResumeAsync(IReadOnlyCollection<string> sessions)
    {
        foreach (var session in await _sessions())
        {
            // Only what this app paused, and only if it is still paused (the user may have resumed or stopped it).
            if (sessions.Contains(session.AppId) && session.Status == PlaybackStatus.Paused)
                await session.TryPlayAsync();
        }
    }

    [ExcludeFromCodeCoverage(Justification = "The Windows media flyout's sessions; the rules above are tested")]
    private sealed class SmtcSession(GlobalSystemMediaTransportControlsSession session) : IMediaSession
    {
        public static async Task<IReadOnlyList<IMediaSession>> CurrentAsync()
        {
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            return [.. manager.GetSessions().Select(s => new SmtcSession(s))];
        }

        public string AppId => session.SourceAppUserModelId;

        public PlaybackStatus? Status => session.GetPlaybackInfo()?.PlaybackStatus;

        public async Task<bool> TryPauseAsync() => await session.TryPauseAsync();

        public async Task<bool> TryPlayAsync() => await session.TryPlayAsync();
    }
}
