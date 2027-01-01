namespace WanderLock.ViewModel.Test;

/// <summary>
/// The tray menu as a whole, modelled on the macOS menu bar menu (AppDelegate.constructMenu): its order, and what goes for
/// several of its parts. Each part has tests of its own, such as <see cref="WhenAwayMenuTests"/>.
/// </summary>
public sealed class TrayMenuViewModelTests : TrayMenuTestBase
{
    [Fact]
    public void Menu_IsGroupedByWhatItDecides()
    {
        var texts = _tray.BuildMenu().Select(i => i.IsSeparator ? "---" : i.Text).ToList();

        Assert.Equal(
        [
            "Device not selected",
            "Dry run: locking is simulated",
            "---",
            "Devices",
            "---",
            "Away Below: -80 dBm",
            "Back Above: -60 dBm",
            "Away After: 15 seconds",
            "No-Signal Timeout: 1 minute",
            "---",
            "When Away",
            "When Back",
            "---",
            "Setup",
            "About WanderLock",
            "Quit WanderLock",
        ], texts);
        Assert.False(_tray.BuildMenu()[0].IsEnabled); // the status line is information only
    }

    [Fact]
    public void HostActions_AreForwarded()
    {
        _unlockSupport.SetupGet(u => u.IsInstalled).Returns(true);
        Submenu("Setup", "Set Password…").Invoke();
        Submenu("Setup", "Edit Event Actions…").Invoke();
        Menu("About WanderLock").Invoke();
        Menu("Quit WanderLock").Invoke();

        Assert.Equal(
            [nameof(ITrayHost.ShowSetPassword), nameof(ITrayHost.EditEventActions), nameof(ITrayHost.ShowAbout), nameof(ITrayHost.Quit)],
            _host.Invocations.Select(i => i.Method.Name));
    }

    [Fact]
    public void SaveFailure_IsShownInTheMenu()
    {
        _store.WriteError = new IOException("The disk is full.");

        Submenu("Away After", "30 seconds").Invoke();

        Assert.Equal(30000, _settings.Settings.AwayAfter); // still applied for this session
        Assert.Contains(_tray.BuildMenu(), i => i.Text.StartsWith("Could not save settings") && !i.IsEnabled);
    }

    [Fact]
    public void SaveFailure_GoesAway_OnceASettingIsSaved()
    {
        _store.WriteError = new IOException("The disk is full.");
        Submenu("Away After", "30 seconds").Invoke();
        Assert.True(ShowsASaveError());

        _store.WriteError = null;
        Submenu("Away After", "15 seconds").Invoke();

        Assert.False(ShowsASaveError());
    }

    [Fact]
    public void SettingsFromANewerVersion_AreSaidToNeedIt() // SET-7
    {
        const string line = "Your settings need a newer version of WanderLock";
        Assert.DoesNotContain(_tray.BuildMenu(), i => i.Text == line);

        _settings.Settings.MarkAsFromNewerVersion();

        Assert.False(Assert.Single(_tray.BuildMenu(), i => i.Text == line).IsEnabled);
    }

    [Fact]
    public void Menu_UsesTheLanguageItIsGiven()
    {
        var german = new ResourceStrings(System.Globalization.CultureInfo.GetCultureInfo("de-DE"));
        var tray = new TrayMenuViewModel(_ble, _devices, new NearbyIdentifier(_ble), _settings, _monitor, _automation, _launch, _host.Object, german, _updates, _updateCheck, _supportUpdate, _unlockSupport.Object, _passwords.Object);

        var texts = tray.BuildMenu().Select(i => i.Text).ToList();

        Assert.Contains(german[Text.WhenAway], texts);
        Assert.NotEqual(TestStrings.English[Text.WhenAway], german[Text.WhenAway]);
    }

    [Fact]
    public void Constructor_RejectsNullArguments()
    {
        Assert.Throws<ArgumentNullException>(() =>
            new TrayMenuViewModel(null!, _devices, new NearbyIdentifier(_ble), _settings, _monitor, _automation, _launch, _host.Object, TestStrings.English, _updates, _updateCheck, _supportUpdate, _unlockSupport.Object, _passwords.Object));
        Assert.Throws<ArgumentNullException>(() =>
            new TrayMenuViewModel(_ble, _devices, new NearbyIdentifier(_ble), _settings, _monitor, _automation, _launch, null!, TestStrings.English, _updates, _updateCheck, _supportUpdate, _unlockSupport.Object, _passwords.Object));
        Assert.Throws<ArgumentNullException>(() =>
            new TrayMenuViewModel(_ble, _devices, new NearbyIdentifier(_ble), _settings, _monitor, _automation, _launch, _host.Object, null!, _updates, _updateCheck, _supportUpdate, _unlockSupport.Object, _passwords.Object));
        Assert.Throws<ArgumentNullException>(() =>
            new TrayMenuViewModel(_ble, _devices, new NearbyIdentifier(_ble), _settings, _monitor, _automation, _launch, _host.Object, TestStrings.English, null!, _updateCheck, _supportUpdate, _unlockSupport.Object, _passwords.Object));
        Assert.Throws<ArgumentNullException>(() =>
            new TrayMenuViewModel(_ble, _devices, new NearbyIdentifier(_ble), _settings, _monitor, _automation, _launch, _host.Object, TestStrings.English, _updates, null!, _supportUpdate, _unlockSupport.Object, _passwords.Object));
        Assert.Throws<ArgumentNullException>(() =>
            new TrayMenuViewModel(_ble, _devices, new NearbyIdentifier(_ble), _settings, _monitor, _automation, _launch, _host.Object, TestStrings.English, _updates, _updateCheck, _supportUpdate, null!, _passwords.Object));
        Assert.Throws<ArgumentNullException>(() =>
            new TrayMenuViewModel(_ble, _devices, new NearbyIdentifier(_ble), _settings, _monitor, _automation, _launch, _host.Object, TestStrings.English, _updates, _updateCheck, null!, _unlockSupport.Object, _passwords.Object));
        Assert.Throws<ArgumentNullException>(() =>
            new TrayMenuViewModel(_ble, _devices, new NearbyIdentifier(_ble), _settings, _monitor, _automation, _launch, _host.Object, TestStrings.English, _updates, _updateCheck, _supportUpdate, _unlockSupport.Object, null!));
    }

