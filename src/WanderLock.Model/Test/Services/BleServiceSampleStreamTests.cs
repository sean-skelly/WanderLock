namespace WanderLock.Test.Services;

/// <summary>
/// Tests for the RSSI sample stream and monitored-set notifications that feed the proximity engine.
/// </summary>
public class BleServiceSampleStreamTests
{
    private readonly BleService _ble = new(new SimulatedAdvertisementSource(), NoLog.Instance);
    private readonly List<RssiSample> _samples = [];
    private readonly List<HashSet<Guid>> _monitoredSets = []; // what the listener reads at each change

    public BleServiceSampleStreamTests() =>
        _ble.Listen(_samples.Add, () => _monitoredSets.Add(_ble.GetMonitoredUuids()));

    private static readonly Guid SimulatedPhone = BleService.CreateDeviceGuid("00:11:22:33:44:55");
    private static readonly Guid SimulatedTag = BleService.CreateDeviceGuid("12:34:56:78:9A:BC");

    [Fact]
    public void SettingMonitoredDevices_ReportsAChangeOnlyWhenTheSetChanges()
    {
        // The settings are applied after each change of any setting, mostly with the same devices.
        var id = Guid.NewGuid();
        var other = Guid.NewGuid();

        _ble.SetMonitoredDevices([id]);
        _ble.SetMonitoredDevices([id]);
        Assert.Single(_monitoredSets);

        _ble.SetMonitoredDevices([other]); // as many as before, but another device
        Assert.Equal(2, _monitoredSets.Count);

        _ble.SetMonitoredDevices([]);
        _ble.SetMonitoredDevices([]);
        Assert.Equal(3, _monitoredSets.Count);
    }

    [Fact]
    public void MonitoredDevicesChanged_ListenerCanReadTheNewSet()
    {
        var id = Guid.NewGuid();

        _ble.SetMonitoredDevices([id]);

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
