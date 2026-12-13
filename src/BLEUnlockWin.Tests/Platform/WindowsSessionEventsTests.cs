using BLEUnlockWin.Platform;
using Microsoft.Win32;
using Xunit;

namespace BLEUnlockWin.Tests.Platform;

/// <summary>
/// Session unlock notifications (macOS "com.apple.screenIsUnlocked"), posted to the app's thread.
/// </summary>
public class WindowsSessionEventsTests
{
    [Theory]
    [InlineData(SessionSwitchReason.SessionUnlock, 1)]
    [InlineData(SessionSwitchReason.SessionLock, 0)]
    [InlineData(SessionSwitchReason.RemoteConnect, 0)]
    public void RaisesUnlocked_OnlyForSessionUnlock(SessionSwitchReason reason, int expected)
    {
        using var session = new WindowsSessionEvents(context: null);
        var unlocks = 0;
        session.Unlocked += (_, _) => unlocks++;

        session.HandleSessionSwitch(reason);

        Assert.Equal(expected, unlocks);
    }

    [Theory]
    [InlineData(SessionSwitchReason.SessionLock, 1)]
    [InlineData(SessionSwitchReason.SessionUnlock, 0)]
    [InlineData(SessionSwitchReason.ConsoleDisconnect, 0)]
    public void RaisesLocked_OnlyForSessionLock(SessionSwitchReason reason, int expected)
    {
        using var session = new WindowsSessionEvents(context: null);
        var locks = 0;
        session.Locked += (_, _) => locks++;

        session.HandleSessionSwitch(reason);

        Assert.Equal(expected, locks);
    }

    [Fact]
    public void PostsToTheGivenContext()
    {
        var context = new RecordingContext();
        using var session = new WindowsSessionEvents(context);
        var raised = false;
        session.Unlocked += (_, _) => raised = true;

        session.HandleSessionSwitch(SessionSwitchReason.SessionUnlock);
        Assert.False(raised);

        context.RunAll();
        Assert.True(raised);
    }

    private sealed class RecordingContext : SynchronizationContext
    {
        private readonly List<(SendOrPostCallback Callback, object? State)> _posted = new();
        public override void Post(SendOrPostCallback d, object? state) => _posted.Add((d, state));
        public void RunAll() { foreach (var (callback, state) in _posted) callback(state); }
    }
}
