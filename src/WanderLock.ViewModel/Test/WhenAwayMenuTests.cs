namespace WanderLock.ViewModel.Test;

/// <summary>
/// The When Away submenu (<see cref="WhenAwayMenu"/>), through the whole menu. Its checkboxes are tested together with those
/// under When Back, in <see cref="TrayMenuViewModelTests"/>.
/// </summary>
public sealed class WhenAwayMenuTests : TrayMenuTestBase
{
    [Fact]
    public void WhenAway_ListsWhatToDo_ThenWhenNotTo()
    {
        var texts = Menu("When Away").Children.Select(i => i.IsSeparator ? "---" : i.Text);

        Assert.Equal(
        [
            "Lock the PC", "Turn Off the Display", "Pause Media While Locked", "Show a Notification",
            "---",
            "Prevent Locking While PC Is in Use: 15 seconds",
        ], texts);
    }

    [Fact]
    public void TurningOffTheDisplay_DoesNotDependOnLocking()
    {
        Submenu("When Away", "Lock the PC").Invoke();

        Assert.All(Menu("When Away").Children.Where(i => !i.IsSeparator), i => Assert.True(i.IsEnabled));
    }

    [Fact]
    public void WithNothingTickedWhenAway_NothingIsLocked() // LOCK-1
    {
        Submenu("When Away", "Lock the PC").Invoke();
        MonitorViaMenu("Simulated Tag");

        RunSeconds(20);

        Assert.False(_settings.Settings.LockWhenAway);
        Assert.DoesNotContain(Menu("Setup").Children, i => i.Key == "last-lock");
    }

    [Fact]
    public void PreventLockingWhileInUse_OffAndDurations() // LOCK-10
    {
        TrayMenuItem InUse() => Assert.Single(Menu("When Away").Children, i => i.Key == "in-use");
        TrayMenuItem Choice(string text) => Assert.Single(InUse().Children, i => i.Text == text);
        Assert.Equal(["Off", "5 seconds", "10 seconds", "15 seconds", "30 seconds", "1 minute"], InUse().Children.Select(i => i.Text));
        Assert.Equal("15 seconds", Assert.Single(InUse().Children, i => i.IsChecked).Text);

        Choice("Off").Invoke();
        Assert.False(_settings.Settings.PreventLockWhileInUse);
        Assert.Equal("Prevent Locking While PC Is in Use: Off", InUse().Text);
        Assert.Equal("Off", Assert.Single(InUse().Children, i => i.IsChecked).Text);

        Choice("1 minute").Invoke();
        Assert.True(_settings.Settings.PreventLockWhileInUse);
        Assert.Equal(60_000, _settings.Settings.InUseFor);
        Assert.Equal("Prevent Locking While PC Is in Use: 1 minute", InUse().Text);
        Assert.Equal("1 minute", Assert.Single(InUse().Children, i => i.IsChecked).Text);
    }
}
