namespace WanderLock.Test.Services;

/// <summary>
/// End-to-end tests of the simulated pipeline: BleService samples → monitor → engine → workstation.
/// </summary>
public sealed class ProximityAutomationHostTests : IDisposable
{
    private TimeSpan _now = TimeSpan.FromSeconds(1000);
    private readonly BleService _ble = new(new SimulatedAdvertisementSource(), NoLog.Instance);
    private readonly ProximityMonitor _monitor;
    private readonly ProximityAutomationEngine _engine;
    private readonly RecordingWorkstation _workstation = new();
    private readonly ProximityAutomationHost _host;

    public ProximityAutomationHostTests()
    {
        var settings = new Settings { AwayAfter = 5_000 }; // lock below −80 dBm
        _monitor = new ProximityMonitor(() => _now, settings);
        _engine = new ProximityAutomationEngine(_monitor, Mock.Of<IIdleTimeSource>(i => i.GetIdleTime() == TimeSpan.FromHours(1)), _workstation, settings, AutomationReactions.None);
        _host = new ProximityAutomationHost(_ble, _monitor, _engine, TestSignalLog.For(_monitor), Mock.Of<ISystemPowerEvents>(), NoLog.Instance);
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
    public void MonitoringTheWeakSimulatedTag_Locks() // LOCK-1
    {
        _ble.SetMonitoredDevices([SimulatedTag]);
        _host.Start();

        RunSeconds(4);
        Assert.Empty(_workstation.Actions);

        RunSeconds(2);

        Assert.Equal(["lock"], _workstation.Actions);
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

        Assert.Equal(["lock"], _workstation.Actions);
    }

    [Fact]
    public void Constructor_RejectsNullArguments()
    {
        var power = Mock.Of<ISystemPowerEvents>();
        var signal = TestSignalLog.For(_monitor);
        Assert.Throws<ArgumentNullException>(() => new ProximityAutomationHost(null!, _monitor, _engine, signal, power, NoLog.Instance));
        Assert.Throws<ArgumentNullException>(() => new ProximityAutomationHost(_ble, null!, _engine, signal, power, NoLog.Instance));
        Assert.Throws<ArgumentNullException>(() => new ProximityAutomationHost(_ble, _monitor, null!, signal, power, NoLog.Instance));
        Assert.Throws<ArgumentNullException>(() => new ProximityAutomationHost(_ble, _monitor, _engine, null!, power, NoLog.Instance));
        Assert.Throws<ArgumentNullException>(() => new ProximityAutomationHost(_ble, _monitor, _engine, signal, null!, NoLog.Instance));
    }
}
