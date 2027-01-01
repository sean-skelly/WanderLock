namespace WanderLock.ViewModel.Test;

/// <summary>
/// The When Back submenu (<see cref="WhenBackMenu"/>), through the whole menu. Its other checkboxes are tested together with
/// those under When Away, in <see cref="TrayMenuViewModelTests"/>.
/// </summary>
public sealed class WhenBackMenuTests : TrayMenuTestBase
{
    [Fact]
    public void WhenBack_ListsWhatToDo_ThenWhichLocksAndDevicesCount()
    {
        var texts = Menu("When Back").Children.Select(i => i.IsSeparator ? "---" : i.Text);

        Assert.Equal(
        [
            "Wake the Display", "Unlock the PC (needs setup)",
            "---",
            "If Locked Another Way", "Unlock with Devices Recognized by Name",
        ], texts);
    }

    [Fact]
    public void UnlockThePC_Toggles_AndKeepsTheMenuOpen() // apart from the other checkboxes, as its text depends on its state
    {
        SetUpUnlocking();
        TrayMenuItem Unlock() => Assert.Single(Menu("When Back").Children, i => i.Key == "unlock-pc");
        Assert.True(Unlock().IsChecked && Unlock().IsEnabled && Unlock().StaysOpen);

        Unlock().Invoke();
        Assert.False(_settings.Settings.UnlockWhenBack || Unlock().IsChecked);

        Unlock().Invoke();
        Assert.True(_settings.Settings.UnlockWhenBack && Unlock().IsChecked);
    }

    [Theory]
    [InlineData(false, false, "Unlock the PC (needs setup)")]
    [InlineData(true, false, "Unlock the PC (needs setup)")]
    [InlineData(false, true, "Unlock the PC (needs setup)")]
    [InlineData(true, true, "Unlock the PC")]
    public void UnlockThePC_SaysWhenItNeedsSetup(bool isInstalled, bool hasPassword, string text)
    {
        _settings.Change(s => s.WakeDisplayWhenBack = true);
        _unlockSupport.SetupGet(u => u.IsInstalled).Returns(isInstalled);
        _passwords.SetupGet(p => p.HasPassword).Returns(hasPassword);

        Assert.Single(Menu("When Back").Children, i => i.Text == text);
    }

