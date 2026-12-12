using BLEUnlockWin.Model;
using BLEUnlockWin.Model.Proximity;
using BLEUnlockWin.Model.Services;
using BLEUnlockWin.Platform;
using Xunit;

namespace BLEUnlockWin.Tests.Model.Services;

/// <summary>
/// End-to-end tests of the simulated pipeline: BleService samples → monitor → engine → dry-run workstation.
/// </summary>
public class ProximityAutomationHostTests : IDisposable
{
    private TimeSpan _now = TimeSpan.FromSeconds(1000);
    private readonly BleService _ble = new(TimeSpan.Zero);
    private readonly ProximityMonitor _monitor;
    private readonly ProximityAutomationEngine _engine;
    private readonly DryRunWorkstation _workstation = new();
    private readonly ProximityAutomationHost _host;
    private readonly List<string> _actions = new();

    public ProximityAutomationHostTests()
    {
        var settings = new Settings(); // macOS defaults: lock below −80 dBm after 5 s
        _monitor = new ProximityMonitor(() => _now, settings);
        _engine = new ProximityAutomationEngine(_monitor, new FixedIdle(), _workstation, settings);
        _host = new ProximityAutomationHost(_ble, _monitor, _engine);
        _workstation.ActionSimulated += (_, action) => _actions.Add(action);
    }

    public void Dispose() => _host.Dispose();

    private sealed class FixedIdle : IIdleTimeSource
    {
        public TimeSpan GetIdleTime() => TimeSpan.FromHours(1);
    }

    private Guid SimulatedPhone => _ble.CreateDeviceGuid("00:11:22:33:44:55");
    private Guid SimulatedTag => _ble.CreateDeviceGuid("12:34:56:78:9A:BC");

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
        _ble.AddMonitoredDevice(SimulatedPhone);

        _host.Start();

        Assert.Equal(new[] { SimulatedPhone }, _monitor.MonitoredDevices);
    }

    [Fact]
    public void MonitoredSetChangesAfterStart_ReachTheMonitor()
    {
        _host.Start();

        _ble.AddMonitoredDevice(SimulatedTag);

        Assert.Equal(new[] { SimulatedTag }, _monitor.MonitoredDevices);
    }

    [Fact]
    public void Tick_FeedsSimulatedSamplesToTheMonitor()
    {
        _ble.AddMonitoredDevice(SimulatedPhone);
        _host.Start();

        RunSeconds(1);

        Assert.Equal(-52, _monitor.BestRssi);
    }

    [Fact]
    public void MonitoringTheWeakSimulatedTag_LocksInDryRun()
    {
        _ble.AddMonitoredDevice(SimulatedTag);
        _host.Start();

        RunSeconds(4);
        Assert.Empty(_actions);

        RunSeconds(2);

        Assert.Equal(["Lock workstation"], _actions);
    }

    [Fact]
    public void MonitoringTheCloseSimulatedPhone_NeverLocks()
    {
        _ble.AddMonitoredDevice(SimulatedPhone);
        _host.Start();

        RunSeconds(120);

        Assert.Empty(_actions);
    }

    [Fact]
    public void Tick_BeforeStart_DoesNothing()
    {
        _ble.AddMonitoredDevice(SimulatedTag);

        RunSeconds(10);

        Assert.Empty(_monitor.MonitoredDevices);
        Assert.Empty(_actions);
    }

    [Fact]
    public void Dispose_StopsForwarding()
    {
        _host.Start();
        _host.Dispose();

        _ble.AddMonitoredDevice(SimulatedTag);
        RunSeconds(10);

        Assert.Empty(_monitor.MonitoredDevices);
    }

    [Fact]
    public void Start_Twice_IsHarmless()
    {
        _ble.AddMonitoredDevice(SimulatedTag);
        _host.Start();
        _host.Start();

        RunSeconds(10);

        Assert.Equal(["Lock workstation"], _actions);
    }

    [Fact]
    public void Constructor_RejectsNullArguments()
    {
        Assert.Throws<ArgumentNullException>(() => new ProximityAutomationHost(null!, _monitor, _engine));
        Assert.Throws<ArgumentNullException>(() => new ProximityAutomationHost(_ble, null!, _engine));
        Assert.Throws<ArgumentNullException>(() => new ProximityAutomationHost(_ble, _monitor, null!));
    }
}
