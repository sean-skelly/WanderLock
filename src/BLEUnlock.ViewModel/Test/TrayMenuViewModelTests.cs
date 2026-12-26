namespace BLEUnlock.ViewModel.Test;

/// <summary>
/// The tray menu, modelled on the macOS menu bar menu (AppDelegate.constructMenu).
/// </summary>
public sealed class TrayMenuViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BLEUnlockWinTests", Guid.NewGuid().ToString("N"));
    private TimeSpan _now = TimeSpan.FromSeconds(1000);
    private readonly DateTime _wallClock = new(2026, 12, 12, 14, 32, 0);
    private readonly FakeLaunchAtLogin _launch = new();
    private readonly Mock<ITrayHost> _host = new();
    private readonly Mock<IUnlockSupport> _unlockSupport = new();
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

    public TrayMenuViewModelTests() => Create(new BleService(new SimulatedAdvertisementSource()));

    private void Create(BleService ble)
    {
        _ble = ble;
        _ble.StartWatching(); // as in the app: the host starts scanning at launch
        _settings = new SettingsService(Path.Combine(_dir, "settings.json"), new XorProtector());
        // The simulated tag (-81 dBm) is weaker than the macOS default minimum of -70 dBm; most tests need it listed.
        _settings.Settings.MinimumRssi = null;
        _devices = new DeviceViewModel(_ble, TestStrings.English, _settings, Mock.Of<IToastNotifier>());
        _monitor = new ProximityMonitor(() => _now, _settings.Settings);
        var workstation = new DryRunWorkstation(() => true);
        _automation = new AutomationViewModel(workstation, _ble, TestStrings.English, () => _wallClock);
        _engine = new ProximityAutomationEngine(_monitor, Mock.Of<IIdleTimeSource>(i => i.GetIdleTime() == TimeSpan.FromHours(1)), workstation,
            _settings.Settings, _automation);
        _binding?.Dispose();
        _binding = new SettingsBinding(_settings, _ble, _engine); // as in the app: changes reach the engine
        UseUpdates(enabled: false); // as in the app for now
    }

    private void CreateTray() =>
        _tray = new TrayMenuViewModel(_ble, _devices, _settings, _monitor, _automation, _launch, _host.Object, TestStrings.English, _updates, _unlockSupport.Object);

    /// <summary>Rebuild the menu with update checks on (they are off in the default fixture).</summary>
    private void UseUpdates(bool enabled = true, string release = "v1.3.0")
    {
        _releases.Setup(r => r.GetLatestReleaseJsonAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            $$"""{"tag_name":"{{release}}","html_url":"https://github.com/owner/repo/r"}""");
        _updates = new UpdateChecker(_releases.Object, _settings, "1.2.0", () => DateTimeOffset.Now, Mock.Of<IToastNotifier>(), TestStrings.English, enabled);
        CreateTray();
    }

    public void Dispose()
    {
        _binding?.Dispose();
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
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

    private static TrayMenuItem Find(IEnumerable<TrayMenuItem> items, string text) =>
        items.Single(i => i.Text == text);

    private TrayMenuItem Menu(string text) => Find(_tray.BuildMenu(), text);

    private TrayMenuItem Submenu(string menu, string item) => Find(Menu(menu).Children, item);

    /// <summary>The Devices submenu below the pairing hint: the device list, or what is shown instead.</summary>
    private List<TrayMenuItem> DeviceItems() =>
        [.. Menu("Device").Children.SkipWhile(i => i.Key != "separator-pair").Skip(1)];

    /// <summary>Monitor devices the way the app does: through the Devices submenu.</summary>
    private void MonitorViaMenu(string deviceText) =>
        DeviceItems().Single(i => i.Text.StartsWith(deviceText)).Invoke();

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
    public void Menu_HasTheMacStructure()
    {
        var texts = _tray.BuildMenu().Where(i => !i.IsSeparator).Select(i => i.Text).ToList();

        Assert.Equal(
        [
            "Device not selected",
            "Dry run: locking is simulated",
            "Lock Screen Now",
            "Device",
            "Unlock Settings",
            "Lock Settings",
            "Delay to Lock",
            "No-Signal Timeout",
            "Prevent Locking While PC Is in Use",
            "Wake on Proximity",
            "Wake Settings",
            "Win+L and Idle Locks",
            "When Away",
            "Notify on Lock",
            "Pause Media While Locked",
            "Use Screensaver to Lock",
            "Turn Off Screen on Lock",
            "Set Password…",
            "Minimum RSSI",
            "Install Unlock Support…",
            "Launch at Login",
            "About BLE Unlock Win",
            "Quit BLE Unlock Win",
        ], texts);
        Assert.False(_tray.BuildMenu()[0].IsEnabled); // the status line is information only
    }

    [Fact]
    public void AppItems_AreGroupedAtTheBottom_AboveQuit()
    {
        var texts = _tray.BuildMenu().Select(i => i.IsSeparator ? "---" : i.Text).ToList();

        Assert.Equal(
        [
            "Minimum RSSI",
            "---",
            "Install Unlock Support…",
            "Launch at Login",
            "About BLE Unlock Win",
            "---",
            "Quit BLE Unlock Win",
        ], texts[^7..]);
    }

    [Fact]
    public void HostActions_AreForwarded()
    {
        Menu("Lock Screen Now").Invoke();
        Menu("About BLE Unlock Win").Invoke();
        Menu("Quit BLE Unlock Win").Invoke();

        Assert.Equal(
            [nameof(ITrayHost.LockScreenNow), nameof(ITrayHost.ShowAbout), nameof(ITrayHost.Quit)],
            _host.Invocations.Select(i => i.Method.Name));
    }

    // ----- Keys for live updates -----

    [Fact]
    public void Keys_AreUniqueAtEveryLevel()
    {
        MonitorViaMenu("Simulated Tag");
        _devices.SetMonitoring(Guid.NewGuid(), true, out _); // also listed as "not detected"
        RunSeconds(8); // adds the last-lock line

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
        Assert.False(Menu("Lock Screen Now").IsListEntry);
    }

    [Fact]
    public void FixedItems_AreKeyedByText()
    {
        Assert.Equal("Lock Screen Now", Menu("Lock Screen Now").Key);
        Assert.Equal("-70 dBm", Submenu("Unlock Settings", "-70 dBm").Key);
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

        Assert.Equal("Simulated Phone: -52dBm · Present", _tray.Status.Line);
        Assert.Equal(TrayIconState.Present, _tray.Status.IconState);
    }

    [Fact]
    public void DeviceAway_ShowsAway()
    {
        MonitorViaMenu("Simulated Tag");
        RunSeconds(8);

        Assert.Equal("Simulated Tag: -81dBm · Away", _tray.Status.Line);
        Assert.Equal(TrayIconState.Away, _tray.Status.IconState);
    }

    [Fact]
    public void SeveralDevices_ShowCountAndStrongest()
    {
        MonitorViaMenu("Simulated Phone");
        MonitorViaMenu("Simulated Watch");
        RunSeconds(3);

        Assert.Equal("Detected 2/2, strongest -52dBm · Present", _tray.Status.Line);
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
        Create(new BleService(source, () => _now));
        _ble.StartWatching();

        Assert.Equal("Bluetooth is off, or this PC has no Bluetooth", _tray.Status.Line);
        Assert.Equal(TrayIconState.Paused, _tray.Status.IconState);
        var devices = DeviceItems();
        Assert.Equal("Bluetooth is off, or this PC has no Bluetooth", devices[0].Text); // translatable, not the Windows code name
        Assert.False(devices[0].IsEnabled);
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
        _settings.Change(s => s.UnlockDeviceLogic = UnlockDeviceLogic.AllClose);
        MonitorViaMenu("Simulated Phone");
        MonitorViaMenu("Simulated Tag");
        RunSeconds(8); // the tag (-81 dBm) is away, the phone close: neither rule holds with "all away"

        Assert.Equal("Detected 2/2, strongest -52dBm · Not all present", _tray.Status.Line);
        Assert.Equal(TrayIconState.Present, _tray.Status.IconState);
    }

    [Fact]
    public void ToolTip_NamesTheAppAndFitsTheWindowsLimit()
    {
        for (var i = 0; i < 10; i++)
            _devices.SetMonitoring(Guid.NewGuid(), true, out _);

        Assert.StartsWith("BLE Unlock Win\n", _tray.Status.ToolTip);
        Assert.True(_tray.Status.ToolTip.Length <= TrayStatus.MaxToolTipLength);
    }

    [Fact]
    public void LastLock_IsShownAfterTheDryRunLock_WithTimeAndReason()
    {
        MonitorViaMenu("Simulated Tag");
        RunSeconds(8);

        var line = Assert.Single(_tray.BuildMenu(), i => i.Key == "last-lock");
        Assert.Equal($"Last lock (dry run): {_wallClock:t}, away (Simulated Tag, -81 dBm)", line.Text);
        Assert.False(line.IsEnabled);
        // The lock is the latest action too: not repeated on a line of its own.
        Assert.DoesNotContain(_tray.BuildMenu(), i => i.Key == "last-action");
    }

    [Fact]
    public void LatestAction_AfterTheLock_IsShownBelowIt()
    {
        MonitorViaMenu("Simulated Tag");
        RunSeconds(8);

        _automation.UnlockRequested(new UnlockRequest(SimulatedTag, -55, IsSimulated: true));

        var texts = _tray.BuildMenu().Select(i => i.Key).ToList();
        var line = Assert.Single(_tray.BuildMenu(), i => i.Key == "last-action");
        Assert.Equal("Would unlock the PC (Simulated Tag)", line.Text);
        Assert.False(line.IsEnabled);
        Assert.Equal(texts.IndexOf("last-lock") + 1, texts.IndexOf("last-action"));
    }

    [Fact]
    public void NoLatestAction_NoLine()
    {
        Assert.DoesNotContain(_tray.BuildMenu(), i => i.Key == "last-action");
    }

    [Fact]
    public void NotifyOnLock_IsOnByDefault_AndToggles()
    {
        Assert.True(Menu("Notify on Lock").IsChecked);

        Menu("Notify on Lock").Invoke();

        Assert.False(_settings.Settings.NotifyOnLock);
        Assert.False(Menu("Notify on Lock").IsChecked);
    }

    [Fact]
    public void WakeOnProximity_Toggles()
    {
        Assert.False(Menu("Wake on Proximity").IsChecked);

        Menu("Wake on Proximity").Invoke();

        Assert.True(_settings.Settings.WakeOnProximity);
        Assert.True(Menu("Wake on Proximity").IsChecked);
    }

    [Fact]
    public void WakeWithoutUnlocking_IsInWakeSettings_AndToggles()
    {
        Assert.False(Submenu("Wake Settings", "Wake without Unlocking").IsChecked);

        Submenu("Wake Settings", "Wake without Unlocking").Invoke();

        Assert.True(_settings.Settings.WakeWithoutUnlocking);
        Assert.True(Submenu("Wake Settings", "Wake without Unlocking").IsChecked);
    }

    [Fact]
    public void WindowsLocks_DefaultToAwayAndBack_AndCanBeChanged()
    {
        const string menu = "Win+L and Idle Locks";
        Assert.True(Submenu(menu, "Unlock Only After Walking Away and Back").IsChecked);
        Assert.False(Submenu(menu, "Unlock When the Screen Is Woken").IsChecked);

        Submenu(menu, "Unlock When the Screen Is Woken").Invoke();
        Assert.Equal(OtherLockUnlock.ScreenWake, _settings.Settings.OtherLockUnlock);

        Submenu(menu, "Unlock After 30 Seconds").Invoke();
        Assert.Equal(OtherLockUnlock.AfterDelay, _settings.Settings.OtherLockUnlock);
        Assert.True(Submenu(menu, "Unlock After 30 Seconds").IsChecked);
        Assert.False(Submenu(menu, "Unlock Only After Walking Away and Back").IsChecked);
    }

    [Fact]
    public void SetPassword_OpensTheDialog_AfterTheLockOptions_AsOnTheMac()
    {
        Menu("Set Password…").Invoke();

        _host.Verify(h => h.ShowSetPassword());
        var texts = _tray.BuildMenu().Select(i => i.Text).ToList();
        Assert.True(texts.IndexOf("Turn Off Screen on Lock") < texts.IndexOf("Set Password…"));
        Assert.True(texts.IndexOf("Set Password…") < texts.IndexOf("Launch at Login"));
        Assert.True(texts.IndexOf("Prevent Locking While PC Is in Use") < texts.IndexOf("Wake on Proximity"));
    }

    [Fact]
    public void UnlockSupport_NotInstalled_OffersToInstall()
    {
        var item = _tray.BuildMenu().Single(i => i.Text == "Install Unlock Support…");

        item.Invoke();

        _host.Verify(h => h.InstallUnlockSupport(), Times.Once);
        Assert.DoesNotContain(_tray.BuildMenu(), i => i.Text == "Remove Unlock Support…");
    }

    [Fact]
    public void UnlockSupport_Installed_OffersToRemove()
    {
        _unlockSupport.SetupGet(u => u.IsInstalled).Returns(true);

        _tray.BuildMenu().Single(i => i.Text == "Remove Unlock Support…").Invoke();

        _host.Verify(h => h.RemoveUnlockSupport(), Times.Once);
        Assert.DoesNotContain(_tray.BuildMenu(), i => i.Text == "Install Unlock Support…");
        Assert.DoesNotContain(_tray.BuildMenu(), i => i.Text == "Update Unlock Support…");
    }

    [Fact]
    public void UnlockSupport_FromAnOlderApp_OffersToUpdateIt_AndStillToRemoveIt()
    {
        // A new exe carries a new plug-in; the one installed by the old exe stays until it is installed again.
        _unlockSupport.SetupGet(u => u.IsInstalled).Returns(true);
        _unlockSupport.SetupGet(u => u.NeedsUpdate).Returns(true);
        var texts = _tray.BuildMenu().Select(i => i.Text).ToList();

        _tray.BuildMenu().Single(i => i.Text == "Update Unlock Support…").Invoke();

        _host.Verify(h => h.InstallUnlockSupport(), Times.Once);
        Assert.Equal(texts.IndexOf("Update Unlock Support…") + 1, texts.IndexOf("Remove Unlock Support…"));
    }

    // ----- Devices -----

    [Fact]
    public void Devices_StartWithThePairingHint_WhichOpensBluetoothSettings()
    {
        var children = Menu("Device").Children;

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
        Create(new BleService(source, () => _now));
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
        Create(new BleService(source, () => _now));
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
        Create(new BleService(source, () => _now));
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
        Create(new BleService(source, () => _now));
        _ble.StartWatching();

        source.Advertise(0x001122334455UL, -55, addressType: BleAddressType.Public,
            services: service == 0 ? null : [DeviceDescriptions.ServiceUuid(service)],
            manufacturerData: appleType == 0 ? null
                : new Dictionary<ushort, byte[]> { [DeviceNaming.AppleCompanyId] = [appleType, 0x01, 0x00] });

        Assert.Equal($"{kind} (…44:55)  -55 dBm", DeviceItems().Single().Text);
    }

    [Fact]
    public void AFollowedDevice_ShowsItsModel()
    {
        var source = new FakeAdvertisementSource();
        var reader = new FakeNameReader();
        Create(new BleService(source, () => _now, reader));
        _ble.StartWatching();
        _ble.SetFollowedDevices([new FollowedIdentity("MyPhone", 0x004C, "iPhone19,3")]);

        source.Advertise(0x5A1122334401UL, -40, addressType: BleAddressType.Random,
            manufacturerData: new Dictionary<ushort, byte[]> { [0x004C] = [0x10, 0x02, 0x00, 0x00] });
        _ble.Tick();
        reader.Complete(0x5A1122334401UL, "MyPhone");
        source.Advertise(0x5A1122334401UL, -41, addressType: BleAddressType.Random,
            manufacturerData: new Dictionary<ushort, byte[]> { [0x004C] = [0x10, 0x02, 0x00, 0x00] });

        Assert.Equal("MyPhone (iPhone)  -41 dBm", DeviceItems().Single().Text);
    }

    [Fact]
    public void ADescribedDevice_WithDetails_ShowsItsFullAddress()
    {
        var source = new FakeAdvertisementSource();
        Create(new BleService(source, () => _now));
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
        Create(new BleService(source, () => _now));
        var irk = Convert.FromHexString("ec0234a357c8ad05341010a60a397d9b");
        _ble.SetPairedDevices([new PairedIdentity("F0:99:B6:12:34:56", "Alex's iPhone", irk)]);
        _ble.StartWatching();

        source.Advertise(ResolvablePrivateAddress.Create(irk, 0x111111), -58);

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
        Assert.True(File.Exists(Path.Combine(_dir, "settings.json")));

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
        Create(new BleService(source));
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
        Create(new BleService(source));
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
        Create(new BleService(new FakeAdvertisementSource(), () => _now));

        var only = Assert.Single(DeviceItems());

        Assert.Equal("Scanning…", only.Text);
        Assert.False(only.IsEnabled);
    }

    // ----- Unlock and lock settings -----

    [Fact]
    public void UnlockSettings_AnyOrAll()
    {
        Assert.True(Submenu("Unlock Settings", "Any").IsChecked);

        Submenu("Unlock Settings", "All").Invoke();

        Assert.Equal(UnlockDeviceLogic.AllClose, _settings.Settings.UnlockDeviceLogic);
        Assert.True(Submenu("Unlock Settings", "All").IsChecked);
        Assert.False(Submenu("Unlock Settings", "Any").IsChecked);
        Assert.Contains("\"UnlockDeviceLogic\": 1", File.ReadAllText(Path.Combine(_dir, "settings.json")));

        Submenu("Unlock Settings", "Any").Invoke(); // and back

        Assert.Equal(UnlockDeviceLogic.AnyClose, _settings.Settings.UnlockDeviceLogic);
    }

    [Fact]
    public void UnlockSettings_DevicesRecognisedByName_OnlyLockUntilAllowed()
    {
        // PLAN §6 decision 16: off by default, after a separator below the thresholds, with the reason in its tooltip.
        var item = Submenu("Unlock Settings", "Unlock with Devices Recognised by Name");
        var children = Menu("Unlock Settings").Children;
        Assert.False(item.IsChecked);
        Assert.True(item.IsEnabled);
        Assert.True(children[^2].IsSeparator);
        Assert.Equal(
            "Anyone can give a device the same name. When this is off, a device recognised by its name only locks the PC.",
            item.ToolTip);

        item.Invoke();

        Assert.True(_settings.Settings.UnlockWithDevicesFollowedByName);
        Assert.True(Submenu("Unlock Settings", "Unlock with Devices Recognised by Name").IsChecked);
        Assert.Contains("\"UnlockWithDevicesFollowedByName\": true", File.ReadAllText(Path.Combine(_dir, "settings.json")));

        Submenu("Unlock Settings", "Unlock with Devices Recognised by Name").Invoke(); // and back

        Assert.False(_settings.Settings.UnlockWithDevicesFollowedByName);
    }

    [Fact]
    public void LockSettings_AnyOrAll()
    {
        Assert.True(Submenu("Lock Settings", "All").IsChecked);

        Submenu("Lock Settings", "Any").Invoke();

        Assert.Equal(LockDeviceLogic.AnyAway, _settings.Settings.LockDeviceLogic);

        Submenu("Lock Settings", "All").Invoke(); // and back

        Assert.Equal(LockDeviceLogic.AllAway, _settings.Settings.LockDeviceLogic);
    }

    [Fact]
    public void Thresholds_RunFromCloserToFarther_LikeTheMac()
    {
        var unlock = Menu("Unlock Settings").Children.Where(i => !i.IsSeparator).Select(i => i.Text).ToList();
        var lockItems = Menu("Lock Settings").Children.Where(i => !i.IsSeparator).Select(i => i.Text).ToList();
        var levels = Enumerable.Range(0, 14).Select(i => $"{-30 - 5 * i} dBm");

        Assert.Equal(["Any", "All", "Disable", "⬆Closer", .. levels, "⬇Farther", "Unlock with Devices Recognised by Name"], unlock);
        Assert.Equal(["Any", "All", "⬆Closer", .. levels, "⬇Farther", "Disable"], lockItems);
        Assert.False(Submenu("Unlock Settings", "⬆Closer").IsEnabled); // labels only
    }

    [Fact]
    public void UnlockThreshold_IsCheckedAndChangeable()
    {
        Assert.True(Submenu("Unlock Settings", "-60 dBm").IsChecked);

        Submenu("Unlock Settings", "-70 dBm").Invoke();

        Assert.Equal(-70, _settings.Settings.UnlockRssiThreshold);
        Assert.True(Submenu("Unlock Settings", "-70 dBm").IsChecked);
        Assert.False(Submenu("Unlock Settings", "-60 dBm").IsChecked);
    }

    [Fact]
    public void Thresholds_ThatWouldCrossTheOtherOne_AreDisabled()
    {
        // Defaults: unlock -60, lock -80. Unlock may not be weaker than lock, and lock not stronger than unlock.
        Assert.False(Submenu("Unlock Settings", "-85 dBm").IsEnabled);
        Assert.True(Submenu("Unlock Settings", "-80 dBm").IsEnabled);
        Assert.False(Submenu("Lock Settings", "-55 dBm").IsEnabled);
        Assert.True(Submenu("Lock Settings", "-60 dBm").IsEnabled);
    }

    [Fact]
    public void LockThreshold_ChangeReachesTheMonitor()
    {
        Submenu("Lock Settings", "-65 dBm").Invoke();
        MonitorViaMenu("Simulated Watch"); // -67 dBm: now weaker than the lock threshold

        RunSeconds(8);

        Assert.Equal(-65, _settings.Settings.LockRssiThreshold);
        Assert.Equal(TrayIconState.Away, _tray.Status.IconState);
    }

    [Fact]
    public void UnlockDisabled_IsChecked_AndPickingAThresholdReenables()
    {
        Submenu("Unlock Settings", "Disable").Invoke();

        Assert.False(_settings.Settings.UnlockEnabled);
        Assert.True(Submenu("Unlock Settings", "Disable").IsChecked);
        Assert.False(Submenu("Unlock Settings", "-60 dBm").IsChecked);

        Submenu("Unlock Settings", "-55 dBm").Invoke();

        Assert.True(_settings.Settings.UnlockEnabled);
        Assert.Equal(-55, _settings.Settings.UnlockRssiThreshold);
    }

    [Fact]
    public void LockDisabled_StopsAutomaticLocking()
    {
        Submenu("Lock Settings", "Disable").Invoke();
        MonitorViaMenu("Simulated Tag");

        RunSeconds(20);

        Assert.False(_settings.Settings.LockEnabled);
        Assert.True(Submenu("Lock Settings", "Disable").IsChecked);
        Assert.DoesNotContain(_tray.BuildMenu(), i => i.Text.StartsWith("Last lock"));
    }

    // ----- Timing and other options -----

    [Fact]
    public void DelayToLock()
    {
        Assert.True(Submenu("Delay to Lock", "5 seconds").IsChecked);
        Assert.Equal(["2 seconds", "5 seconds", "15 seconds", "30 seconds", "1 minute", "2 minutes", "5 minutes"],
            Menu("Delay to Lock").Children.Select(i => i.Text));

        Submenu("Delay to Lock", "15 seconds").Invoke();

        Assert.Equal(15000, _settings.Settings.DelayToLock);
        Assert.True(Submenu("Delay to Lock", "15 seconds").IsChecked);
    }

    [Fact]
    public void NoSignalTimeout_DoNotLockAndDurations()
    {
        Assert.Equal(["Do Not Lock", "30 seconds", "1 minute", "2 minutes", "5 minutes", "10 minutes"],
            Menu("No-Signal Timeout").Children.Select(i => i.Text));
        Assert.True(Submenu("No-Signal Timeout", "1 minute").IsChecked);

        Submenu("No-Signal Timeout", "Do Not Lock").Invoke();
        Assert.False(_settings.Settings.LockOnSignalLoss);
        Assert.True(Submenu("No-Signal Timeout", "Do Not Lock").IsChecked);
        Assert.False(Submenu("No-Signal Timeout", "1 minute").IsChecked);

        Submenu("No-Signal Timeout", "2 minutes").Invoke();
        Assert.True(_settings.Settings.LockOnSignalLoss);
        Assert.Equal(120000, _settings.Settings.SignalTimeout);
    }

    [Fact]
    public void PreventLockingWhileInUse_Toggles()
    {
        Menu("Prevent Locking While PC Is in Use").Invoke();

        Assert.True(_settings.Settings.PreventLockWhileActive);
        Assert.True(Menu("Prevent Locking While PC Is in Use").IsChecked);
    }

    [Fact]
    public void WhenAway_ChoosesTheUnlockStrategy()
    {
        Assert.True(Submenu("When Away", "Lock the PC").IsChecked);

        Submenu("When Away", "Turn Off the Display Only").Invoke();

        Assert.Equal(UnlockStrategy.BlankScreen, _settings.Settings.UnlockStrategy);
        Assert.True(Submenu("When Away", "Turn Off the Display Only").IsChecked);

        Submenu("When Away", "Lock the PC").Invoke(); // and back

        Assert.Equal(UnlockStrategy.LockWorkstation, _settings.Settings.UnlockStrategy);
    }

    [Fact]
    public void LaunchAtLogin_Toggles()
    {
        Assert.False(Menu("Launch at Login").IsChecked);

        Menu("Launch at Login").Invoke();

        Assert.True(_launch.IsEnabled);
        Assert.True(Menu("Launch at Login").IsChecked);
    }

    [Fact]
    public void SaveFailure_IsShownInTheMenu()
    {
        Directory.CreateDirectory(_dir);
        var blocker = Path.Combine(_dir, "settings.json");
        Directory.CreateDirectory(blocker); // a folder where the file should be: saving fails

        Submenu("Delay to Lock", "30 seconds").Invoke();

        Assert.Equal(30000, _settings.Settings.DelayToLock); // still applied for this session
        Assert.Contains(_tray.BuildMenu(), i => i.Text.StartsWith("Could not save settings") && !i.IsEnabled);
    }

    private bool ShowsASaveError() => _tray.BuildMenu().Any(i => i.Key == "save-error");

    [Fact]
    public void SaveFailure_GoesAway_OnceASettingIsSaved()
    {
        var blocker = Path.Combine(_dir, "settings.json");
        Directory.CreateDirectory(blocker);
        Submenu("Delay to Lock", "30 seconds").Invoke();
        Assert.True(ShowsASaveError());

        Directory.Delete(blocker);
        Submenu("Delay to Lock", "15 seconds").Invoke();

        Assert.False(ShowsASaveError());
    }

    [Fact]
    public void LaunchAtLogin_Failure_IsShownInTheMenu_UntilItWorks()
    {
        _launch.Failure = new UnauthorizedAccessException("Access to the registry key is denied.");

        Menu("Launch at Login").Invoke();

        Assert.False(_launch.IsEnabled);
        Assert.Contains(_tray.BuildMenu(), i => i.Key == "save-error" && i.Text.Contains("Access to the registry key is denied."));

        _launch.Failure = null;
        Menu("Launch at Login").Invoke();

        Assert.True(_launch.IsEnabled);
        Assert.False(ShowsASaveError());
    }

    // ----- Phase 9: options and menu details from the macOS menu -----

    [Fact]
    public void AnyOrAll_AreDisabled_UntilTwoDevicesAreMonitored()
    {
        Assert.False(Submenu("Unlock Settings", "Any").IsEnabled);
        Assert.False(Submenu("Lock Settings", "All").IsEnabled);

        MonitorViaMenu("Simulated Phone");
        Assert.False(Submenu("Unlock Settings", "All").IsEnabled);

        MonitorViaMenu("Simulated Watch");
        Assert.True(Submenu("Unlock Settings", "Any").IsEnabled);
        Assert.True(Submenu("Lock Settings", "All").IsEnabled);
    }

    [Fact]
    public void DoNotLock_ExplainsItsTradeoff()
    {
        Assert.Equal(
            "Missing advertisements only update device status. Sustained weak signals can still trigger distance-based locking.",
            Submenu("No-Signal Timeout", "Do Not Lock").ToolTip);
        Assert.Equal("", Submenu("No-Signal Timeout", "1 minute").ToolTip);
    }

    [Fact]
    public void MinimumRssi_OffersNoMinimumAndLevels()
    {
        var levels = Enumerable.Range(0, 12).Select(i => $"{-40 - 5 * i} dBm");

        Assert.Equal(["No Minimum", .. levels], Menu("Minimum RSSI").Children.Select(i => i.Text));
        Assert.True(Submenu("Minimum RSSI", "No Minimum").IsChecked); // set by the fixture

        Submenu("Minimum RSSI", "-70 dBm").Invoke();

        Assert.Equal(-70, _settings.Settings.MinimumRssi);
        Assert.True(Submenu("Minimum RSSI", "-70 dBm").IsChecked);
        Assert.False(Submenu("Minimum RSSI", "No Minimum").IsChecked);

        Submenu("Minimum RSSI", "No Minimum").Invoke(); // and back

        Assert.Null(_settings.Settings.MinimumRssi);
    }

    [Fact]
    public void Devices_WeakerThanTheMinimum_AreLeftOut_UnlessMonitored()
    {
        MonitorViaMenu("Simulated Tag"); // -81 dBm
        Submenu("Minimum RSSI", "-60 dBm").Invoke();

        var texts = DeviceItems().Select(d => d.Text).ToList();

        Assert.Contains("Simulated Phone  -52 dBm", texts);   // strong enough
        Assert.DoesNotContain(texts, t => t.StartsWith("Simulated Watch")); // -67: left out
        Assert.Contains("Simulated Tag  -81 dBm", texts);     // weak, but monitored
    }

    [Fact]
    public void LockOptions_Toggle()
    {
        foreach (var (text, read) in new (string, Func<Settings, bool>)[]
                 {
                     ("Pause Media While Locked", s => s.PauseMediaWhileLocked),
                     ("Use Screensaver to Lock", s => s.UseScreensaverToLock),
                     ("Turn Off Screen on Lock", s => s.TurnOffScreenOnLock),
                 })
        {
            Assert.False(Menu(text).IsChecked);

            Menu(text).Invoke();

            Assert.True(read(_settings.Settings), text);
            Assert.True(Menu(text).IsChecked, text);
        }
    }

    [Fact]
    public void LockOptions_AreDisabled_WhenOnlyTurningOffTheDisplay()
    {
        Submenu("When Away", "Turn Off the Display Only").Invoke();

        Assert.False(Menu("Use Screensaver to Lock").IsEnabled);
        Assert.False(Menu("Turn Off Screen on Lock").IsEnabled);
        Assert.True(Menu("Pause Media While Locked").IsEnabled);
    }

    [Fact]
    public void TurnOffScreenOnLock_IsDisabled_WhileTheScreensaverLocks()
    {
        Menu("Use Screensaver to Lock").Invoke();

        Assert.False(Menu("Turn Off Screen on Lock").IsEnabled);
    }

    // ----- Updates (macOS Updates submenu) -----

    [Fact]
    public void Updates_AfterMinimumRssi_WhenChecksAreEnabled()
    {
        UseUpdates();

        var texts = _tray.BuildMenu().Where(i => !i.IsSeparator).Select(i => i.Text).ToList();

        Assert.Equal(texts.IndexOf("Minimum RSSI") + 1, texts.IndexOf("Updates"));
        Assert.Equal(["Automatically Check for Updates", "Check for Updates…"], Menu("Updates").Children.Select(i => i.Text));
        Assert.True(Submenu("Updates", "Automatically Check for Updates").IsChecked);
    }

    [Fact]
    public void Updates_HiddenWhileChecksAreSwitchedOff()
    {
        UseUpdates(enabled: false);

        Assert.DoesNotContain(_tray.BuildMenu(), i => i.Text.StartsWith("Updates"));
    }

    [Fact]
    public void AutomaticallyCheckForUpdates_Toggles()
    {
        UseUpdates();

        Submenu("Updates", "Automatically Check for Updates").Invoke();

        Assert.False(_settings.Settings.AutoCheckUpdates);
        Assert.False(Submenu("Updates", "Automatically Check for Updates").IsChecked);
    }

    [Fact]
    public async Task CheckForUpdates_ShowsTheResultAndMarksTheMenu()
    {
        UseUpdates();
        UpdateCheckResult? shown = null;
        _host.Setup(h => h.ShowUpdateResult(It.IsAny<UpdateCheckResult>())).Callback<UpdateCheckResult>(r => shown = r);

        await _tray.CheckForUpdatesAsync();

        Assert.Equal(UpdateCheckStatus.Available, shown?.Status);
        Assert.Equal("v1.3.0", shown?.Version);
        Assert.Contains(_tray.BuildMenu(), i => i.Text == "Updates (Available)");
    }

    [Fact]
    public async Task CheckForUpdates_WhenTheResultCantBeSaved_ShowsAFailure()
    {
        UseUpdates();
        Directory.CreateDirectory(Path.Combine(_dir, "settings.json")); // saving fails
        UpdateCheckResult? shown = null;
        _host.Setup(h => h.ShowUpdateResult(It.IsAny<UpdateCheckResult>())).Callback<UpdateCheckResult>(r => shown = r);

        await _tray.CheckForUpdatesAsync();

        Assert.Equal(UpdateCheckStatus.Failed, shown?.Status);
        Assert.False(string.IsNullOrEmpty(shown?.Error));
    }

    [Fact]
    public void CheckForUpdates_FromTheMenu_RunsTheCheck()
    {
        UseUpdates(release: "v1.2.0");

        Submenu("Updates", "Check for Updates…").Invoke();

        _host.Verify(h => h.ShowUpdateResult(It.Is<UpdateCheckResult>(r => r.Status == UpdateCheckStatus.UpToDate)), Times.Once());
        Assert.Contains(_tray.BuildMenu(), i => i.Text == "Updates");
    }

    [Fact]
    public void Menu_UsesTheLanguageItIsGiven()
    {
        var german = new ResourceStrings(System.Globalization.CultureInfo.GetCultureInfo("de-DE"));
        var tray = new TrayMenuViewModel(_ble, _devices, _settings, _monitor, _automation, _launch, _host.Object, german, _updates, _unlockSupport.Object);

        var texts = tray.BuildMenu().Select(i => i.Text).ToList();

        Assert.Contains(german[Text.LockNow], texts);
        Assert.NotEqual(TestStrings.English[Text.LockNow], german[Text.LockNow]);
    }

    [Fact]
    public void Constructor_RejectsNullArguments()
    {
        Assert.Throws<ArgumentNullException>(() =>
            new TrayMenuViewModel(null!, _devices, _settings, _monitor, _automation, _launch, _host.Object, TestStrings.English, _updates, _unlockSupport.Object));
        Assert.Throws<ArgumentNullException>(() =>
            new TrayMenuViewModel(_ble, _devices, _settings, _monitor, _automation, _launch, null!, TestStrings.English, _updates, _unlockSupport.Object));
        Assert.Throws<ArgumentNullException>(() =>
            new TrayMenuViewModel(_ble, _devices, _settings, _monitor, _automation, _launch, _host.Object, null!, _updates, _unlockSupport.Object));
        Assert.Throws<ArgumentNullException>(() =>
            new TrayMenuViewModel(_ble, _devices, _settings, _monitor, _automation, _launch, _host.Object, TestStrings.English, null!, _unlockSupport.Object));
        Assert.Throws<ArgumentNullException>(() =>
            new TrayMenuViewModel(_ble, _devices, _settings, _monitor, _automation, _launch, _host.Object, TestStrings.English, _updates, null!));
    }
}
