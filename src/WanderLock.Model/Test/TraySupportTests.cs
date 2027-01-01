namespace WanderLock.Test;

/// <summary>
/// Model support for the tray menu: the Disabled lock/unlock options, settings copies, nearby devices.
/// </summary>
public class TraySupportTests
{
    // ----- Settings -----

    [Fact]
    public void LockAndUnlock_AreEnabledByDefault() // LOCK-1
    {
        var settings = new Settings();

        Assert.True(settings.LockWhenAway);
        Assert.True(settings.UnlockWhenBack);
    }

    [Fact]
    public void Clone_IsIndependent()
    {
        var original = new Settings { AwayAfter = 15000, LockWhenAway = false };
        original.MonitoredDevices.Add(Guid.NewGuid());

        var copy = original.Clone();
        copy.AwayAfter = 2000;
        copy.MonitoredDevices.Clear();

        Assert.Equal(15000, original.AwayAfter);
        Assert.False(copy.LockWhenAway);
        Assert.Single(original.MonitoredDevices);
    }

    // ----- Engine -----

    private static (ProximityMonitor Monitor, ProximityAutomationEngine Engine, RecordingWorkstation Workstation, Func<TimeSpan> Advance)
        CreateEngine(Settings settings)
    {
        var now = TimeSpan.FromSeconds(1000);
        var monitor = new ProximityMonitor(() => now, settings);
        var workstation = new RecordingWorkstation();
        var engine = new ProximityAutomationEngine(monitor, Mock.Of<IIdleTimeSource>(i => i.GetIdleTime() == TimeSpan.FromHours(1)), workstation, settings, AutomationReactions.None);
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
    public void LockDisabled_NeverLocks() // LOCK-1
    {
        var (monitor, engine, workstation, advance) = CreateEngine(new Settings { AwayAfter = 5_000, LockWhenAway = false });
        var phone = Guid.NewGuid();
        monitor.SetMonitoredDevices([phone]);

        Samples(monitor, engine, advance, phone, -90, 20);
        for (var i = 0; i < 120; i++) { advance(); engine.Tick(); }

        Assert.Empty(workstation.Actions);
    }

    [Fact]
    public void ReenablingLock_LocksOnTheNextAwayEvidence()
    {
        var settings = new Settings { AwayAfter = 5_000, LockWhenAway = false };
        var (monitor, engine, workstation, advance) = CreateEngine(settings);
        var phone = Guid.NewGuid();
        monitor.SetMonitoredDevices([phone]);
        Samples(monitor, engine, advance, phone, -55, 3);

        engine.Configure(new Settings { AwayAfter = 5_000 });
        Samples(monitor, engine, advance, phone, -90, 10);

        Assert.Equal(["lock"], workstation.Actions);
    }

    [Fact]
    public void WithoutWakeTheDisplay_TheDisplayStaysOff() // LOCK-19
    {
        var (monitor, engine, workstation, advance) = CreateEngine(
            new Settings { AwayAfter = 5_000, LockWhenAway = false, TurnOffDisplayWhenAway = true, WakeDisplayWhenBack = false });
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
        var ble = new BleService(new SimulatedAdvertisementSource(), NoLog.Instance);
        ble.StartWatching();
        ble.SetMonitoredDevices([BleService.CreateDeviceGuid("12:34:56:78:9A:BC")]);

        var devices = ble.GetNearbyDevices();

        Assert.Equal(["Simulated Phone", "Simulated Watch", "Simulated Tag"], devices.Select(d => d.Name));
        Assert.True(devices[2].IsMonitored);
    }

    [Fact]
    public void GetNearbyDevices_Real_ReturnsRecentDevicesWithoutWaiting()
    {
        var now = TimeSpan.FromSeconds(1000);
        var source = new FakeAdvertisementSource();
        var ble = new BleService(source, NoLog.Instance, () => now);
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
        var ble = new BleService(source, NoLog.Instance, () => now);
        source.Advertise(0x001122334455, -60, "Pixel");
        source.Advertise(0x123456789ABC, -70);
        now += TimeSpan.FromHours(1);

        Assert.Equal("Pixel", ble.GetDeviceName(BleService.CreateDeviceGuid("00:11:22:33:44:55")));
        Assert.Equal("12:34:56:78:9A:BC", ble.GetDeviceName(BleService.CreateDeviceGuid("12:34:56:78:9A:BC")));
        Assert.Null(ble.GetDeviceName(Guid.NewGuid()));
    }

    [Fact]
    public void GetDeviceName_Simulated()
    {
        var ble = new BleService(new SimulatedAdvertisementSource(), NoLog.Instance);
        ble.StartWatching();

        Assert.Equal("Simulated Watch", ble.GetDeviceName(BleService.CreateDeviceGuid("AA:BB:CC:DD:EE:FF")));
    }
}
