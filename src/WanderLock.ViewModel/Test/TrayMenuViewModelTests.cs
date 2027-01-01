namespace WanderLock.ViewModel.Test;

/// <summary>
/// The tray menu, modelled on the macOS menu bar menu (AppDelegate.constructMenu).
/// </summary>
public sealed class TrayMenuViewModelTests : IDisposable
{
    private readonly InMemorySettingsStore _store = new();
    private TimeSpan _now = TimeSpan.FromSeconds(1000);
    private readonly DateTime _wallClock = new(2026, 12, 12, 14, 32, 0);
    private readonly FakeLaunchAtLogin _launch = new();
    private readonly Mock<ITrayHost> _host = new();
    private readonly Mock<IUnlockSupport> _unlockSupport = new();
    private readonly Mock<IPasswordStore> _passwords = new();
    private BleService _ble = null!;
    private SettingsService _settings = null!;
    private DeviceViewModel _devices = null!;
    private ProximityMonitor _monitor = null!;
    private ProximityAutomationEngine _engine = null!;
    private AutomationViewModel _automation = null!;
    private TrayMenuViewModel _tray = null!;
    private SettingsBinding? _binding;
    private readonly Mock<IReleaseSource> _releases = new();
    private UpdateChecker _updates = null!;
    private RequestedUpdateCheck _updateCheck = null!;
    private UnlockSupportUpdate _supportUpdate = null!;

    public TrayMenuViewModelTests() => Create(new BleService(new SimulatedAdvertisementSource(), NoLog.Instance));

    private void Create(BleService ble)
    {
        _ble = ble;
        _ble.StartWatching(); // as in the app: the host starts scanning at launch
        _settings = new SettingsService(_store, NoLog.Instance);
        // The simulated tag (-81 dBm) is weaker than the macOS default minimum of -70 dBm; most tests need it listed.
        _settings.Settings.MinimumRssi = null;
        _devices = new DeviceViewModel(_ble, TestStrings.English, _settings, Mock.Of<IToastNotifier>(), NoLog.Instance);
        _monitor = new ProximityMonitor(() => _now, _settings.Settings);
        var workstation = new DryRunWorkstation();
        _automation = new AutomationViewModel(workstation, _ble, TestStrings.English, () => _wallClock);
        _engine = new ProximityAutomationEngine(_monitor, Mock.Of<IIdleTimeSource>(i => i.GetIdleTime() == TimeSpan.FromHours(1)), workstation,
            _settings.Settings, _automation);
        _binding?.Dispose();
        _binding = new SettingsBinding(_settings, _ble, _engine); // as in the app: changes reach the engine
        UseUpdates(enabled: false); // most tests don't need them
    }

    private void CreateTray() =>
        _tray = new TrayMenuViewModel(_ble, _devices, new NearbyIdentifier(_ble), _settings, _monitor, _automation, _launch, _host.Object, TestStrings.English, _updates, _updateCheck, _supportUpdate, _unlockSupport.Object, _passwords.Object);

    /// <summary>Rebuild the menu with update checks on (they are off in the default fixture).</summary>
    private void UseUpdates(bool enabled = true, string release = "v1.3.0", string notes = "")
    {
        _releases.Setup(r => r.GetLatestReleaseJsonAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            $$"""{"tag_name":"{{release}}","html_url":"https://github.com/owner/repo/r","body":"{{notes}}"}""");
        _updates = new UpdateChecker(_releases.Object, _settings, "1.2.0", [".exe", ".msi"], () => DateTimeOffset.Now, Mock.Of<IToastNotifier>(), TestStrings.English, NoLog.Instance, enabled);
        _updateCheck = new RequestedUpdateCheck(_updates, _host.Object);
        _supportUpdate = new UnlockSupportUpdate(_unlockSupport.Object, _settings, _host.Object, Mock.Of<IToastNotifier>(), TestStrings.English);
        CreateTray();
    }

    public void Dispose()
    {
        _binding?.Dispose();
    }

    private sealed class FakeLaunchAtLogin : ILaunchAtLogin
    {
        public bool IsEnabled { get; private set; }

        /// <summary>Thrown by <see cref="SetEnabled"/> while set (for example, the Run key can't be written).</summary>
        public Exception? Failure { get; set; }

        public void SetEnabled(bool enabled)
        {
            if (Failure is not null)
                throw Failure;
            IsEnabled = enabled;
        }
    }

    private static readonly Guid SimulatedPhone = BleService.CreateDeviceGuid("00:11:22:33:44:55");
    private static readonly Guid SimulatedWatch = BleService.CreateDeviceGuid("AA:BB:CC:DD:EE:FF");
    private static readonly Guid SimulatedTag = BleService.CreateDeviceGuid("12:34:56:78:9A:BC");

