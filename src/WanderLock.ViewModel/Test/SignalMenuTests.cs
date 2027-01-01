namespace WanderLock.ViewModel.Test;

/// <summary>
/// The entries for when the devices count as away and as back (<see cref="SignalMenu"/>), through the whole menu.
/// </summary>
public sealed class SignalMenuTests : TrayMenuTestBase
{
    // ----- Signal levels -----

    [Fact]
    public void WithOneDevice_AnyOrAll_IsNotShown()
    {
        _settings.Change(s => s.AwayDeviceRule = AwayDeviceRule.AnyAway); // chosen earlier, with more devices
        MonitorViaMenu("Simulated Phone");

        Assert.Equal("Away Below: -80 dBm", Menu("Away Below").Text);
        Assert.Equal("Back Above: -60 dBm", Menu("Back Above").Text);
        Assert.DoesNotContain(Menu("Away Below").Children, i => i.Text is "Any Device" or "All Devices");
        Assert.DoesNotContain(Menu("Back Above").Children, i => i.Text is "Any Device" or "All Devices");
        Assert.Equal(AwayDeviceRule.AnyAway, _settings.Settings.AwayDeviceRule); // kept for a second device
    }

    [Fact]
    public void WithSeveralDevices_AwayBelow_SaysAndChoosesAnyOrAll() // LOCK-6
    {
        MonitorTwoDevices();
        Assert.Equal("Away Below: -80 dBm (all devices)", Menu("Away Below").Text);
        Assert.True(Submenu("Away Below", "All Devices").IsChecked);

        Submenu("Away Below", "Any Device").Invoke();

        Assert.Equal(AwayDeviceRule.AnyAway, _settings.Settings.AwayDeviceRule);
        Assert.Equal("Away Below: -80 dBm (any device)", Menu("Away Below").Text);
        Assert.True(Submenu("Away Below", "Any Device").IsChecked);
        Assert.False(Submenu("Away Below", "All Devices").IsChecked);

        Submenu("Away Below", "All Devices").Invoke(); // and back

        Assert.Equal(AwayDeviceRule.AllAway, _settings.Settings.AwayDeviceRule);
    }

    [Fact]
    public void WithSeveralDevices_BackAbove_SaysAndChoosesAnyOrAll()
    {
        MonitorTwoDevices();
        Assert.Equal("Back Above: -60 dBm (any device)", Menu("Back Above").Text);
        Assert.True(Submenu("Back Above", "Any Device").IsChecked);

        Submenu("Back Above", "All Devices").Invoke();

        Assert.Equal(BackDeviceRule.AllClose, _settings.Settings.BackDeviceRule);
        Assert.Equal("Back Above: -60 dBm (all devices)", Menu("Back Above").Text);
        Assert.True(Submenu("Back Above", "All Devices").IsChecked);
        Assert.False(Submenu("Back Above", "Any Device").IsChecked);

        Submenu("Back Above", "Any Device").Invoke(); // and back

        Assert.Equal(BackDeviceRule.AnyClose, _settings.Settings.BackDeviceRule);
    }

    private void MonitorTwoDevices()
    {
        MonitorViaMenu("Simulated Phone");
        MonitorViaMenu("Simulated Watch");
    }

    [Fact]
    public void Thresholds_RunFromCloserToFarther_LikeTheMac()
    {
        var levels = Enumerable.Range(0, 14).Select(i => $"{-30 - 5 * i} dBm");
        string[] expected = ["⬆Closer", .. levels, "⬇Farther"];

        Assert.Equal(expected, Texts("Away Below"));
        Assert.Equal(expected, Texts("Back Above"));
        Assert.False(Submenu("Back Above", "⬆Closer").IsEnabled); // labels only

        MonitorTwoDevices();

        Assert.Equal(["Any Device", "All Devices", "---", .. expected], Texts("Away Below"));
        Assert.Equal(["Any Device", "All Devices", "---", .. expected], Texts("Back Above"));

        IEnumerable<string> Texts(string menu) => Menu(menu).Children.Select(i => i.IsSeparator ? "---" : i.Text);
    }

    [Fact]
    public void BackAbove_IsCheckedAndChangeable_AndShownOnItsLine()
    {
        Assert.True(Submenu("Back Above", "-60 dBm").IsChecked);

        Submenu("Back Above", "-70 dBm").Invoke();

        Assert.Equal(-70, _settings.Settings.BackRssiThreshold);
        Assert.Equal("Back Above: -70 dBm", Menu("Back Above").Text);
        Assert.True(Submenu("Back Above", "-70 dBm").IsChecked);
        Assert.False(Submenu("Back Above", "-60 dBm").IsChecked);
    }

