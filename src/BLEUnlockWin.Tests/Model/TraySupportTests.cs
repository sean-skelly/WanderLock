using BLEUnlockWin.Model;
using BLEUnlockWin.Model.Proximity;
using BLEUnlockWin.Model.Services;
using BLEUnlockWin.Platform;
using Xunit;
using FakeAdvertisementSource = BLEUnlockWin.Tests.Model.Services.BleServiceAdvertisementTests.FakeAdvertisementSource;

namespace BLEUnlockWin.Tests.Model;

/// <summary>
/// Model support for the tray menu: the Disabled lock/unlock options, settings copies, nearby devices.
/// </summary>
public class TraySupportTests
{
    // ----- Settings -----

    [Fact]
    public void LockAndUnlock_AreEnabledByDefault()
    {
        var settings = new Settings();

        Assert.True(settings.LockEnabled);
        Assert.True(settings.UnlockEnabled);
    }

    [Fact]
    public void Clone_IsIndependent()
    {
        var original = new Settings { DelayToLock = 15000, LockEnabled = false };
        original.MonitoringUuids.Add(Guid.NewGuid());

        var copy = original.Clone();
        copy.DelayToLock = 2000;
        copy.MonitoringUuids.Clear();

        Assert.Equal(15000, original.DelayToLock);
        Assert.False(copy.LockEnabled);
        Assert.Single(original.MonitoringUuids);
    }

    [Fact]
    public void UpdateSettings_CopiesLockAndUnlockEnabled()
    {
        var path = Path.Combine(Path.GetTempPath(), "BLEUnlockWinTests", Guid.NewGuid().ToString("N"), "settings.json");
        using var service = new SettingsService(path, new BleService(TimeSpan.Zero));

        service.UpdateSettings(new Settings { LockEnabled = false, UnlockEnabled = false });

        Assert.False(service.Settings.LockEnabled);
        Assert.False(service.Settings.UnlockEnabled);
    }

    // ----- Engine -----

    private sealed class FakeWorkstation : IWorkstation
    {
        public readonly List<string> Actions = new();
        public bool IsLocked => false;
        public void Lock() => Actions.Add("lock");
        public void StartScreensaver() => Actions.Add("screensaver");
        public void TurnOffDisplay() => Actions.Add("off");
        public void WakeDisplay() => Actions.Add("wake");
    }

    private sealed class FixedIdle : IIdleTimeSource
    {
        public TimeSpan GetIdleTime() => TimeSpan.FromHours(1);
    }

    private static (ProximityMonitor Monitor, ProximityAutomationEngine Engine, FakeWorkstation Workstation, Func<TimeSpan> Advance)
        CreateEngine(Settings settings)
    {
        var now = TimeSpan.FromSeconds(1000);
        var monitor = new ProximityMonitor(() => now, settings);
        var workstation = new FakeWorkstation();
        var engine = new ProximityAutomationEngine(monitor, new FixedIdle(), workstation, settings);
        return (monitor, engine, workstation, () => now += TimeSpan.FromSeconds(1));
    }

    private static void Samples(ProximityMonitor monitor, ProximityAutomationEngine engine, Func<TimeSpan> advance, Guid device, int rssi, int seconds)
    {
        for (var i = 0; i < seconds; i++)
        {
            advance();
            monitor.OnSample(device, rssi);
            engine.Tick();
        }
    }

    [Fact]
    public void LockDisabled_NeverLocks()
    {
        var (monitor, engine, workstation, advance) = CreateEngine(new Settings { LockEnabled = false });
        var phone = Guid.NewGuid();
        monitor.SetMonitoredDevices([phone]);

        Samples(monitor, engine, advance, phone, -90, 20);
        for (var i = 0; i < 120; i++) { advance(); engine.Tick(); }

        Assert.Empty(workstation.Actions);
    }

    [Fact]
    public void ReenablingLock_LocksOnTheNextAwayEvidence()
    {
        var settings = new Settings { LockEnabled = false };
        var (monitor, engine, workstation, advance) = CreateEngine(settings);
        var phone = Guid.NewGuid();
        monitor.SetMonitoredDevices([phone]);
        Samples(monitor, engine, advance, phone, -55, 3);

        engine.Configure(new Settings());
        Samples(monitor, engine, advance, phone, -90, 10);

        Assert.Equal(["lock"], workstation.Actions);
    }