    /// <summary>The entry with this text, or with this name before a colon ("Away Below" finds "Away Below: -80 dBm").</summary>
    private static TrayMenuItem Find(IEnumerable<TrayMenuItem> items, string text) =>
        items.Single(i => i.Text == text || i.Text.StartsWith(text + ":"));

    private TrayMenuItem Menu(string text) => Find(_tray.BuildMenu(), text);

    private TrayMenuItem Submenu(string menu, string item) => Find(Menu(menu).Children, item);

    /// <summary>The Devices submenu below the pairing hint: the device list, or what is shown instead.</summary>
    private List<TrayMenuItem> DeviceItems() =>
        [.. Menu("Devices").Children.SkipWhile(i => i.Key != "separator-pair").Skip(1).TakeWhile(i => i.Key != "separator-minimum")];

    /// <summary>Monitor devices the way the app does: through the Devices submenu.</summary>
    private void MonitorViaMenu(string deviceText) =>
        DeviceItems().Single(i => i.Text.StartsWith(deviceText)).Invoke();

    /// <summary>Unlock support is installed and a password is stored.</summary>
    private void SetUpUnlocking()
    {
        _unlockSupport.SetupGet(u => u.IsInstalled).Returns(true);
        _passwords.SetupGet(p => p.HasPassword).Returns(true);
    }

    /// <summary>Feed the monitor the way the host does: one simulated sample and one tick per second.</summary>
    private void RunSeconds(int seconds)
    {
        _monitor.SetMonitoredDevices(_ble.GetMonitoredUuids());
        _ble.StartWatching();
        using (_ble.Listen(Forward, () => { }))
        {
            for (var i = 0; i < seconds; i++)
            {
                _now += TimeSpan.FromSeconds(1);
                _ble.Tick();
                _engine.Tick();
            }
        }
        _automation.Refresh();
    }

    private void Forward(RssiSample sample) => _monitor.OnSample(sample.Device, sample.Rssi);

