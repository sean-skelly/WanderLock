namespace WanderLock.ViewModel.Test;

/// <summary>
/// The Setup submenu (<see cref="SetupMenu"/>), through the whole menu.
/// </summary>
public sealed class SetupMenuTests : TrayMenuTestBase
{
    [Fact]
    public void Setup_HoldsWhatIsDoneOnce()
    {
        var texts = Menu("Setup").Children.Select(i => i.IsSeparator ? "---" : i.Text);

        Assert.Equal(["Start with Windows", "Edit Event Actions…", "---", "Install Unlock Support…", "---", "Log Detail: Normal"], texts);
    }

    [Fact]
    public void StartWithWindows_Toggles()
    {
        Assert.False(Submenu("Setup", "Start with Windows").IsChecked);

        Submenu("Setup", "Start with Windows").Invoke();

        Assert.True(_launch.IsEnabled);
        Assert.True(Submenu("Setup", "Start with Windows").IsChecked);
    }

    [Fact]
    public void StartWithWindows_Failure_IsShownInTheMenu_UntilItWorks()
    {
        _launch.Failure = new UnauthorizedAccessException("Access to the registry key is denied.");

        Submenu("Setup", "Start with Windows").Invoke();

        Assert.False(_launch.IsEnabled);
        Assert.Contains(_tray.BuildMenu(), i => i.Key == "save-error" && i.Text.Contains("Access to the registry key is denied."));

        _launch.Failure = null;
        Submenu("Setup", "Start with Windows").Invoke();

        Assert.True(_launch.IsEnabled);
        Assert.False(ShowsASaveError());
    }

    // ----- Unlock support -----

    [Theory]
    [InlineData(false, false, new[] { "Install Unlock Support…" })] // installing asks for the password itself
    [InlineData(true, false, new[] { "Remove Unlock Support…", "Set Password…" })]
    [InlineData(true, true, new[] { "Remove Unlock Support…", "Set Password…" })]
    // A password left behind, for example by a test install that a restart ended, can still be removed.
    [InlineData(false, true, new[] { "Install Unlock Support…", "Remove Unlock Support…" })]
    public void Setup_OffersWhatTheUnlockSetupNeeds(bool isInstalled, bool hasPassword, string[] expected)
    {
        _unlockSupport.SetupGet(u => u.IsInstalled).Returns(isInstalled);
        _passwords.SetupGet(p => p.HasPassword).Returns(hasPassword);

        var entries = Menu("Setup").Children.SkipWhile(i => i.Key != "separator-unlock").Skip(1).TakeWhile(i => !i.IsSeparator).ToList();

        Assert.Equal(expected, entries.Select(i => i.Text));
        Assert.All(entries, i => Assert.True(i.IsEnabled));
    }

    [Fact]
    public void UnlockSupport_NotInstalled_OffersToInstall()
    {
        var item = Menu("Setup").Children.Single(i => i.Text == "Install Unlock Support…");

        item.Invoke();

        _host.Verify(h => h.InstallUnlockSupport(), Times.Once);
        Assert.DoesNotContain(Menu("Setup").Children, i => i.Text == "Remove Unlock Support…");
    }

    [Fact]
    public void UnlockSupport_Installed_OffersToRemove()
    {
        _unlockSupport.SetupGet(u => u.IsInstalled).Returns(true);

        Menu("Setup").Children.Single(i => i.Text == "Remove Unlock Support…").Invoke();

        _host.Verify(h => h.RemoveUnlockSupport(), Times.Once);
        Assert.DoesNotContain(Menu("Setup").Children, i => i.Text == "Install Unlock Support…");
        Assert.DoesNotContain(Menu("Setup").Children, i => i.Text == "Update Unlock Support…");
    }

