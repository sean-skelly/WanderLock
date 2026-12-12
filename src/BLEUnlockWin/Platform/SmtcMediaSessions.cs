using System.Diagnostics;
using BLEUnlockWin.Model.Services;
using Windows.Media.Control;

namespace BLEUnlockWin.Platform;

/// <summary>
/// Media sessions through the System Media Transport Controls: every app that shows in the Windows media
/// flyout (Spotify, browsers, Media Player, …), identified by its app ID.
/// </summary>
public sealed class SmtcMediaSessions : IMediaSessions
{
    public async Task<IReadOnlyList<string>> PausePlayingAsync()
    {
        var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        var paused = new List<string>();
        foreach (var session in manager.GetSessions())
        {
            if (session.GetPlaybackInfo()?.PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                continue;
            if (await session.TryPauseAsync())
                paused.Add(session.SourceAppUserModelId);
            else
                Debug.WriteLine($"[Media] Could not pause {session.SourceAppUserModelId}");
        }
        return paused;
    }

    public async Task ResumeAsync(IReadOnlyCollection<string> sessions)
    {
        var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        foreach (var session in manager.GetSessions())
        {
            // Only what this app paused, and only if it is still paused (the user may have resumed or stopped it).
            if (sessions.Contains(session.SourceAppUserModelId)
                && session.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused)
            {
                await session.TryPlayAsync();
            }
        }
    }
}

/// <summary>
/// Starts processes with no window and without waiting, for the event script.
/// </summary>
public sealed class ProcessLauncher : IProcessLauncher
{
    public void Start(string fileName, IReadOnlyList<string> arguments)
    {
        var info = new ProcessStartInfo(fileName) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in arguments)
            info.ArgumentList.Add(argument);
        using var process = Process.Start(info);
    }
}
