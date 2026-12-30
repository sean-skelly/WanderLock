using System.Diagnostics.CodeAnalysis;
using Windows.Media.Control;
using PlaybackStatus = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace WanderLock.Windows;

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
/// <param name="log">Told about a session that doesn't pause.</param>
public sealed class SmtcMediaSessions(Func<Task<IReadOnlyList<IMediaSession>>> sessions, ILog log) : IMediaSessions
{
    private readonly Func<Task<IReadOnlyList<IMediaSession>>> _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
    private readonly ILog _log = log ?? throw new ArgumentNullException(nameof(log));

    public SmtcMediaSessions(ILog log)
        : this(SmtcSession.CurrentAsync, log)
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
                _log.Info($"A playing app didn't pause");
        }
        return paused;
    }

    public async Task<MediaResume> ResumeAsync(IReadOnlyCollection<string> sessions)
    {
        var resumed = new HashSet<string>();
        var leftAlone = new HashSet<string>();
        foreach (var session in await _sessions())
        {
            // Only what this app paused, and only if it is still paused (the user may have resumed or stopped it).
            if (!sessions.Contains(session.AppId))
                continue;
            if (session.Status is PlaybackStatus.Playing or PlaybackStatus.Stopped)
                leftAlone.Add(session.AppId);
            else if (session.Status == PlaybackStatus.Paused && await session.TryPlayAsync())
                resumed.Add(session.AppId);
        }
        return new MediaResume([.. resumed], [.. sessions.Except(resumed).Except(leftAlone)]);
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