    [Fact]
    public void PickingALevel_DoesNotTurnLockingOrUnlockingOn()
    {
        _settings.Change(s => (s.LockWhenAway, s.UnlockWhenBack) = (false, false));

        Submenu("Away Below", "-75 dBm").Invoke();
        Submenu("Back Above", "-55 dBm").Invoke();

        Assert.False(_settings.Settings.LockWhenAway);
        Assert.False(_settings.Settings.UnlockWhenBack);
        Assert.True(Submenu("Away Below", "-75 dBm").IsChecked);
        Assert.True(Submenu("Back Above", "-55 dBm").IsChecked);
    }

    [Fact]
    public void Thresholds_ThatWouldCrossTheOtherOne_AreDisabled()
    {
        // Defaults: unlock -60, lock -80. Unlock may not be weaker than lock, and lock not stronger than unlock.
        Assert.False(Submenu("Back Above", "-85 dBm").IsEnabled);
        Assert.True(Submenu("Back Above", "-80 dBm").IsEnabled);
        Assert.False(Submenu("Away Below", "-55 dBm").IsEnabled);
        Assert.True(Submenu("Away Below", "-60 dBm").IsEnabled);
    }

    [Fact]
    public void LockThreshold_ChangeReachesTheMonitor()
    {
        Submenu("Away Below", "-65 dBm").Invoke();
        MonitorViaMenu("Simulated Watch"); // -67 dBm: now weaker than the lock threshold

        RunSeconds(18);

        Assert.Equal(-65, _settings.Settings.AwayRssiThreshold);
        Assert.Equal(TrayIconState.Away, _tray.Status.IconState);
    }

    // ----- Timing -----

    [Fact]
    public void AwayAfter_OffersDurations_AndShowsTheOneChosen()
    {
        Assert.True(Submenu("Away After", "15 seconds").IsChecked);
        Assert.Equal(["2 seconds", "5 seconds", "15 seconds", "30 seconds", "1 minute", "2 minutes", "5 minutes"],
            Menu("Away After").Children.Select(i => i.Text));

        Submenu("Away After", "30 seconds").Invoke();

        Assert.Equal(30000, _settings.Settings.AwayAfter);
        Assert.Equal("Away After: 30 seconds", Menu("Away After").Text);
        Assert.True(Submenu("Away After", "30 seconds").IsChecked);
    }

    [Theory]
    [InlineData(60000, "Away After: 1 minute")]
    [InlineData(120000, "Away After: 2 minutes")]
    [InlineData(90000, "Away After: 90 seconds")] // set by hand in the file: not rounded down to a minute
    public void AwayAfter_ShowsAnyDuration(int milliseconds, string text)
    {
        _settings.Change(s => s.AwayAfter = milliseconds);

        Assert.Equal(text, Menu("Away After").Text);
    }

    [Fact]
    public void NoSignalTimeout_DoNotLockAndDurations() // LOCK-4
    {
        Assert.Equal(["Do Not Lock", "30 seconds", "1 minute", "2 minutes", "5 minutes", "10 minutes"],
            Menu("No-Signal Timeout").Children.Select(i => i.Text));
        Assert.True(Submenu("No-Signal Timeout", "1 minute").IsChecked);

        Submenu("No-Signal Timeout", "Do Not Lock").Invoke();
        Assert.False(_settings.Settings.LockOnSignalLoss);
        Assert.Equal("No-Signal Timeout: Do Not Lock", Menu("No-Signal Timeout").Text);
        Assert.True(Submenu("No-Signal Timeout", "Do Not Lock").IsChecked);
        Assert.False(Submenu("No-Signal Timeout", "1 minute").IsChecked);

        Submenu("No-Signal Timeout", "2 minutes").Invoke();
        Assert.True(_settings.Settings.LockOnSignalLoss);
        Assert.Equal(120000, _settings.Settings.SignalTimeout);
        Assert.Equal("No-Signal Timeout: 2 minutes", Menu("No-Signal Timeout").Text);
    }

    [Fact]
    public void DoNotLock_ExplainsItsTradeoff()
    {
        Assert.Equal(
            "Missing advertisements only update device status. Sustained weak signals can still trigger distance-based locking.",
            Submenu("No-Signal Timeout", "Do Not Lock").ToolTip);
        Assert.Equal("", Submenu("No-Signal Timeout", "1 minute").ToolTip);
    }
}
