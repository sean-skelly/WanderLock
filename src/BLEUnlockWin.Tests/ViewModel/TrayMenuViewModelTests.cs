using BLEUnlockWin.Model;
using BLEUnlockWin.Model.Proximity;
using BLEUnlockWin.Model.Services;
using BLEUnlockWin.Platform;
using BLEUnlockWin.ViewModel;
using Xunit;
using FakeAdvertisementSource = BLEUnlockWin.Tests.Model.Services.BleServiceAdvertisementTests.FakeAdvertisementSource;

namespace BLEUnlockWin.Tests.ViewModel;

/// <summary>
/// The tray menu, modelled on the macOS menu bar menu (AppDelegate.constructMenu).
/// </summary>
public class TrayMenuViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BLEUnlockWinTests", Guid.NewGuid().ToString("N"));
    private TimeSpan _now = TimeSpan.FromSeconds(1000);
    private readonly FakeLaunchAtLogin _launch = new();
    private readonly FakeTrayHost _host = new();
    private BleService _ble = null!;
    private SettingsService _settings = null!;
    private DeviceViewModel _devices = null!;
    private ProximityMonitor _monitor = null!;
    private ProximityAutomationEngine _engine = null!;
    private AutomationViewModel _automation = null!;
    private TrayMenuViewModel _tray = null!;

    public TrayMenuViewModelTests() => Create(new BleService(TimeSpan.Zero));

    private void Create(BleService ble)
    {
        _ble = ble;
        _settings = new SettingsService(Path.Combine(_dir, "settings.json"), _ble);
        _devices = new DeviceViewModel(_ble, _settings);
        _monitor = new ProximityMonitor(() => _now, _settings.Settings);
        var workstation = new DryRunWorkstation();
        _engine = new ProximityAutomationEngine(_monitor, new FixedIdle(), workstation, _settings.Settings);
        _automation = new AutomationViewModel(_monitor, _engine, workstation, _devices);
        _tray = new TrayMenuViewModel(_ble, _devices, _settings, _monitor, _engine, _automation, _launch, _host);
    }

    public void Dispose()
    {
        _devices.Dispose();
        _settings.Dispose();
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    private sealed class FixedIdle : IIdleTimeSource
    {
        public TimeSpan GetIdleTime() => TimeSpan.FromHours(1);
    }

    private sealed class FakeLaunchAtLogin : ILaunchAtLogin
    {
        public bool IsEnabled { get; private set; }
        public void SetEnabled(bool enabled) => IsEnabled = enabled;
    }

    private sealed class FakeTrayHost : ITrayHost
    {
        public readonly List<string> Calls = new();
        public void ShowStatusWindow() => Calls.Add("status");
        public void LockScreenNow() => Calls.Add("lock");
        public void ShowAbout() => Calls.Add("about");
        public void Quit() => Calls.Add("quit");
    }

    private Guid SimulatedPhone => _ble.CreateDeviceGuid("00:11:22:33:44:55");
    private Guid SimulatedWatch => _ble.CreateDeviceGuid("AA:BB:CC:DD:EE:FF");
    private Guid SimulatedTag => _ble.CreateDeviceGuid("12:34:56:78:9A:BC");

    private static TrayMenuItem Find(IEnumerable<TrayMenuItem> items, string text) =>
        items.Single(i => i.Text == text);

    private TrayMenuItem Menu(string text) => Find(_tray.BuildMenu(), text);

    private TrayMenuItem Submenu(string menu, string item) => Find(Menu(menu).Children, item);

    /// <summary>Monitor devices the way the app does: through the Devices submenu.</summary>
    private void MonitorViaMenu(string deviceText) =>
        Menu("Devices").Children.Single(i => i.Text.StartsWith(deviceText)).Invoke();

    /// <summary>Feed the monitor the way the host does: one simulated sample and one tick per second.</summary>
    private void RunSeconds(int seconds)
    {
        _monitor.SetMonitoredDevices(_ble.GetMonitoredUuids());
        _ble.RssiSampleReceived += Forward;
        for (var i = 0; i < seconds; i++)
        {
            _now += TimeSpan.FromSeconds(1);
            _ble.EmitSimulatedSamples();
            _engine.Tick();
        }
        _ble.RssiSampleReceived -= Forward;
        _automation.Refresh();
    }

    private void Forward(object? sender, RssiSample sample) => _monitor.OnSample(sample.Device, sample.Rssi);

    // ----- Top level -----

    [Fact]
    public void Menu_HasTheMacStructure()
    {
        var texts = _tray.BuildMenu().Where(i => !i.IsSeparator).Select(i => i.Text).ToList();

        Assert.Equal(
        [
            "No device monitored",
            "Dry run: locking is simulated",
            "Lock Screen Now",
            "Devices",
            "Unlock Settings",
            "Lock Settings",
            "Delay to Lock",
            "No-Signal Timeout",
            "Prevent Locking While PC Is in Use",
            "When Away",
            "Launch at Login",
            "Status Window…",
            "About BLE Unlock Win",
            "Quit",
        ], texts);
        Assert.False(_tray.BuildMenu()[0].IsEnabled); // the status line is information only
    }

    [Fact]
    public void HostActions_AreForwarded()
    {
        Menu("Lock Screen Now").Invoke();
        Menu("Status Window…").Invoke();
        Menu("About BLE Unlock Win").Invoke();
        Menu("Quit").Invoke();

        Assert.Equal(["lock", "status", "about", "quit"], _host.Calls);
    }

    // ----- Keys for live updates -----

    [Fact]
    public void Keys_AreUniqueAtEveryLevel()
    {
        MonitorViaMenu("Simulated Tag");
        _devices.SetMonitoring(Guid.NewGuid(), true); // also listed as "not detected"
        RunSeconds(8); // adds the last-action line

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
        _devices.SetMonitoring(unknown, true);

        var devices = Menu("Devices").Children;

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
        Assert.Equal("No device monitored", _tray.StatusText);
        Assert.Equal(TrayIconState.Idle, _tray.IconState);
    }

    [Fact]
    public void OneDevicePresent_ShowsItsNameAndSignal()
    {
        MonitorViaMenu("Simulated Phone");
        RunSeconds(3);

        Assert.Equal("Simulated Phone: -52 dBm · Present", _tray.StatusText);
        Assert.Equal(TrayIconState.Present, _tray.IconState);
    }

    [Fact]
    public void DeviceAway_ShowsAway()
    {
        MonitorViaMenu("Simulated Tag");
        RunSeconds(8);

        Assert.Equal("Simulated Tag: -81 dBm · Away", _tray.StatusText);
        Assert.Equal(TrayIconState.Away, _tray.IconState);
    }

    [Fact]
    public void SeveralDevices_ShowCountAndStrongest()
    {
        MonitorViaMenu("Simulated Phone");
        MonitorViaMenu("Simulated Watch");
        RunSeconds(3);

        Assert.Equal("2/2 devices detected, strongest -52 dBm · Present", _tray.StatusText);
    }

    [Fact]
    public void MonitoredDeviceNotNearby_IsNotDetected()
    {
        var unknown = Guid.NewGuid();
        _devices.SetMonitoring(unknown, true);

        Assert.StartsWith($"Device {unknown.ToString()[..8]}: not detected", _tray.StatusText);
    }

    [Fact]
    public void BluetoothUnavailable_IsPaused()
    {
        var source = new FakeAdvertisementSource { StartException = new InvalidOperationException("RadioNotAvailable") };
        Create(new BleService(TimeSpan.Zero, source, () => _now));
        _ble.StartWatching();

        Assert.Equal("Bluetooth unavailable: RadioNotAvailable", _tray.StatusText);
        Assert.Equal(TrayIconState.Paused, _tray.IconState);
        var devices = Menu("Devices").Children;
        Assert.Equal("Bluetooth unavailable: RadioNotAvailable", devices[0].Text);
        Assert.False(devices[0].IsEnabled);
    }

    [Fact]
    public void SuspendedMonitor_IsPaused()
    {
        MonitorViaMenu("Simulated Phone");
        RunSeconds(1);

        _engine.Suspend();

        Assert.Equal(TrayIconState.Paused, _tray.IconState);
    }

    [Fact]
    public void ToolTip_NamesTheAppAndFitsTheWindowsLimit()
    {
        for (var i = 0; i < 10; i++)
            _devices.SetMonitoring(Guid.NewGuid(), true);

        Assert.StartsWith("BLE Unlock Win\n", _tray.ToolTip);
        Assert.True(_tray.ToolTip.Length <= TrayMenuViewModel.MaxToolTipLength);
    }

    [Fact]
    public void LastAction_IsShownAfterTheDryRunLock()
    {
        _devices.Devices.Clear(); // name comes from BleService, not the status window's list
        MonitorViaMenu("Simulated Tag");
        RunSeconds(8);

        Assert.Contains(_tray.BuildMenu(), i => i.Text.StartsWith("Would lock the PC (away") && !i.IsEnabled);
    }

    // ----- Devices -----

    [Fact]
    public void Devices_ListsNearbyDevicesStrongestFirst_WithSignal()
    {
        var devices = Menu("Devices").Children;

        Assert.Equal(["Simulated Phone  -52 dBm", "Simulated Watch  -67 dBm", "Simulated Tag  -81 dBm"],
            devices.Select(d => d.Text));
        Assert.All(devices, d => Assert.False(d.IsChecked));
    }

    [Fact]
    public void Devices_ClickTogglesMonitoring_AndSaves()
    {
        MonitorViaMenu("Simulated Watch");

        Assert.True(_ble.IsMonitoring(SimulatedWatch));
        Assert.True(Menu("Devices").Children.Single(d => d.Text.StartsWith("Simulated Watch")).IsChecked);
        Assert.True(File.Exists(Path.Combine(_dir, "settings.json")));

        MonitorViaMenu("Simulated Watch");

        Assert.False(_ble.IsMonitoring(SimulatedWatch));
    }

    [Fact]
    public void Devices_MonitoredButNotNearby_AreListedFirst_AndCanBeRemoved()
    {
        var unknown = Guid.NewGuid();
        _devices.SetMonitoring(unknown, true);

        var first = Menu("Devices").Children[0];

        Assert.Equal($"Device {unknown.ToString()[..8]} (not detected)", first.Text);
        Assert.True(first.IsChecked);

        first.Invoke();
        Assert.False(_ble.IsMonitoring(unknown));
    }

    [Fact]
    public void Devices_NoneNearby_SaysScanning()
    {
        Create(new BleService(TimeSpan.Zero, new FakeAdvertisementSource(), () => _now));

        var only = Assert.Single(Menu("Devices").Children);

        Assert.Equal("Scanning…", only.Text);
        Assert.False(only.IsEnabled);
    }

    // ----- Unlock and lock settings -----

    [Fact]
    public void UnlockSettings_AnyOrAll()
    {
        Assert.True(Submenu("Unlock Settings", "Any Device").IsChecked);

        Submenu("Unlock Settings", "All Devices").Invoke();

        Assert.Equal(UnlockDeviceLogic.AllClose, _settings.Settings.UnlockDeviceLogic);
        Assert.True(Submenu("Unlock Settings", "All Devices").IsChecked);
        Assert.False(Submenu("Unlock Settings", "Any Device").IsChecked);
        Assert.Contains("\"UnlockDeviceLogic\": 1", File.ReadAllText(Path.Combine(_dir, "settings.json")));
    }

    [Fact]
    public void LockSettings_AnyOrAll()
    {
        Assert.True(Submenu("Lock Settings", "All Devices").IsChecked);

        Submenu("Lock Settings", "Any Device").Invoke();

        Assert.Equal(LockDeviceLogic.AnyAway, _settings.Settings.LockDeviceLogic);
    }

    [Fact]
    public void Thresholds_RunFromCloserToFarther_LikeTheMac()
    {
        var unlock = Menu("Unlock Settings").Children.Where(i => !i.IsSeparator).Select(i => i.Text).ToList();
        var lockItems = Menu("Lock Settings").Children.Where(i => !i.IsSeparator).Select(i => i.Text).ToList();
        var levels = Enumerable.Range(0, 14).Select(i => $"{-30 - 5 * i} dBm");

        Assert.Equal(["Any Device", "All Devices", "Disabled", "Closer", .. levels, "Farther"], unlock);
        Assert.Equal(["Any Device", "All Devices", "Closer", .. levels, "Farther", "Disabled"], lockItems);
        Assert.False(Submenu("Unlock Settings", "Closer").IsEnabled); // labels only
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
        Assert.Equal(TrayIconState.Away, _tray.IconState);
    }

    [Fact]
    public void UnlockDisabled_IsChecked_AndPickingAThresholdReenables()
    {
        Submenu("Unlock Settings", "Disabled").Invoke();

        Assert.False(_settings.Settings.UnlockEnabled);
        Assert.True(Submenu("Unlock Settings", "Disabled").IsChecked);
        Assert.False(Submenu("Unlock Settings", "-60 dBm").IsChecked);

        Submenu("Unlock Settings", "-55 dBm").Invoke();

        Assert.True(_settings.Settings.UnlockEnabled);
        Assert.Equal(-55, _settings.Settings.UnlockRssiThreshold);
    }

    [Fact]
    public void LockDisabled_StopsAutomaticLocking()
    {
        Submenu("Lock Settings", "Disabled").Invoke();
        MonitorViaMenu("Simulated Tag");

        RunSeconds(20);

        Assert.False(_settings.Settings.LockEnabled);
        Assert.True(Submenu("Lock Settings", "Disabled").IsChecked);
        Assert.DoesNotContain(_tray.BuildMenu(), i => i.Text.StartsWith("Would lock"));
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

    [Fact]
    public void Constructor_RejectsNullArguments()
    {
        Assert.Throws<ArgumentNullException>(() =>
            new TrayMenuViewModel(null!, _devices, _settings, _monitor, _engine, _automation, _launch, _host));
        Assert.Throws<ArgumentNullException>(() =>
            new TrayMenuViewModel(_ble, _devices, _settings, _monitor, _engine, _automation, _launch, null!));
    }
}
