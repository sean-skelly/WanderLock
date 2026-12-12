using BLEUnlockWin.Model.Services;
using Xunit;

namespace BLEUnlockWin.Tests.Model.Services;

/// <summary>
/// Tests for the RSSI sample stream and monitored-set notifications that feed the proximity engine.
/// </summary>
public class BleServiceSampleStreamTests
{
    private readonly BleService _ble = new(TimeSpan.Zero);
    private readonly List<RssiSample> _samples = new();
    private int _monitoredChanges;

    public BleServiceSampleStreamTests()
    {
        _ble.RssiSampleReceived += (_, sample) => _samples.Add(sample);
        _ble.MonitoredDevicesChanged += (_, _) => _monitoredChanges++;
    }

    private Guid SimulatedPhone => _ble.CreateDeviceGuid("00:11:22:33:44:55");
    private Guid SimulatedTag => _ble.CreateDeviceGuid("12:34:56:78:9A:BC");

    [Fact]
    public void AddingAndRemovingMonitoredDevices_RaisesChangeOnlyWhenTheSetChanges()
    {
        var id = Guid.NewGuid();

        _ble.AddMonitoredDevice(id);
        _ble.AddMonitoredDevice(id);
        Assert.Equal(1, _monitoredChanges);

        _ble.RemoveMonitoredDevice(id);
        _ble.RemoveMonitoredDevice(id);
        Assert.Equal(2, _monitoredChanges);
    }

    [Fact]
    public void ToggleMonitoring_RaisesChange()
    {
        _ble.ToggleMonitoring(Guid.NewGuid());

        Assert.Equal(1, _monitoredChanges);
    }

    [Fact]
    public void MonitoredDevicesChanged_HandlerCanReadTheNewSet()
    {
        var id = Guid.NewGuid();
        HashSet<Guid>? seen = null;
        _ble.MonitoredDevicesChanged += (_, _) => seen = _ble.GetMonitoredUuids();

        _ble.AddMonitoredDevice(id);

        Assert.Equal(new[] { id }, seen);
    }

    [Fact]
    public void EmitSimulatedSamples_SendsFixedRssiForMonitoredSimulatedDevices()
    {
        _ble.AddMonitoredDevice(SimulatedPhone);
        _ble.AddMonitoredDevice(SimulatedTag);

        _ble.EmitSimulatedSamples();

        Assert.Equal(2, _samples.Count);
        Assert.Contains(new RssiSample(SimulatedPhone, -52), _samples);
        Assert.Contains(new RssiSample(SimulatedTag, -81), _samples);
    }

    [Fact]
    public void EmitSimulatedSamples_SkipsUnmonitoredAndUnknownDevices()
    {
        _ble.AddMonitoredDevice(Guid.NewGuid()); // monitored, but not a simulated device

        _ble.EmitSimulatedSamples();

        Assert.Empty(_samples);
    }
}
