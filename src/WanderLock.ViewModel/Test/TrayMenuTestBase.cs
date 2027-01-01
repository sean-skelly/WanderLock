namespace WanderLock.ViewModel.Test;

/// <summary>
/// What the tests of the tray menu's parts share: the whole menu over simulated devices, put together as in the app, and
/// ways to find and click its entries.
/// </summary>
public abstract class TrayMenuTestBase : IDisposable
{
    private protected readonly InMemorySettingsStore _store = new();
    private protected TimeSpan _now = TimeSpan.FromSeconds(1000);
    private protected readonly DateTime _wallClock = new(2026, 12, 12, 14, 32, 0);
    private protected readonly FakeLaunchAtLogin _launch = new();
    private protected readonly Mock<ITrayHost> _host = new();
    private protected readonly Mock<IUnlockSupport> _unlockSupport = new();
    private protected readonly Mock<IPasswordStore> _passwords = new();
    private protected BleService _ble = null!;
    private protected SettingsService _settings = null!;
    private protected DeviceViewModel _devices = null!;
    private protected ProximityMonitor _monitor = null!;
    private protected ProximityAutomationEngine _engine = null!;
    private protected AutomationViewModel _automation = null!;
    private protected TrayMenuViewModel _tray = null!;
    private SettingsBinding? _binding;
    private readonly Mock<IReleaseSource> _releases = new();
    private protected UpdateChecker _updates = null!;
    private protected RequestedUpdateCheck _updateCheck = null!;
    private protected UnlockSupportUpdate _supportUpdate = null!;

    protected TrayMenuTestBase() => Create(new BleService(new SimulatedAdvertisementSource(), NoLog.Instance));

    private protected void Create(BleService ble)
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
    private protected void UseUpdates(bool enabled = true, string release = "v1.3.0", string notes = "")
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
        GC.SuppressFinalize(this);
    }

    private protected sealed class FakeLaunchAtLogin : ILaunchAtLogin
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

    private protected static readonly Guid SimulatedPhone = BleService.CreateDeviceGuid("00:11:22:33:44:55");
    private protected static readonly Guid SimulatedWatch = BleService.CreateDeviceGuid("AA:BB:CC:DD:EE:FF");
    private protected static readonly Guid SimulatedTag = BleService.CreateDeviceGuid("12:34:56:78:9A:BC");

    /// <summary>The entry with this text, or with this name before a colon ("Away Below" finds "Away Below: -80 dBm").</summary>
    private protected static TrayMenuItem Find(IEnumerable<TrayMenuItem> items, string text) =>
        items.Single(i => i.Text == text || i.Text.StartsWith(text + ":"));

    private protected TrayMenuItem Menu(string text) => Find(_tray.BuildMenu(), text);

    private protected TrayMenuItem Submenu(string menu, string item) => Find(Menu(menu).Children, item);

    /// <summary>The Devices submenu below the pairing hint: the device list, or what is shown instead.</summary>
    private protected List<TrayMenuItem> DeviceItems() =>
        [.. Menu("Devices").Children.SkipWhile(i => i.Key != "separator-pair").Skip(1).TakeWhile(i => i.Key != "separator-minimum")];

    /// <summary>Monitor devices the way the app does: through the Devices submenu.</summary>
    private protected void MonitorViaMenu(string deviceText) =>
        DeviceItems().Single(i => i.Text.StartsWith(deviceText)).Invoke();

    private protected bool ShowsASaveError() => _tray.BuildMenu().Any(i => i.Key == "save-error");

    /// <summary>Unlock support is installed and a password is stored.</summary>
    private protected void SetUpUnlocking()
    {
        _unlockSupport.SetupGet(u => u.IsInstalled).Returns(true);
        _passwords.SetupGet(p => p.HasPassword).Returns(true);
    }

    /// <summary>Feed the monitor the way the host does: one simulated sample and one tick per second.</summary>
    private protected void RunSeconds(int seconds)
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
}
