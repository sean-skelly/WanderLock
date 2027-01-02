using Microsoft.Win32;

namespace WanderLock.Windows.Test;

/// <summary>
/// Session unlock notifications (macOS "com.apple.screenIsUnlocked"), posted to the app's thread.
/// </summary>
public class WindowsSessionEventsTests
{
    [Theory]
    [InlineData(SessionSwitchReason.SessionUnlock, 1)]
    [InlineData(SessionSwitchReason.SessionLock, 0)]
    [InlineData(SessionSwitchReason.RemoteConnect, 0)]
    public void ReportsUnlocked_OnlyForSessionUnlock(SessionSwitchReason reason, int expected)
    {
        using var session = new WindowsSessionEvents(context: null, NoLog.Instance);
        var unlocks = 0;
        using var listening = session.Listen(() => { }, () => unlocks++);

        session.HandleSessionSwitch(reason);

        Assert.Equal(expected, unlocks);
    }

    [Theory]
    [InlineData(SessionSwitchReason.SessionLock, 1)]
    [InlineData(SessionSwitchReason.SessionUnlock, 0)]
    [InlineData(SessionSwitchReason.ConsoleDisconnect, 0)]
    public void ReportsLocked_OnlyForSessionLock(SessionSwitchReason reason, int expected)
    {
        using var session = new WindowsSessionEvents(context: null, NoLog.Instance);
        var locks = 0;
        using var listening = session.Listen(() => locks++, () => { });

        session.HandleSessionSwitch(reason);

        Assert.Equal(expected, locks);
    }

    [Fact]
    public void PostsToTheGivenContext()
    {
        var context = new RecordingContext();
        using var session = new WindowsSessionEvents(context, NoLog.Instance);
        var reported = false;
        using var listening = session.Listen(() => { }, () => reported = true);

        session.HandleSessionSwitch(SessionSwitchReason.SessionUnlock);
        Assert.False(reported);

        context.RunAll();
        Assert.True(reported);
    }

    [Fact]
    public void WithoutAListener_NothingIsPosted()
    {
        var context = new RecordingContext();
        using var session = new WindowsSessionEvents(context, NoLog.Instance);

        session.HandleSessionSwitch(SessionSwitchReason.SessionUnlock);

        Assert.Equal(0, context.Count);
    }

    [Fact]
    public void ASecondListener_IsRefused()
    {
        using var session = new WindowsSessionEvents(context: null, NoLog.Instance);
        using var listening = session.Listen(() => { }, () => { });

        Assert.Throws<InvalidOperationException>(() => session.Listen(() => { }, () => { }));
    }

    [Theory]
    [InlineData(SessionSwitchReason.ConsoleDisconnect, "This session left the screen: someone switched user, or connected by Remote Desktop")]
    [InlineData(SessionSwitchReason.ConsoleConnect, "This session is on the screen")]
    [InlineData(SessionSwitchReason.RemoteConnect, "Remote Desktop connected to this session")]
    [InlineData(SessionSwitchReason.RemoteDisconnect, "Remote Desktop disconnected from this session")]
    [InlineData(SessionSwitchReason.SessionLock, null)] // the unlocker knows more about these two
    [InlineData(SessionSwitchReason.SessionUnlock, null)]
    public void UserSwitchesAndRemoteDesktop_AreLogged(SessionSwitchReason reason, string? expected)
    {
        var log = new Mock<ILog>();
        var context = new RecordingContext();
        using var session = new WindowsSessionEvents(context, log.Object);

        session.HandleSessionSwitch(reason);
        log.VerifyNoOtherCalls(); // in the order of the other lines, so only from the app's thread
        context.RunAll();

        if (expected is null)
            log.VerifyNoOtherCalls();
        else
            log.Verify(l => l.Write(LogDetail.Normal, expected), Times.Once);
    }

    [Fact]
    public void Constructor_RequiresALog() =>
        Assert.Throws<ArgumentNullException>(() => new WindowsSessionEvents(context: null, null!));

    private sealed class RecordingContext : SynchronizationContext
    {
        private readonly List<(SendOrPostCallback Callback, object? State)> _posted = [];
        public override void Post(SendOrPostCallback d, object? state) => _posted.Add((d, state));
        public int Count => _posted.Count;
        public void RunAll() { foreach (var (callback, state) in _posted) callback(state); }
    }
}