    // ----- Keys for live updates -----

    [Fact]
    public void Keys_AreUniqueAtEveryLevel()
    {
        MonitorViaMenu("Simulated Tag");
        _devices.SetMonitoring(Guid.NewGuid(), true, out _); // also listed as "not detected"
        RunSeconds(18); // adds the last-lock line

        AssertUniqueKeys(_tray.BuildMenu());

        static void AssertUniqueKeys(IReadOnlyList<TrayMenuItem> items)
        {
            Assert.Equal(items.Count, items.Select(i => i.Key).Distinct().Count());
            foreach (var item in items)
                AssertUniqueKeys(item.Children);
        }
    }

    [Fact]
    public void StatusKey_StaysTheSameWhenItsTextChanges()
    {
        var before = _tray.BuildMenu()[0];
        MonitorViaMenu("Simulated Phone");
        var after = _tray.BuildMenu()[0];

        Assert.NotEqual(before.Text, after.Text);
        Assert.Equal("status", before.Key);
        Assert.Equal("status", after.Key);
    }

    [Fact]
    public void FixedItems_AreKeyedByText()
    {
        Assert.Equal("When Away", Menu("When Away").Key);
        Assert.Equal("-70 dBm", Submenu("Back Above", "-70 dBm").Key);
    }

    [Fact]
    public void LinesThatShowAValue_KeepTheirKey_WhenItChanges()
    {
        // So an open menu updates the line in place, with its submenu, instead of replacing it.
        var before = _tray.BuildMenu().Select(i => i.Key).ToList();
        var minimum = Submenu("Devices", "Minimum RSSI").Key;
        var unlock = Submenu("When Back", "Unlock the PC (needs setup)").Key;

        Submenu("Away Below", "-85 dBm").Invoke();
        Submenu("Back Above", "-65 dBm").Invoke();
        Submenu("Away After", "30 seconds").Invoke();
        Submenu("No-Signal Timeout", "Do Not Lock").Invoke();
        Find(Submenu("Devices", "Minimum RSSI").Children, "-90 dBm").Invoke();
        MonitorViaMenu("Simulated Phone");
        MonitorViaMenu("Simulated Watch"); // adds "(all devices)"
        SetUpUnlocking();
        Submenu("When Back", "Wake the Display").Invoke(); // off: adds the hint

        Assert.Equal(before, _tray.BuildMenu().Select(i => i.Key));
        Assert.Equal(minimum, Submenu("Devices", "Minimum RSSI").Key);
        Assert.Equal(unlock, Submenu("When Back", "Unlock the PC (once the display is on)").Key);
    }

    // ----- Checkboxes, under When Away and When Back -----

    public static TheoryData<string, string, bool, Func<Settings, bool>> Checkboxes => new()
    {
        { "When Away", "Lock the PC", true, s => s.LockWhenAway },
        { "When Away", "Turn Off the Display", false, s => s.TurnOffDisplayWhenAway },
        { "When Away", "Pause Media While Locked", false, s => s.PauseMediaWhileLocked },
        { "When Away", "Show a Notification", true, s => s.NotifyOnLock },
        { "When Back", "Wake the Display", true, s => s.WakeDisplayWhenBack },
        { "When Back", "Unlock with Devices Recognized by Name", false, s => s.UnlockWithDevicesFollowedByName },
    };

    [Theory]
    [MemberData(nameof(Checkboxes), DisableDiscoveryEnumeration = true)]
    public void Checkboxes_Toggle_AndKeepTheMenuOpen(string menu, string text, bool isOnByDefault, Func<Settings, bool> read)
    {
        SetUpUnlocking();
        Assert.True(Submenu(menu, text).IsEnabled);
        Assert.Equal(isOnByDefault, Submenu(menu, text).IsChecked);
        Assert.True(Submenu(menu, text).StaysOpen); // so several can be ticked in one go

        Submenu(menu, text).Invoke();

        Assert.Equal(!isOnByDefault, read(_settings.Settings));
        Assert.Equal(!isOnByDefault, Submenu(menu, text).IsChecked);

        Submenu(menu, text).Invoke(); // and back

        Assert.Equal(isOnByDefault, read(_settings.Settings));
    }

    [Fact]
    public void OnlyThoseCheckboxes_AndIdentifying_KeepTheMenuOpen()
    {
        var staying = AllItems(_tray.BuildMenu()).Where(i => i.StaysOpen).Select(i => i.Text);

        Assert.Equal(Checkboxes.Select(row => row.Data.Item2).Append("Unlock the PC (needs setup)").Append("Identify Nearby Devices").Order(), staying.Order());

        static IEnumerable<TrayMenuItem> AllItems(IEnumerable<TrayMenuItem> items) =>
            items.SelectMany(i => AllItems(i.Children).Prepend(i));
    }
}
