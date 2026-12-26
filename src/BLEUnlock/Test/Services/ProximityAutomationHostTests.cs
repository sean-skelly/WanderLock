namespace BLEUnlock.Test.Services;

/// <summary>
/// End-to-end tests of the simulated pipeline: BleService samples → monitor → engine → dry-run workstation.
/// </summary>
public sealed class ProximityAutomationHostTests : IDisposable
{
    private TimeSpan _now = TimeSpan.FromSeconds(1000);
    private readonly BleService _ble = new(new SimulatedAdvertisementSource());
    private readonly ProximityMonitor _monitor;
    private readonly ProximityAutomationEngine _engine;
    private readonly DryRunWorkstation _workstation = new(() => true);
    private readonly ProximityAutomationHost _host;

    public ProximityAutomationHostTests()
    {
        var settings = new Settings(); // macOS defaults: lock below −80 dBm after 5 s
        _monitor = new ProximityMonitor(() => _now, settings);
        _engine = new ProximityAutomationEngine(_monitor, Mock.Of<IIdleTimeSource>(i => i.GetIdleTime() == TimeSpan.FromHours(1)), _workstation, settings, AutomationReactions.None);
        _host = new ProximityAutomationHost(_ble, _monitor, _engine, Mock.Of<ISystemPowerEvents>());
    }

    public void Dispose() => _host.Dispose();

    private static readonly Guid SimulatedPhone = BleService.CreateDeviceGuid("00:11:22:33:44:55");
    private static readonly Guid SimulatedTag = BleService.CreateDeviceGuid("12:34:56:78:9A:BC");

    /// <summary>Run the host's 1 Hz tick for the given number of seconds.</summary>
    private void RunSeconds(int seconds)
    {
        for (var i = 0; i < seconds; i++)
        {
            _now += TimeSpan.FromSeconds(1);
            _host.Tick();
        }
    }

    [Fact]
    public void Start_CopiesTheMonitoredSet()
    {
        _ble.SetMonitoredDevices([SimulatedPhone]);

        _host.Start();

        Assert.Equal([SimulatedPhone], _monitor.MonitoredDevices);
    }

    [Fact]
    public void MonitoredSetChangesAfterStart_ReachTheMonitor()
    {
        _host.Start();

        _ble.SetMonitoredDevices([SimulatedTag]);

        Assert.Equal([SimulatedTag], _monitor.MonitoredDevices);
    }

    [Fact]
    public void Tick_FeedsSimulatedSamplesToTheMonitor()
    {
        _ble.SetMonitoredDevices([SimulatedPhone]);
        _host.Start();

        RunSeconds(1);

        Assert.Equal(-52, _monitor.BestRssi);
    }

    [Fact]
    public void MonitoringTheWeakSimulatedTag_LocksInDryRun()
    {
        _ble.SetMonitoredDevices([SimulatedTag]);
        _host.Start();

        RunSeconds(4);
        Assert.Empty(_workstation.Actions);

        RunSeconds(2);

        Assert.Equal(["Lock workstation"], _workstation.Actions);
    }

    [Fact]
    public void MonitoringTheCloseSimulatedPhone_NeverLocks()
    {
        _ble.SetMonitoredDevices([SimulatedPhone]);
        _host.Start();

        RunSeconds(120);

        Assert.Empty(_workstation.Actions);
    }

    [Fact]
    public void Tick_BeforeStart_DoesNothing()
    {
        _ble.SetMonitoredDevices([SimulatedTag]);

        RunSeconds(10);

        Assert.Empty(_monitor.MonitoredDevices);
        Assert.Empty(_workstation.Actions);
    }

    [Fact]
    public void Dispose_StopsForwarding()
    {
        _host.Start();
        _host.Dispose();

        _ble.SetMonitoredDevices([SimulatedTag]);
        RunSeconds(10);

        Assert.Empty(_monitor.MonitoredDevices);
    }

    [Fact]
    public void Start_Twice_IsHarmless()
    {
        _ble.SetMonitoredDevices([SimulatedTag]);
        _host.Start();
        _host.Start();

        RunSeconds(10);

        Assert.Equal(["Lock workstation"], _workstation.Actions);
    }

    [Fact]
    public void Constructor_RejectsNullArguments()
    {
        var power = Mock.Of<ISystemPowerEvents>();
        Assert.Throws<ArgumentNullException>(() => new ProximityAutomationHost(null!, _monitor, _engine, power));
        Assert.Throws<ArgumentNullException>(() => new ProximityAutomationHost(_ble, null!, _engine, power));
        Assert.Throws<ArgumentNullException>(() => new ProximityAutomationHost(_ble, _monitor, null!, power));
        Assert.Throws<ArgumentNullException>(() => new ProximityAutomationHost(_ble, _monitor, _engine, null!));
    }
}
