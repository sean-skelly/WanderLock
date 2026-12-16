namespace BLEUnlock.Test.Services;

/// <summary>
/// Tests for the RSSI sample stream and monitored-set notifications that feed the proximity engine.
/// </summary>
public class BleServiceSampleStreamTests
{
    private readonly BleService _ble = new();
    private readonly List<RssiSample> _samples = [];
    private readonly List<HashSet<Guid>> _monitoredSets = []; // what the listener reads at each change

    public BleServiceSampleStreamTests() =>
        _ble.Listen(_samples.Add, () => _monitoredSets.Add(_ble.GetMonitoredUuids()));

    private static readonly Guid SimulatedPhone = BleService.CreateDeviceGuid("00:11:22:33:44:55");
    private static readonly Guid SimulatedTag = BleService.CreateDeviceGuid("12:34:56:78:9A:BC");

    [Fact]
    public void AddingAndRemovingMonitoredDevices_ReportsAChangeOnlyWhenTheSetChanges()
    {
        var id = Guid.NewGuid();

        _ble.AddMonitoredDevice(id);
        _ble.AddMonitoredDevice(id);
        Assert.Single(_monitoredSets);

        _ble.RemoveMonitoredDevice(id);
        _ble.RemoveMonitoredDevice(id);
        Assert.Equal(2, _monitoredSets.Count);
    }

    [Fact]
    public void MonitoredDevicesChanged_ListenerCanReadTheNewSet()
    {
        var id = Guid.NewGuid();

        _ble.AddMonitoredDevice(id);

        Assert.Equal([id], Assert.Single(_monitoredSets));
    }

    [Fact]
    public void Tick_WhileScanning_SendsEverySimulatedDevicesFixedRssi()
    {
        _ble.StartWatching();
        _samples.Clear();

        _ble.Tick();

        Assert.Equal(3, _samples.Count);
        Assert.Contains(new RssiSample(SimulatedPhone, -52), _samples);
        Assert.Contains(new RssiSample(SimulatedTag, -81), _samples);
    }

    [Fact]
    public void Tick_BeforeScanning_SendsNothing()
    {
        _ble.Tick();

        Assert.Empty(_samples);
    }
}