    [Fact]
    public void UnlockSupport_FromAnOlderApp_OffersToUpdateIt_AndStillToRemoveIt()
    {
        // A new exe carries a new plug-in; the one installed by the old exe stays until it is installed again.
        _unlockSupport.SetupGet(u => u.IsInstalled).Returns(true);
        _unlockSupport.SetupGet(u => u.HasUpdate).Returns(true);
        var texts = Menu("Setup").Children.Select(i => i.Text).ToList();

        Menu("Setup").Children.Single(i => i.Text == "Update Unlock Support…").Invoke();

        _host.Verify(h => h.InstallUnlockSupport(), Times.Once);
        Assert.Equal(texts.IndexOf("Update Unlock Support…") + 1, texts.IndexOf("Remove Unlock Support…"));
    }

    // ----- The log, and what happened last -----

    [Theory]
    [InlineData("Off", LogDetail.Off)]
    [InlineData("Normal", LogDetail.Normal)]
    [InlineData("Detailed", LogDetail.Detailed)]
    public void LogDetail_IsChosenFromAll_AndShownOnTheLine(string text, LogDetail detail)
    {
        TrayMenuItem line() => Menu("Setup").Children.Single(i => i.Key == "log-detail");
        Assert.Equal(["Off", "Normal", "Detailed"], line().Children.Select(i => i.Text));

        line().Children.Single(i => i.Text == text).Invoke();

        Assert.Equal(detail, _settings.Settings.LogDetail);
        Assert.Equal("Log Detail: " + text, line().Text);
        Assert.Equal(text, Assert.Single(line().Children, i => i.IsChecked).Text);
    }

    [Fact]
    public void LastLock_IsShownAfterTheDryRunLock_WithTimeAndReason() // LOCK-27, LOCK-28
    {
        MonitorViaMenu("Simulated Tag");
        RunSeconds(18);

        var line = Assert.Single(Menu("Setup").Children, i => i.Key == "last-lock");
        Assert.Equal($"Last lock (dry run): {_wallClock:t}, away (Simulated Tag, -81 dBm)", line.Text);
        Assert.False(line.IsEnabled);
        // The lock is the latest action too: not repeated on a line of its own.
        Assert.DoesNotContain(Menu("Setup").Children, i => i.Key == "last-action");
        Assert.DoesNotContain(_tray.BuildMenu(), i => i.Key is "last-lock" or "last-action"); // the top is for what is true now
    }

    [Fact]
    public void WhatHappenedLast_IsShownBelowLogDetail() // LOCK-27
    {
        MonitorViaMenu("Simulated Tag");
        RunSeconds(18);

        _automation.UnlockRequested(new UnlockRequest(SimulatedTag, -55, IsSimulated: true));
        Assert.Equal(["separator-log", "log-detail", "last-lock", "last-unlock"], LogEntries().Select(i => i.Key));
        Assert.Equal($"Last unlock (dry run): {_wallClock:t} (Simulated Tag, -55 dBm)", LogEntries()[3].Text);

        _automation.UserReturned(new PresenceUpdate(true, false, SimulatedTag, -55),
            new AwayAction(AwayReason.Away, AwayOutcome.SessionLocked, SimulatedTag, -81, IsSimulated: true), wokeDisplay: false);
        Assert.Equal(["separator-log", "log-detail", "last-lock", "last-unlock", "last-action"], LogEntries().Select(i => i.Key));
        Assert.Equal("Returned: Simulated Tag", LogEntries()[4].Text);
        Assert.All(LogEntries().Skip(2), i => Assert.False(i.IsEnabled));

        List<TrayMenuItem> LogEntries() => [.. Menu("Setup").Children.SkipWhile(i => i.Key != "separator-log")];
    }

    [Fact]
    public void NothingHappenedYet_NoLines()
    {
        Assert.DoesNotContain(Menu("Setup").Children, i => i.Key.StartsWith("last-"));
    }

    // ----- Updates (macOS Updates submenu) -----

    [Fact]
    public void Updates_AreUnderSetup_WhenChecksAreEnabled()
    {
        UseUpdates();

        Assert.Equal("Updates", Menu("Setup").Children[^1].Text);
        Assert.Equal(["Automatically Check for Updates", "Check for Updates…"], Updates().Children.Select(i => i.Text));
        Assert.False(Find(Updates().Children, "Automatically Check for Updates").IsChecked); // UPD-1
    }

