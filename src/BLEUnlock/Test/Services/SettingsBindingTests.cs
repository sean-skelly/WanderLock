namespace BLEUnlock.Test.Services;

/// <summary>
/// <see cref="SettingsBinding"/> applies the saved settings to Bluetooth and the automation engine at startup
/// and after every change, as the macOS AppDelegate applies its preferences.
/// </summary>
public sealed class SettingsBindingTests : IDisposable
{
    private static readonly byte[] Irk = Convert.FromHexString("ec0234a357c8ad05341010a60a397d9b");
    private const string Identity = "F0:99:B6:12:34:56";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BLEUnlockWinTests", Guid.NewGuid().ToString("N"));
    private string SettingsPath => Path.Combine(_dir, "settings.json");
    private readonly BleService _ble = new(new SimulatedAdvertisementSource(), NoLog.Instance);
    private readonly SettingsService _settings;

    public SettingsBindingTests() => _settings = new SettingsService(SettingsPath, new XorProtector(), NoLog.Instance);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void Constructor_RegistersSavedMonitoredAndPairedDevices()
    {
        var device = Guid.NewGuid();
        _settings.Change(s => s.MonitoredDevices.Add(device));
        _settings.AddPairedDevice(Identity, "Phone", Irk);

        using var binding = new SettingsBinding(_settings, _ble, TestEngine.Create(_settings.Settings));

        Assert.True(_ble.IsMonitoring(device));
        Assert.True(_ble.IsPaired(BleService.CreateDeviceGuid(Identity)));
    }

    [Fact]
    public void MonitoringChangedLater_ReachesBluetooth()
    {
        using var binding = new SettingsBinding(_settings, _ble, TestEngine.Create(_settings.Settings));
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();

        _settings.Change(s => s.MonitoredDevices.Add(first));
        Assert.Equal([first], _ble.GetMonitoredUuids());

        _settings.Change(s => s.MonitoredDevices = [second]);
        Assert.Equal([second], _ble.GetMonitoredUuids());

        _settings.Change(s => s.MonitoredDevices.Clear());
        Assert.Empty(_ble.GetMonitoredUuids());
    }

    [Fact]
    public void AnotherSettingsChange_DoesNotReportTheMonitoredDevicesAgain()
    {
        _settings.Change(s => s.MonitoredDevices.Add(Guid.NewGuid()));
        using var binding = new SettingsBinding(_settings, _ble, TestEngine.Create(_settings.Settings));
        var reported = 0;
        using var listening = _ble.Listen(_ => { }, () => reported++);

        _settings.Change(s => s.AwayRssiThreshold = -85);

        Assert.Equal(0, reported);
    }

    [Fact]
    public void PairedDeviceAddedLater_IsResolved()
    {
        using var binding = new SettingsBinding(_settings, _ble, TestEngine.Create(_settings.Settings));

        _settings.AddPairedDevice(Identity, "Phone", Irk);

        Assert.True(_ble.IsPaired(BleService.CreateDeviceGuid(Identity)));
    }

    [Fact]
    public void Dispose_StopsApplyingChanges()
    {
        var binding = new SettingsBinding(_settings, _ble, TestEngine.Create(_settings.Settings));
        binding.Dispose();

        _settings.AddPairedDevice(Identity, "Phone", Irk);

        Assert.False(_ble.IsPaired(BleService.CreateDeviceGuid(Identity)));
    }

    [Fact]
    public void Constructor_RejectsNullArguments()
    {
        var engine = TestEngine.Create(_settings.Settings);
        Assert.Throws<ArgumentNullException>(() => new SettingsBinding(null!, _ble, engine));
        Assert.Throws<ArgumentNullException>(() => new SettingsBinding(_settings, null!, engine));
        Assert.Throws<ArgumentNullException>(() => new SettingsBinding(_settings, _ble, null!));
    }

    [Fact]
    public void SettingsChange_ReconfiguresTheEngine()
    {
        // The simulated tag reads −81 dBm: away under the default −80 lock threshold, not under −85.
        var now = TimeSpan.FromSeconds(1000);
        var monitor = new ProximityMonitor(() => now, _settings.Settings);
        var workstation = new RecordingWorkstation();
        using var engine = new ProximityAutomationEngine(monitor, Mock.Of<IIdleTimeSource>(i => i.GetIdleTime() == TimeSpan.FromHours(1)), workstation, _settings.Settings, AutomationReactions.None);
        using var host = new ProximityAutomationHost(_ble, monitor, engine, TestSignalLog.For(monitor), Mock.Of<ISystemPowerEvents>(), NoLog.Instance);
        using var binding = new SettingsBinding(_settings, _ble, engine);
        _settings.Change(s => s.MonitoredDevices.Add(BleService.CreateDeviceGuid("12:34:56:78:9A:BC")));
        host.Start();

        _settings.Change(s => s.AwayRssiThreshold = -85);
        for (var i = 0; i < 30; i++)
        {
            now += TimeSpan.FromSeconds(1);
            host.Tick();
        }

        Assert.Empty(workstation.Actions);
    }
}
