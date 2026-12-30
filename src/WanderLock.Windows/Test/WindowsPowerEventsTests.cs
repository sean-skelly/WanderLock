using Microsoft.Win32;

namespace WanderLock.Windows.Test;

/// <summary>
/// <see cref="WindowsPowerEvents"/> turns Windows' power-mode changes into sleep and wake, posted to the given
/// context (the UI thread in the app).
/// </summary>
public class WindowsPowerEventsTests
{
    [Theory]
    [InlineData(PowerModes.Suspend, 1, 0)]
    [InlineData(PowerModes.Resume, 0, 1)]
    [InlineData(PowerModes.StatusChange, 0, 0)]
    public void WindowsPowerEvents_MapsPowerModes(PowerModes mode, int expectedSuspends, int expectedResumes)
    {
        using var power = new WindowsPowerEvents(context: null);
        int suspends = 0, resumes = 0;
        using var listening = power.Listen(() => suspends++, () => resumes++);

        power.HandlePowerModeChanged(mode);

        Assert.Equal(expectedSuspends, suspends);
        Assert.Equal(expectedResumes, resumes);
    }

    [Fact]
    public void WindowsPowerEvents_PostsToTheGivenContext()
    {
        var context = new RecordingContext();
        using var power = new WindowsPowerEvents(context);
        var raised = false;
        using var listening = power.Listen(() => raised = true, () => { });

        power.HandlePowerModeChanged(PowerModes.Suspend);
        Assert.False(raised);

        context.RunAll();
        Assert.True(raised);
    }

    [Fact]
    public void WithoutAListener_NothingIsPosted()
    {
        var context = new RecordingContext();
        using var power = new WindowsPowerEvents(context);

        power.HandlePowerModeChanged(PowerModes.Suspend);
        power.HandlePowerModeChanged(PowerModes.Resume);

        Assert.Equal(0, context.Count);
    }

    [Fact]
    public void ASecondListener_IsRefused()
    {
        using var power = new WindowsPowerEvents(context: null);
        using var listening = power.Listen(() => { }, () => { });

        Assert.Throws<InvalidOperationException>(() => power.Listen(() => { }, () => { }));
    }

    private sealed class RecordingContext : SynchronizationContext
    {
        private readonly List<(SendOrPostCallback Callback, object? State)> _posted = [];
        public override void Post(SendOrPostCallback d, object? state) => _posted.Add((d, state));
        public int Count => _posted.Count;
        public void RunAll() { foreach (var (callback, state) in _posted) callback(state); }
    }
}