using BLEUnlockWin.Model;
using BLEUnlockWin.Model.Bluetooth;
using BLEUnlockWin.Model.Proximity;
using BLEUnlockWin.Model.Services;
using BLEUnlockWin.Platform;
using Moq;
using Xunit;

namespace BLEUnlockWin.Tests.Model.Services;

/// <summary>
/// <see cref="SettingsBinding"/> applies the saved settings to Bluetooth and the automation engine at startup
/// and after every change, as the macOS AppDelegate applies its preferences.
/// </summary>
public class SettingsBindingTests : IDisposable
{
    private static readonly byte[] Irk = Convert.FromHexString("ec0234a357c8ad05341010a60a397d9b");
    private const string Identity = "F0:99:B6:12:34:56";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BLEUnlockWinTests", Guid.NewGuid().ToString("N"));
    private string SettingsPath => Path.Combine(_dir, "settings.json");
    private readonly BleService _ble = new(TimeSpan.Zero);
    private readonly SettingsService _settings;

    public SettingsBindingTests() => _settings = new SettingsService(SettingsPath, new XorProtector());

    public void Dispose()
    {
        _settings.Dispose();
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void Constructor_RegistersSavedMonitoredAndPairedDevices()
    {
        var device = Guid.NewGuid();
        _settings.AddMonitoredUuid(device);
        _settings.AddPairedDevice(Identity, "Phone", Irk);

        using var binding = new SettingsBinding(_settings, _ble);

        Assert.True(_ble.IsMonitoring(device));
        Assert.True(_ble.IsPaired(_ble.CreateDeviceGuid(Identity)));
    }

    [Fact]
    public void PairedDeviceAddedLater_IsResolved()
    {
        using var binding = new SettingsBinding(_settings, _ble);

        _settings.AddPairedDevice(Identity, "Phone", Irk);

        Assert.True(_ble.IsPaired(_ble.CreateDeviceGuid(Identity)));
    }

    [Fact]
    public void Dispose_StopsApplyingChanges()
    {
        var binding = new SettingsBinding(_settings, _ble);
        binding.Dispose();

        _settings.AddPairedDevice(Identity, "Phone", Irk);

        Assert.False(_ble.IsPaired(_ble.CreateDeviceGuid(Identity)));
    }

    [Fact]
    public void SettingsChange_ReconfiguresTheEngine()
    {
        // The simulated tag reads −81 dBm: away under the default −80 lock threshold, not under −85.
        var now = TimeSpan.FromSeconds(1000);
        var monitor = new ProximityMonitor(() => now, _settings.Settings);
        var workstation = new DryRunWorkstation();
        var actions = new List<string>();
        workstation.ActionSimulated += (_, a) => actions.Add(a);
        using var engine = new ProximityAutomationEngine(monitor, Mock.Of<IIdleTimeSource>(i => i.GetIdleTime() == TimeSpan.FromHours(1)), workstation, _settings.Settings);
        using var host = new ProximityAutomationHost(_ble, monitor, engine);
        using var binding = new SettingsBinding(_settings, _ble, engine);
        _ble.AddMonitoredDevice(_ble.CreateDeviceGuid("12:34:56:78:9A:BC"));
        host.Start();

        _settings.Change(s => s.LockRssiThreshold = -85);
        for (var i = 0; i < 30; i++)
        {
            now += TimeSpan.FromSeconds(1);
            host.Tick();
        }

        Assert.Empty(actions);
    }
}