    [Fact]
    public void UnlockDisabled_LeavesTheBlankedScreenOff()
    {
        var (monitor, engine, workstation, advance) = CreateEngine(
            new Settings { UnlockStrategy = UnlockStrategy.BlankScreen, UnlockEnabled = false });
        var phone = Guid.NewGuid();
        monitor.SetMonitoredDevices([phone]);

        Samples(monitor, engine, advance, phone, -90, 10);
        Samples(monitor, engine, advance, phone, -55, 6);

        Assert.Equal(["off"], workstation.Actions);
    }

    // ----- Nearby devices -----

    [Fact]
    public void GetNearbyDevices_Simulated_ReturnsTheThreeDevicesStrongestFirst()
    {
        var ble = new BleService(TimeSpan.Zero);
        ble.AddMonitoredDevice(ble.CreateDeviceGuid("12:34:56:78:9A:BC"));

        var devices = ble.GetNearbyDevices();

        Assert.Equal(["Simulated Phone", "Simulated Watch", "Simulated Tag"], devices.Select(d => d.Name));
        Assert.True(devices[2].IsMonitored);
    }

    [Fact]
    public void GetNearbyDevices_Real_ReturnsRecentDevicesWithoutWaiting()
    {
        var now = TimeSpan.FromSeconds(1000);
        var source = new FakeAdvertisementSource();
        var ble = new BleService(TimeSpan.FromHours(1), source, () => now);
        source.Advertise(0x123456789ABC, -81);
        now += BleService.DiscoveryWindow + TimeSpan.FromSeconds(1);
        source.Advertise(0x001122334455, -60, "Pixel");

        var device = Assert.Single(ble.GetNearbyDevices());

        Assert.Equal("Pixel", device.Name);
    }

    [Fact]
    public void GetDeviceName_RemembersNamesOfDevicesNoLongerNearby()
    {
        var now = TimeSpan.FromSeconds(1000);
        var source = new FakeAdvertisementSource();
        var ble = new BleService(TimeSpan.Zero, source, () => now);
        source.Advertise(0x001122334455, -60, "Pixel");
        source.Advertise(0x123456789ABC, -70);
        now += TimeSpan.FromHours(1);

        Assert.Equal("Pixel", ble.GetDeviceName(ble.CreateDeviceGuid("00:11:22:33:44:55")));
        Assert.Equal("12:34:56:78:9A:BC", ble.GetDeviceName(ble.CreateDeviceGuid("12:34:56:78:9A:BC")));
        Assert.Null(ble.GetDeviceName(Guid.NewGuid()));
    }

    [Fact]
    public void GetDeviceName_Simulated()
    {
        var ble = new BleService(TimeSpan.Zero);

        Assert.Equal("Simulated Watch", ble.GetDeviceName(ble.CreateDeviceGuid("AA:BB:CC:DD:EE:FF")));
    }

    // ----- Launch at login -----

    [Fact]
    public void RegistryLaunchAtLogin_WritesAndRemovesTheRunValue()
    {
        var keyPath = $@"Software\BLEUnlockWin.Tests\{Guid.NewGuid():N}\Run";
        try
        {
            var launch = new RegistryLaunchAtLogin(@"""C:\Apps\BLEUnlockWin.exe""", keyPath, "BLEUnlockWin");
            Assert.False(launch.IsEnabled);

            launch.SetEnabled(true);
            Assert.True(launch.IsEnabled);
            using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(keyPath))
                Assert.Equal(@"""C:\Apps\BLEUnlockWin.exe""", key?.GetValue("BLEUnlockWin"));

            launch.SetEnabled(false);
            Assert.False(launch.IsEnabled);
            launch.SetEnabled(false); // removing twice is harmless
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\BLEUnlockWin.Tests", throwOnMissingSubKey: false);
        }
    }

    [Fact]
    public void RegistryLaunchAtLogin_DefaultCommandIsTheRunningExecutable()
    {
        Assert.Equal($"\"{Environment.ProcessPath}\"", RegistryLaunchAtLogin.CurrentExecutableCommand());
    }
}