    private TrayMenuItem Updates() => Menu("Setup").Children.Single(i => i.Key == "updates");

    [Fact]
    public void Updates_HiddenWhileChecksAreSwitchedOff()
    {
        UseUpdates(enabled: false);

        Assert.DoesNotContain(Menu("Setup").Children, i => i.Text.StartsWith("Updates"));
    }

    [Fact]
    public void AutomaticallyCheckForUpdates_Toggles()
    {
        UseUpdates();

        Find(Updates().Children, "Automatically Check for Updates").Invoke();

        Assert.True(_settings.Settings.CheckForUpdatesAutomatically);
        Assert.True(Find(Updates().Children, "Automatically Check for Updates").IsChecked);

        Find(Updates().Children, "Automatically Check for Updates").Invoke();

        Assert.False(_settings.Settings.CheckForUpdatesAutomatically);
    }

    [Fact]
    public void CheckForUpdates_ShowsTheResultAndMarksTheMenu()
    {
        UseUpdates();
        _settings.Change(s => s.CheckForUpdatesAutomatically = true); // the mark belongs to them
        UpdateCheckResult? shown = null;
        _host.Setup(h => h.ShowUpdateResult(It.IsAny<UpdateCheckResult>())).Callback<UpdateCheckResult>(r => shown = r);

        Find(Updates().Children, "Check for Updates…").Invoke();

        Assert.Equal(UpdateCheckStatus.Available, shown?.Status);
        Assert.Equal("v1.3.0", shown?.Version);
        Assert.Equal("Updates (Available)", Updates().Text);
    }

    [Fact]
    public void AnImportantUpdate_IsCalledThat_InTheResultAndTheMenu() // UPD-12
    {
        UseUpdates(notes: "**Important if you have a version before 1.3.0.**");
        _settings.Change(s => s.CheckForUpdatesAutomatically = true);
        UpdateCheckResult? shown = null;
        _host.Setup(h => h.ShowUpdateResult(It.IsAny<UpdateCheckResult>())).Callback<UpdateCheckResult>(r => shown = r);

        Find(Updates().Children, "Check for Updates…").Invoke();

        Assert.True(shown?.IsImportant);
        Assert.Equal("Updates (Important)", Updates().Text);
    }

    [Fact]
    public void CheckForUpdates_WorksWhileAutomaticChecksAreOff() // UPD-3
    {
        UseUpdates();

        Find(Updates().Children, "Check for Updates…").Invoke();

        _host.Verify(h => h.ShowUpdateResult(It.Is<UpdateCheckResult>(r => r.Status == UpdateCheckStatus.Available)), Times.Once());
        Assert.Equal("Updates", Updates().Text);
    }

    [Fact]
    public void CheckForUpdates_ShowsTheResult_EvenIfItCantBeSaved()
    {
        UseUpdates();
        _store.WriteError = new IOException("The disk is full.");
        UpdateCheckResult? shown = null;
        _host.Setup(h => h.ShowUpdateResult(It.IsAny<UpdateCheckResult>())).Callback<UpdateCheckResult>(r => shown = r);

        Find(Updates().Children, "Check for Updates…").Invoke();

        Assert.Equal(UpdateCheckStatus.Available, shown?.Status);
        Assert.Equal("v1.3.0", shown?.Version);
    }

    [Fact]
    public void CheckForUpdates_FromTheMenu_RunsTheCheck()
    {
        UseUpdates(release: "v1.2.0");

        Find(Updates().Children, "Check for Updates…").Invoke();

        _host.Verify(h => h.ShowUpdateResult(It.Is<UpdateCheckResult>(r => r.Status == UpdateCheckStatus.UpToDate)), Times.Once());
        Assert.Equal("Updates", Updates().Text);
    }
}