    // ----- Top level -----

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
    public void Setup_HoldsWhatIsDoneOnce()
    {
        var texts = Menu("Setup").Children.Select(i => i.IsSeparator ? "---" : i.Text);

        Assert.Equal(["Start with Windows", "Edit Event Actions…", "---", "Install Unlock Support…", "---", "Log Detail: Normal"], texts);
    }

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
    public void DeviceEntries_AreListEntriesKeyedByDevice()
    {
        var unknown = Guid.NewGuid();
        _devices.SetMonitoring(unknown, true, out _);

        var devices = DeviceItems();

        Assert.All(devices, d => Assert.True(d.IsListEntry));
        Assert.Equal($"device:{unknown}", devices[0].Key);
        Assert.Equal($"device:{SimulatedPhone}", devices[1].Key);
        Assert.False(Menu("When Away").IsListEntry);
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

    // ----- Status, tooltip and icon -----

    [Fact]
    public void NoDeviceMonitored_IsIdle()
    {
        Assert.Equal("Device not selected", _tray.Status.Line);
        Assert.Equal(TrayIconState.Idle, _tray.Status.IconState);
    }

    [Fact]
    public void OneDevicePresent_ShowsItsNameAndSignal()
    {
        MonitorViaMenu("Simulated Phone");
        RunSeconds(3);

        Assert.Equal("Simulated Phone: -52 dBm · Present", _tray.Status.Line);
        Assert.Equal(TrayIconState.Present, _tray.Status.IconState);
    }

    [Fact]
    public void DeviceAway_ShowsAway()
    {
        MonitorViaMenu("Simulated Tag");
        RunSeconds(18);

        Assert.Equal("Simulated Tag: -81 dBm · Away", _tray.Status.Line);
        Assert.Equal(TrayIconState.Away, _tray.Status.IconState);
    }

    [Fact]
    public void SeveralDevices_ShowCountAndStrongest()
    {
        MonitorViaMenu("Simulated Phone");
        MonitorViaMenu("Simulated Watch");
        RunSeconds(3);

        Assert.Equal("Detected 2/2, strongest -52 dBm · Present", _tray.Status.Line);
    }

    [Fact]
    public void AMonitoredDeviceSilentForTenSeconds_ShowsNoOldSignalInTheList()
    {
        var source = new FakeAdvertisementSource();
        Create(new BleService(source, NoLog.Instance, () => _now));
        source.Advertise(0x001122334455, -50, "Pixel");
        source.Advertise(0x001122334466, -60, "Watch");
        _devices.SetMonitoring(BleService.CreateDeviceGuid("00:11:22:33:44:55"), true, out _);
        _monitor.SetMonitoredDevices(_ble.GetMonitoredUuids()); // the automation host's job in the app

        _now += TimeSpan.FromSeconds(9);
        Assert.Contains(DeviceItems(), i => i.Text == "Pixel  -50 dBm");

        _now += TimeSpan.FromSeconds(1);
        Assert.Contains(DeviceItems(), i => i is { Text: "Pixel (Signal not detected)", IsChecked: true });
        Assert.Contains(DeviceItems(), i => i.Text == "Watch  -60 dBm"); // others are listed for 30 seconds, as before
    }

    [Fact]
    public void MonitoredDeviceNotNearby_IsNotDetected()
    {
        var unknown = Guid.NewGuid();
        _devices.SetMonitoring(unknown, true, out _);

        Assert.StartsWith($"Device {unknown.ToString()[..8]}: Signal not detected", _tray.Status.Line);
    }

    [Fact]
    public void BluetoothUnavailable_IsPaused()
    {
        var source = new FakeAdvertisementSource { StartException = new InvalidOperationException("RadioNotAvailable") };
        Create(new BleService(source, NoLog.Instance, () => _now));
        _ble.StartWatching();

        Assert.Equal("Bluetooth is off, or this PC has no Bluetooth", _tray.Status.Line);
        Assert.Equal(TrayIconState.Paused, _tray.Status.IconState);
        var devices = DeviceItems();
        Assert.Equal("Bluetooth is off, or this PC has no Bluetooth", devices[0].Text); // translatable, not the Windows code name
        Assert.False(devices[0].IsEnabled);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BluetoothTurnedOffWhileRunning_NothingLooksActive(bool isMonitored)
    {
        const string off = "Bluetooth is off, or this PC has no Bluetooth";
        var source = new FakeAdvertisementSource();
        Create(new BleService(source, NoLog.Instance, () => _now));
        _ble.StartWatching();
        source.Advertise(0x001122334455, -50, "Pixel");
        if (isMonitored)
            MonitorViaMenu("Pixel");

        source.Fail("RadioNotAvailable");

        Assert.Equal(off, _tray.Status.Line);
        Assert.Equal($"{AppInfo.Name}\n{off}", _tray.Status.ToolTip);
        Assert.Equal(TrayIconState.Paused, _tray.Status.IconState);
        var devices = DeviceItems().Select(i => i.Text).ToList();
        Assert.Equal(off, devices[0]);
        Assert.DoesNotContain(devices, text => text.Contains("Pixel") && text.Contains("dBm"));
        Assert.Equal(isMonitored, devices.Any(text => text.Contains("Pixel"))); // still listed, so that it can be unticked
    }

    [Fact]
    public void SuspendedMonitor_IsPaused()
    {
        MonitorViaMenu("Simulated Phone");
        RunSeconds(1);

        _engine.Suspend();

        Assert.Equal(TrayIconState.Paused, _tray.Status.IconState);
    }

    [Fact]
    public void AfterWake_ADeviceNotSeenYet_IsShownAsSuch_WithThePausedIcon()
    {
        MonitorViaMenu("Simulated Phone");
        RunSeconds(3);

        _engine.Suspend();
        _engine.Resume(); // awake, the phone not heard yet

        Assert.EndsWith(" · Not seen since wake", _tray.Status.Line);
        Assert.Equal(TrayIconState.Paused, _tray.Status.IconState);

        RunSeconds(3);

        Assert.EndsWith(" · Present", _tray.Status.Line);
        Assert.Equal(TrayIconState.Present, _tray.Status.IconState);
    }

    [Fact]
    public void AllClose_WithOneDeviceAway_IsNotAllPresent()
    {
        _settings.Change(s => s.BackDeviceRule = BackDeviceRule.AllClose);
        MonitorViaMenu("Simulated Phone");
        MonitorViaMenu("Simulated Tag");
        RunSeconds(18); // the tag (-81 dBm) is away, the phone close: neither rule holds with "all away"

        Assert.Equal("Detected 2/2, strongest -52 dBm · Not all present", _tray.Status.Line);
        Assert.Equal(TrayIconState.Present, _tray.Status.IconState);
    }

    [Fact]
    public void ToolTip_NamesTheAppAndFitsTheWindowsLimit()
    {
        for (var i = 0; i < 10; i++)
            _devices.SetMonitoring(Guid.NewGuid(), true, out _);

        Assert.StartsWith("WanderLock\n", _tray.Status.ToolTip);
        Assert.True(_tray.Status.ToolTip.Length <= TrayStatus.MaxToolTipLength);
    }

    [Fact]
    public void LastLock_IsShownAfterTheDryRunLock_WithTimeAndReason()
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
    public void WhatHappenedLast_IsShownBelowLogDetail()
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

    // ----- When Away -----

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
    public void UnlockThePC_Toggles_AndKeepsTheMenuOpen() // apart from the others, as its text depends on its state
    {
        SetUpUnlocking();
        TrayMenuItem Unlock() => Assert.Single(Menu("When Back").Children, i => i.Key == "unlock-pc");
        Assert.True(Unlock().IsChecked && Unlock().IsEnabled && Unlock().StaysOpen);

        Unlock().Invoke();
        Assert.False(_settings.Settings.UnlockWhenBack || Unlock().IsChecked);

        Unlock().Invoke();
        Assert.True(_settings.Settings.UnlockWhenBack && Unlock().IsChecked);
    }

    [Fact]
    public void OnlyThoseCheckboxes_AndIdentifying_KeepTheMenuOpen()
    {
        var staying = AllItems(_tray.BuildMenu()).Where(i => i.StaysOpen).Select(i => i.Text);

        Assert.Equal(Checkboxes.Select(row => row.Data.Item2).Append("Unlock the PC (needs setup)").Append("Identify Nearby Devices").Order(), staying.Order());

        static IEnumerable<TrayMenuItem> AllItems(IEnumerable<TrayMenuItem> items) =>
            items.SelectMany(i => AllItems(i.Children).Prepend(i));
    }

    [Fact]
    public void TurningOffTheDisplay_DoesNotDependOnLocking()
    {
        Submenu("When Away", "Lock the PC").Invoke();

        Assert.All(Menu("When Away").Children.Where(i => !i.IsSeparator), i => Assert.True(i.IsEnabled));
    }

    // ----- When Back -----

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

    // ----- Devices -----

    [Fact]
    public void Devices_StartWithThePairingHint_WhichOpensBluetoothSettings()
    {
        var children = Menu("Devices").Children;

        Assert.Equal("Pair to stabilize random address tracking →", children[0].Text);
        Assert.True(children[0].IsEnabled);
        Assert.True(children[1].IsSeparator);

        children[0].Invoke();
        _host.Verify(h => h.OpenBluetoothSettings(), Times.Once());
    }

    [Fact]
    public void Devices_WithRotatingAddresses_AreDimmed()
    {
        var source = new FakeAdvertisementSource();
        Create(new BleService(source, NoLog.Instance, () => _now));
        _ble.StartWatching();

        source.Advertise(0x001122334455UL, -50, name: "Speaker", addressType: BleAddressType.Public);
        source.Advertise(0x4A1122334455UL, -60, addressType: BleAddressType.Random);

        var items = DeviceItems();
        Assert.False(items.Single(i => i.Text.StartsWith("Speaker")).IsDimmed);
        Assert.True(items.Single(i => i.Text.StartsWith("4A:11")).IsDimmed);
        Assert.All(items, i => Assert.True(i.IsEnabled)); // dimmed, but still selectable
    }

    [Fact]
    public void Devices_WithRotatingAddresses_SayWhyTheyAreGrey()
    {
        // Grey alone looks like a disabled entry, and colour shouldn't be the only cue.
        var source = new FakeAdvertisementSource();
        Create(new BleService(source, NoLog.Instance, () => _now));
        _ble.StartWatching();

        source.Advertise(0x001122334455UL, -50, name: "Speaker", addressType: BleAddressType.Public);
        source.Advertise(0x4A1122334455UL, -60, addressType: BleAddressType.Random);

        var items = DeviceItems();
        Assert.Equal("4A:11:22:33:44:55 · changing address  -60 dBm", items.Single(i => i.IsDimmed).Text);
        Assert.Equal("Speaker  -50 dBm", items.Single(i => !i.IsDimmed).Text);
    }

    [Fact]
    public void Devices_WithoutAName_AreDescribed_WithTheEndOfTheirAddress()
    {
        var source = new FakeAdvertisementSource();
        Create(new BleService(source, NoLog.Instance, () => _now));
        _ble.StartWatching();

        source.Advertise(0x5A1122334401UL, -40, addressType: BleAddressType.Random,
            manufacturerData: new Dictionary<ushort, byte[]> { [0x004C] = [0x10, 0x02, 0x00, 0x00] });
        source.Advertise(0x001122334455UL, -55, addressType: BleAddressType.Public,
            manufacturerData: new Dictionary<ushort, byte[]> { [0x0006] = [0x01] });
        source.Advertise(0x0011223344AAUL, -70, addressType: BleAddressType.Public);

        Assert.Equal(
        [
            "Apple iPhone, iPad or Mac (…44:01) · changing address  -40 dBm",
            "Microsoft device (…44:55)  -55 dBm",
            "00:11:22:33:44:AA  -70 dBm",
        ], DeviceItems().Select(i => i.Text));
    }

    [Theory]
    [InlineData(0x07, (ushort)0, "AirPods or Beats")]
    [InlineData(0x09, (ushort)0, "Apple TV, HomePod or Mac")]
    [InlineData(0x12, (ushort)0, "Find My accessory")]
    [InlineData(0, (ushort)0xFE2C, "Fast Pair accessory")]
    [InlineData(0, (ushort)0xFEED, "Tile tracker")]
    [InlineData(0, (ushort)0x180D, "Heart rate monitor")]
    [InlineData(0, (ushort)0x1812, "Keyboard or mouse")]
    public void EachKindOfDevice_IsDescribedByName(byte appleType, ushort service, string kind)
    {
        var source = new FakeAdvertisementSource();
        Create(new BleService(source, NoLog.Instance, () => _now));
        _ble.StartWatching();

        source.Advertise(0x001122334455UL, -55, addressType: BleAddressType.Public,
            services: service == 0 ? null : [DeviceDescriptions.ServiceUuid(service)],
            manufacturerData: appleType == 0 ? null
                : new Dictionary<ushort, byte[]> { [DeviceNaming.AppleCompanyId] = [appleType, 0x01, 0x00] });

        Assert.Equal($"{kind} (…44:55)  -55 dBm", DeviceItems().Single().Text);
    }

    [Theory]
    [InlineData(9, "Windows PC")]
    [InlineData(1, "Xbox")]
    [InlineData(8, "Android device")]
    public void MicrosoftsBeacon_IsDescribedByItsType(byte type, string kind)
    {
        var source = new FakeAdvertisementSource();
        Create(new BleService(source, NoLog.Instance, () => _now));
        _ble.StartWatching();

        source.Advertise(0x5A1122334401UL, -44, addressType: BleAddressType.Random,
            manufacturerData: new Dictionary<ushort, byte[]> { [0x0006] = [0x01, type, 0x20, 0x22] });

        Assert.Equal($"{kind} (…44:01) · changing address  -44 dBm", DeviceItems().Single().Text);
    }

    private static Dictionary<ushort, byte[]> Apple(params byte[] data) => new() { [DeviceNaming.AppleCompanyId] = data };

    /// <summary>What an iPhone sends for Find My: from an address of its own, that changes.</summary>
    private static readonly Dictionary<ushort, byte[]> FindMy = Apple(0x12, 0x02, 0x00, 0x00);

    [Fact]
    public void TheExtraSignalsOfAppleDevices_AreNotListed()
    {
        var source = new FakeAdvertisementSource();
        Create(new BleService(source, NoLog.Instance, () => _now));
        _ble.StartWatching();

        source.Advertise(0xC01122334401UL, -40, addressType: BleAddressType.Random, manufacturerData: FindMy);
        source.Advertise(0x4A1122334402UL, -40, addressType: BleAddressType.Random,
            manufacturerData: Apple(0x09, 0x01, 0x00, 0x16, 0x01, 0x00)); // a Mac's AirPlay
        source.Advertise(0x4A1122334403UL, -40, addressType: BleAddressType.Random, manufacturerData: Apple(0x10, 0x01, 0x00));

        Assert.Equal("Apple iPhone, iPad or Mac (…44:03) · changing address  -40 dBm", DeviceItems().Single().Text);
    }

    [Fact]
    public void AMonitoredFindMySignal_StaysListed_SoItCanBeUnticked()
    {
        var source = new FakeAdvertisementSource();
        Create(new BleService(source, NoLog.Instance, () => _now));
        _ble.StartWatching();
        _ble.SetMonitoredDevices([BleService.CreateDeviceGuid("C0:11:22:33:44:01")]);

        source.Advertise(0xC01122334401UL, -40, addressType: BleAddressType.Random, manufacturerData: FindMy);

        Assert.True(DeviceItems().Single().IsChecked);
    }

    /// <summary>A menu over a source and a reader the test drives, with one Mac sending from two addresses.</summary>
    private (FakeAdvertisementSource Source, FakeNameReader Reader) AMacSendingTwice()
    {
        var source = new FakeAdvertisementSource();
        var reader = new FakeNameReader();
        Create(new BleService(source, NoLog.Instance, () => _now, reader));
        _ble.StartWatching();
        source.Advertise(0x5A1122334401UL, -23, addressType: BleAddressType.Random, manufacturerData: Apple(0x10, 0x01, 0x00));
        source.Advertise(0x5A1122334402UL, -24, addressType: BleAddressType.Random, manufacturerData: Apple(0x10, 0x01, 0x00));
        return (source, reader);
    }

    private TrayMenuItem IdentifyEntry() => Menu("Devices").Children.Single(i => i.Key == "identify");

    [Fact]
    public void IdentifyNearbyDevices_ShowsItsProgress_AndThenOneEntryPerDevice()
    {
        var (_, reader) = AMacSendingTwice();
        Assert.Equal(2, DeviceItems().Count);
        Assert.Equal(("Identify Nearby Devices", true, true), (IdentifyEntry().Text, IdentifyEntry().IsEnabled, IdentifyEntry().StaysOpen));

        IdentifyEntry().Invoke();
        Assert.Equal(("Stop Identifying (1 of 2)", true), (IdentifyEntry().Text, IdentifyEntry().StaysOpen));
        reader.Complete(0x5A1122334401UL, "Mac", "Mac16,11");
        Assert.Equal("Stop Identifying (2 of 2)", IdentifyEntry().Text);
        reader.Complete(0x5A1122334402UL, "Mac", "Mac16,11");

        Assert.Equal("Mac mini (M4 Pro, 2024) · changing address  -23 dBm", DeviceItems().Single().Text);
        Assert.Equal(("Identify Nearby Devices", false), (IdentifyEntry().Text, IdentifyEntry().IsEnabled));
    }

    [Fact]
    public void TheSharedEntry_KeepsItsPlace_WhenTheOtherAddressBecomesStronger()
    {
        var (source, reader) = AMacSendingTwice();
        IdentifyEntry().Invoke();
        reader.Complete(0x5A1122334401UL, "Mac", "Mac16,11");
        reader.Complete(0x5A1122334402UL, "Mac", "Mac16,11");
        var key = DeviceItems().Single().Key;

        source.Advertise(0x5A1122334402UL, -20, addressType: BleAddressType.Random, manufacturerData: Apple(0x10, 0x01, 0x00));

        Assert.Equal((key, "Mac mini (M4 Pro, 2024) · changing address  -20 dBm"), (DeviceItems().Single().Key, DeviceItems().Single().Text));
    }

    [Fact]
    public void LoweringTheMinimum_OffersToIdentifyTheDevicesItBrings()
    {
        var source = new FakeAdvertisementSource();
        Create(new BleService(source, NoLog.Instance, () => _now, new FakeNameReader()));
        _ble.StartWatching();
        _settings.Settings.MinimumRssi = -70;
        source.Advertise(0x5A1122334401UL, -78, addressType: BleAddressType.Random, manufacturerData: Apple(0x10, 0x01, 0x00));
        Assert.Equal((0, false), (DeviceItems().Count, IdentifyEntry().IsEnabled));

        _settings.Settings.MinimumRssi = -80;

        Assert.Equal((1, true), (DeviceItems().Count, IdentifyEntry().IsEnabled));
    }

    [Fact]
    public void Identifying_CanBeStopped()
    {
        var (_, reader) = AMacSendingTwice();
        IdentifyEntry().Invoke();

        IdentifyEntry().Invoke();

        Assert.Equal("Identify Nearby Devices", IdentifyEntry().Text);
        Assert.Single(reader.Calls);
    }

    [Fact]
    public void DifferentModels_AndDevicesWithAFixedAddress_KeepTheirOwnEntries()
    {
        var (source, reader) = AMacSendingTwice();
        source.Advertise(0x001122334455UL, -30, addressType: BleAddressType.Public, manufacturerData: Apple(0x10, 0x01, 0x00));
        IdentifyEntry().Invoke();
        reader.Complete(0x5A1122334401UL, "Mac", "Mac16,11");
        reader.Complete(0x5A1122334402UL, "Mac", "Mac15,3");
        reader.Complete(0x001122334455UL, "Mac", "Mac16,11");

        Assert.Equal(3, DeviceItems().Count);
    }

    [Fact]
    public void AnotherAddressOfAFollowedDevice_IsNotListedBesideIt()
    {
        var (source, reader) = AMacSendingTwice();
        _ble.SetFollowedDevices([new FollowedIdentity("Alex's Mac", 0x004C, "Mac16,11")]);
        _ble.SetMonitoredDevices([DeviceIdentity.IdForName("Alex's Mac")]);
        IdentifyEntry().Invoke();
        reader.Complete(0x5A1122334401UL, "Alex's Mac", "Mac16,11");
        source.Advertise(0x5A1122334401UL, -23, addressType: BleAddressType.Random, manufacturerData: Apple(0x10, 0x01, 0x00));
        reader.Complete(0x5A1122334402UL, "Alex's Mac", "Mac16,11");

        Assert.True(DeviceItems().Single().IsChecked);
    }

    [Fact]
    public void AFollowedDevice_ShowsItsModel()
    {
        var source = new FakeAdvertisementSource();
        var reader = new FakeNameReader();
        Create(new BleService(source, NoLog.Instance, () => _now, reader));
        _ble.StartWatching();
        _ble.SetFollowedDevices([new FollowedIdentity("MyPhone", 0x004C, "iPhone19,3")]);

        source.Advertise(0x5A1122334401UL, -40, addressType: BleAddressType.Random,
            manufacturerData: new Dictionary<ushort, byte[]> { [0x004C] = [0x10, 0x02, 0x00, 0x00] });
        _ble.Tick();
        reader.Complete(0x5A1122334401UL, "MyPhone");
        source.Advertise(0x5A1122334401UL, -41, addressType: BleAddressType.Random,
            manufacturerData: new Dictionary<ushort, byte[]> { [0x004C] = [0x10, 0x02, 0x00, 0x00] });

        Assert.Equal("MyPhone (iPhone 18 Pro Max)  -41 dBm", DeviceItems().Single().Text);
    }

    [Fact]
    public void ADescribedDevice_WithDetails_ShowsItsFullAddress()
    {
        var source = new FakeAdvertisementSource();
        Create(new BleService(source, NoLog.Instance, () => _now));
        _ble.StartWatching();
        _tray.ShowDeviceDetails = true;

        source.Advertise(0x001122334455UL, -55, addressType: BleAddressType.Public,
            manufacturerData: new Dictionary<ushort, byte[]> { [0x0006] = [0x01] });

        var id = DeviceIdentity.IdFor("00:11:22:33:44:55");
        Assert.Equal($"Microsoft device (…44:55) (00:11:22:33:44:55) ({id})  -55 dBm", DeviceItems().Single().Text);
    }

    [Fact]
    public void Devices_ShowDetails_AddsTheAddressAndId()
    {
        _tray.ShowDeviceDetails = true;

        Assert.Equal($"Simulated Phone (00:11:22:33:44:55) ({SimulatedPhone})  -52 dBm", DeviceItems()[0].Text);
    }

    [Fact]
    public void Devices_ShowDetails_ForAMonitoredDeviceNotDetected()
    {
        var unknown = Guid.NewGuid();
        _devices.SetMonitoring(unknown, true, out _);
        _tray.ShowDeviceDetails = true;

        Assert.Equal($"Device {unknown.ToString()[..8]} ({unknown}) (Signal not detected)", DeviceItems()[0].Text);
    }

    [Fact]
    public void Devices_PairedDevice_IsListedByItsPairedName()
    {
        var source = new FakeAdvertisementSource();
        var names = new Dictionary<Guid, string> { [DeviceIdentity.IdFor("00:11:22:33:44:55")] = "Alex's iPhone" };
        var paired = Mock.Of<IPairedDeviceNames>(p => p.Names == names);
        Create(new BleService(source, NoLog.Instance, () => _now, pairedNames: paired));
        _ble.StartWatching();

        source.Advertise(0x001122334455UL, -58, addressType: BleAddressType.Public);

        Assert.Equal("Alex's iPhone  -58 dBm", Assert.Single(DeviceItems()).Text);
    }

    [Fact]
    public void Devices_ListsNearbyDevicesStrongestFirst_WithSignal()
    {
        var devices = DeviceItems();

        Assert.Equal(["Simulated Phone  -52 dBm", "Simulated Watch  -67 dBm", "Simulated Tag  -81 dBm"],
            devices.Select(d => d.Text));
        Assert.All(devices, d => Assert.False(d.IsChecked));
    }

    [Fact]
    public void Devices_ClickTogglesMonitoring_AndSaves()
    {
        MonitorViaMenu("Simulated Watch");

        Assert.True(_ble.IsMonitoring(SimulatedWatch));
        Assert.True(DeviceItems().Single(d => d.Text.StartsWith("Simulated Watch")).IsChecked);
        Assert.Contains(SimulatedWatch.ToString(), _store.Json);

        MonitorViaMenu("Simulated Watch");

        Assert.False(_ble.IsMonitoring(SimulatedWatch));
    }

    [Fact]
    public void Devices_MonitoredButNotNearby_AreListedFirst_AndCanBeRemoved()
    {
        var unknown = Guid.NewGuid();
        _devices.SetMonitoring(unknown, true, out _);

        var first = DeviceItems()[0];

        Assert.Equal($"Device {unknown.ToString()[..8]} (Signal not detected)", first.Text);
        Assert.True(first.IsChecked);

        first.Invoke();
        Assert.False(_ble.IsMonitoring(unknown));
    }

    [Fact]
    public void Devices_ListsOnlyTheStrongest_WhenThereAreMany()
    {
        var source = new FakeAdvertisementSource();
        Create(new BleService(source, NoLog.Instance));
        for (var i = 0; i < DeviceMenu.MaxListedDevices + 5; i++)
            source.Advertise(0x001122334400 + (ulong)i, -40 - i, addressType: BleAddressType.Public);

        var items = DeviceItems();

        Assert.Equal(DeviceMenu.MaxListedDevices, items.Count);
        Assert.EndsWith("-40 dBm", items[0].Text);
        Assert.EndsWith($"{-40 - (DeviceMenu.MaxListedDevices - 1)} dBm", items[^1].Text);
    }

    [Fact]
    public void Devices_Monitored_StayListed_HoweverManyAreStronger()
    {
        var source = new FakeAdvertisementSource();
        Create(new BleService(source, NoLog.Instance));
        for (var i = 0; i < DeviceMenu.MaxListedDevices + 5; i++)
            source.Advertise(0x001122334400 + (ulong)i, -40 - i, addressType: BleAddressType.Public);
        var weakest = BleService.CreateDeviceGuid("00:11:22:33:44:18");
        _devices.SetMonitoring(weakest, true, out _);

        var items = DeviceItems();

        // The limit is for the others; the monitored one keeps its place by strength, and can be unticked.
        Assert.Equal(DeviceMenu.MaxListedDevices, items.Count(i => !i.IsChecked));
        Assert.Equal($"device:{weakest}", items[^1].Key);
        Assert.True(items[^1].IsChecked);
        items[^1].Invoke();
        Assert.False(_ble.IsMonitoring(weakest));
    }

    [Fact]
    public void Devices_NoneNearby_SaysScanning()
    {
        Create(new BleService(new FakeAdvertisementSource(), NoLog.Instance, () => _now));

        var only = Assert.Single(DeviceItems());

        Assert.Equal("Scanning…", only.Text);
        Assert.False(only.IsEnabled);
    }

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
    public void WithSeveralDevices_AwayBelow_SaysAndChoosesAnyOrAll()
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
    public void DevicesRecognisedByName_OnlyLockUntilAllowed_AndTheTooltipSaysWhy()
    {
        // DECISIONS.md 16
        var item = Submenu("When Back", "Unlock with Devices Recognized by Name");

        Assert.False(item.IsChecked);
        Assert.Equal(
            "Anyone can give a device the same name. When this is off, a device recognized by its name only locks the PC.",
            item.ToolTip);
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

    [Fact]
    public void WithNothingTickedWhenAway_NothingIsLocked()
    {
        Submenu("When Away", "Lock the PC").Invoke();
        MonitorViaMenu("Simulated Tag");

        RunSeconds(20);

        Assert.False(_settings.Settings.LockWhenAway);
        Assert.DoesNotContain(_tray.BuildMenu(), i => i.Text.StartsWith("Last lock"));
    }

    // ----- Timing and other options -----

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
    public void NoSignalTimeout_DoNotLockAndDurations()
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
    public void PreventLockingWhileInUse_OffAndDurations()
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

    [Fact]
    public void StartWithWindows_Toggles()
    {
        Assert.False(Submenu("Setup", "Start with Windows").IsChecked);

        Submenu("Setup", "Start with Windows").Invoke();

        Assert.True(_launch.IsEnabled);
        Assert.True(Submenu("Setup", "Start with Windows").IsChecked);
    }

    [Fact]
    public void SaveFailure_IsShownInTheMenu()
    {
        _store.WriteError = new IOException("The disk is full.");

        Submenu("Away After", "30 seconds").Invoke();

        Assert.Equal(30000, _settings.Settings.AwayAfter); // still applied for this session
        Assert.Contains(_tray.BuildMenu(), i => i.Text.StartsWith("Could not save settings") && !i.IsEnabled);
    }

    private bool ShowsASaveError() => _tray.BuildMenu().Any(i => i.Key == "save-error");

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

    // ----- Options and menu details from the macOS menu -----

    [Fact]
    public void DoNotLock_ExplainsItsTradeoff()
    {
        Assert.Equal(
            "Missing advertisements only update device status. Sustained weak signals can still trigger distance-based locking.",
            Submenu("No-Signal Timeout", "Do Not Lock").ToolTip);
        Assert.Equal("", Submenu("No-Signal Timeout", "1 minute").ToolTip);
    }

    [Fact]
    public void MinimumRssi_IsUnderDevices_WithNoMinimumAndLevels()
    {
        var levels = Enumerable.Range(0, 12).Select(i => $"{-40 - 5 * i} dBm");
        Assert.Equal("Minimum RSSI: No Minimum", Minimum().Text); // set by the fixture
        Assert.Same(Menu("Devices").Children[^1].Key, Minimum().Key);
        Assert.Equal(["No Minimum", .. levels], Minimum().Children.Select(i => i.Text));
        Assert.True(Find(Minimum().Children, "No Minimum").IsChecked);

        Find(Minimum().Children, "-70 dBm").Invoke();

        Assert.Equal(-70, _settings.Settings.MinimumRssi);
        Assert.Equal("Minimum RSSI: -70 dBm", Minimum().Text);
        Assert.True(Find(Minimum().Children, "-70 dBm").IsChecked);
        Assert.False(Find(Minimum().Children, "No Minimum").IsChecked);

        Find(Minimum().Children, "No Minimum").Invoke(); // and back

        Assert.Null(_settings.Settings.MinimumRssi);

        TrayMenuItem Minimum() => Submenu("Devices", "Minimum RSSI");
    }

    [Fact]
    public void Devices_WeakerThanTheMinimum_AreLeftOut_UnlessMonitored()
    {
        MonitorViaMenu("Simulated Tag"); // -81 dBm
        Find(Submenu("Devices", "Minimum RSSI").Children, "-60 dBm").Invoke();

        var texts = DeviceItems().Select(d => d.Text).ToList();

        Assert.Contains("Simulated Phone  -52 dBm", texts);   // strong enough
        Assert.DoesNotContain(texts, t => t.StartsWith("Simulated Watch")); // -67: left out
        Assert.Contains("Simulated Tag  -81 dBm", texts);     // weak, but monitored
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
}
