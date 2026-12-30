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
        using var session = new WindowsSessionEvents(context: null);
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
        using var session = new WindowsSessionEvents(context: null);
        var locks = 0;
        using var listening = session.Listen(() => locks++, () => { });

        session.HandleSessionSwitch(reason);

        Assert.Equal(expected, locks);
    }

    [Fact]
    public void PostsToTheGivenContext()
    {
        var context = new RecordingContext();
        using var session = new WindowsSessionEvents(context);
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
        using var session = new WindowsSessionEvents(context);

        session.HandleSessionSwitch(SessionSwitchReason.SessionUnlock);

        Assert.Equal(0, context.Count);
    }

    [Fact]
    public void ASecondListener_IsRefused()
    {
        using var session = new WindowsSessionEvents(context: null);
        using var listening = session.Listen(() => { }, () => { });

        Assert.Throws<InvalidOperationException>(() => session.Listen(() => { }, () => { }));
    }

    private sealed class RecordingContext : SynchronizationContext
    {
        private readonly List<(SendOrPostCallback Callback, object? State)> _posted = [];
        public override void Post(SendOrPostCallback d, object? state) => _posted.Add((d, state));
        public int Count => _posted.Count;
        public void RunAll() { foreach (var (callback, state) in _posted) callback(state); }
    }
}