    [Fact]
    public void UnlockThePC_NeedsAnUpdate_WithSettingsFromANewerVersion() // SET-7
    {
        SetUpUnlocking();
        _settings.Settings.MarkAsFromNewerVersion();

        var unlock = Assert.Single(Menu("When Back").Children, i => i.Key == "unlock-pc");

        Assert.Equal("Unlock the PC (needs update)", unlock.Text);
        Assert.False(unlock.IsEnabled);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, true)]
    public void UnlockThePC_IsGrey_UntilItIsSetUp_AndKeepsItsTick(bool isInstalled, bool hasPassword, bool isEnabled)
    {
        _unlockSupport.SetupGet(u => u.IsInstalled).Returns(isInstalled);
        _passwords.SetupGet(p => p.HasPassword).Returns(hasPassword);

        var unlock = Assert.Single(Menu("When Back").Children, i => i.Key == "unlock-pc");

        Assert.Equal(isEnabled, unlock.IsEnabled);
        Assert.True(unlock.IsChecked);
        Assert.True(Submenu("When Back", "Wake the Display").IsEnabled); // works without it
        Assert.True(Menu("Back Above").IsEnabled); // also decides when the app may lock again
    }

    [Theory]
    [InlineData(false, true, false, false)] // ticked, but it can't unlock
    [InlineData(false, true, true, true)] // they also decide whether the display is woken
    [InlineData(true, false, false, false)]
    [InlineData(true, false, true, true)]
    [InlineData(true, true, false, true)]
    public void WhichLocksAndDevices_IsGrey_WhileTheAppNeitherWakesNorUnlocks(bool isSetUp, bool unlocks, bool wakes, bool isEnabled)
    {
        if (isSetUp)
            SetUpUnlocking();
        _settings.Change(s => (s.UnlockWhenBack, s.WakeDisplayWhenBack) = (unlocks, wakes));

        Assert.Equal(isEnabled, Submenu("When Back", "If Locked Another Way").IsEnabled);
        Assert.Equal(isEnabled, Submenu("When Back", "Unlock with Devices Recognized by Name").IsEnabled);
    }

    [Theory]
    [InlineData(true, false, "Unlock the PC (once the display is on)")]
    [InlineData(true, true, "Unlock the PC")] // the app turns it on itself
    [InlineData(false, false, "Unlock the PC")]
    [InlineData(false, true, "Unlock the PC")]
    public void UnlockThePC_SaysThatItWaitsForTheDisplay_UnlessTheAppWakesIt(bool unlocks, bool wakes, string text)
    {
        SetUpUnlocking();
        _settings.Change(s => (s.UnlockWhenBack, s.WakeDisplayWhenBack) = (unlocks, wakes));

        Assert.Single(Menu("When Back").Children, i => i.Text == text);
    }

    [Fact]
    public void LocksMadeAnotherWay_DefaultToAwayAndBack_AndCanBeChanged()
    {
        Assert.Equal(["Unlock After I Leave and Come Back"], Ticked());

        foreach (var (text, choice) in new[]
                 {
                     ("Unlock When the Screen Wakes", OtherLockUnlock.ScreenWake),
                     ("Don't Unlock", OtherLockUnlock.Never),
                     ("Unlock After I Leave and Come Back", OtherLockUnlock.AwayAndBack),
                 })
        {
            Find(Choices(), text).Invoke();

            Assert.Equal(choice, _settings.Settings.OtherLockUnlock);
            Assert.Equal([text], Ticked());
        }

        IReadOnlyList<TrayMenuItem> Choices() => Submenu("When Back", "If Locked Another Way").Children;
        IEnumerable<string> Ticked() => Choices().Where(i => i.IsChecked).Select(i => i.Text);
    }

    [Fact]
    public void DevicesRecognisedByName_OnlyLockUntilAllowed_AndTheTooltipSaysWhy()
    {
        // DECISIONS.md 16
        var item = Submenu("When Back", "Unlock with Devices Recognized by Name");

        Assert.False(item.IsChecked);
        Assert.Equal(
            "Anyone can give a device the same name. When this is off, a device recognized by its name only locks the PC.",
            item.ToolTip);
    }

    // ----- The plug-in and the app, from different versions -----

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // updating asks for a missing password
    public void APlugInThatDoesNotWorkWithThisApp_NeedsAnUpdate_WhichSetupOffers(bool hasPassword)
    {
        _unlockSupport.SetupGet(u => u.IsInstalled).Returns(true);
        _unlockSupport.SetupGet(u => u.RequiresUpdate).Returns(true); // not HasUpdate: the carried one may be older
        _passwords.SetupGet(p => p.HasPassword).Returns(hasPassword);

        var unlock = Assert.Single(Menu("When Back").Children, i => i.Key == "unlock-pc");
        Assert.Equal("Unlock the PC (needs update)", unlock.Text);
        Assert.False(unlock.IsEnabled);
        Assert.Single(Menu("Setup").Children, i => i.Text == "Update Unlock Support…");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // then nothing under When Back works without unlocking
    public void WhileAnUpdateIsRequired_UnlockingIsAsGreyAsWithoutThePlugIn(bool wakesTheDisplay)
    {
        _settings.Change(s => s.WakeDisplayWhenBack = wakesTheDisplay);
        _passwords.SetupGet(p => p.HasPassword).Returns(true);
        var notInstalled = WhenBack();

        _unlockSupport.SetupGet(u => u.IsInstalled).Returns(true);
        _unlockSupport.SetupGet(u => u.RequiresUpdate).Returns(true);

        Assert.Equal(notInstalled, WhenBack());
        Assert.DoesNotContain(Menu("Setup").Children, i => i.Text == "Set Password…"); // the update comes first

        List<(string Key, bool IsEnabled, bool IsChecked)> WhenBack() =>
            [.. Menu("When Back").Children.Select(i => (i.Key, i.IsEnabled, i.IsChecked))];
    }

    [Fact]
    public void ANewerPlugInThatIsNotNeeded_OnlyShowsInSetup()
    {
        SetUpUnlocking();
        _unlockSupport.SetupGet(u => u.HasUpdate).Returns(true);

        var unlock = Assert.Single(Menu("When Back").Children, i => i.Key == "unlock-pc");
        Assert.Equal("Unlock the PC", unlock.Text);
        Assert.True(unlock.IsEnabled);
    }
}
