using Windows.Media.Control;
using Status = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace WanderLock.Windows.Test;

/// <summary>
/// Which media sessions <see cref="SmtcMediaSessions"/> pauses at a lock and resumes after it: only what was
/// playing, and afterwards only what it paused that is still paused, so music the user stopped or restarted
/// meanwhile is left alone. The sessions are faked; the real ones are the Windows media flyout's.
/// </summary>
public class SmtcMediaSessionsTests
{
    private static Mock<IMediaSession> Session(string appId, Status? status, bool succeeds = true)
    {
        var session = new Mock<IMediaSession>();
        session.SetupGet(s => s.AppId).Returns(appId);
        session.SetupGet(s => s.Status).Returns(status);
        session.Setup(s => s.TryPauseAsync()).ReturnsAsync(succeeds);
        session.Setup(s => s.TryPlayAsync()).ReturnsAsync(succeeds);
        return session;
    }

    private static SmtcMediaSessions With(params Mock<IMediaSession>[] sessions) =>
        new(() => Task.FromResult<IReadOnlyList<IMediaSession>>([.. sessions.Select(s => s.Object)]), NoLog.Instance);

    [Fact]
    public async Task Pause_PausesOnlyWhatIsPlaying()
    {
        var spotify = Session("Spotify", Status.Playing);
        var edge = Session("Edge", Status.Paused);
        var player = Session("Player", Status.Stopped);
        var unknown = Session("Unknown", status: null); // no playback information

        var paused = await With(spotify, edge, player, unknown).PausePlayingAsync();

        Assert.Equal(["Spotify"], paused);
        spotify.Verify(s => s.TryPauseAsync(), Times.Once());
        foreach (var other in new[] { edge, player, unknown })
            other.Verify(s => s.TryPauseAsync(), Times.Never());
    }

    [Fact]
    public async Task Pause_ReportsOnlyTheSessionsThatPaused()
    {
        // A session that refuses must not be resumed later: the app didn't pause it.
        var paused = await With(Session("Spotify", Status.Playing), Session("Teams", Status.Playing, succeeds: false))
            .PausePlayingAsync();

        Assert.Equal(["Spotify"], paused);
    }

    [Fact]
    public async Task Resume_PlaysOnlyWhatThisAppPaused_AndIsStillPaused()
    {
        var spotify = Session("Spotify", Status.Paused); // paused by the app: resumed
        var edge = Session("Edge", Status.Paused); // paused by the user: left paused
        var player = Session("Player", Status.Playing); // the user resumed it meanwhile
        var music = Session("Music", Status.Stopped); // the user stopped it meanwhile

        await With(spotify, edge, player, music).ResumeAsync(["Spotify", "Player", "Music"]);

        spotify.Verify(s => s.TryPlayAsync(), Times.Once());
        foreach (var other in new[] { edge, player, music })
            other.Verify(s => s.TryPlayAsync(), Times.Never());
    }

    [Fact]
    public async Task Resume_WithNothingPaused_PlaysNothing()
    {
        var spotify = Session("Spotify", Status.Paused);

        await With(spotify).ResumeAsync([]);

        spotify.Verify(s => s.TryPlayAsync(), Times.Never());
    }
}
