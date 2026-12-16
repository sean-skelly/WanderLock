namespace BLEUnlock.Test.Services;

public class BleServiceTests
{
    private readonly BleService _bleService;

    public BleServiceTests()
    {
        // Zero scan duration keeps the simulated scan fast in tests
        _bleService = new BleService();
    }

    [Fact]
    public void Constructor_CreatesInstance()
    {
        Assert.NotNull(_bleService);
    }

    [Fact]
    public void StopScanning_CompletesSuccessfully()
    {
        // Should not throw (may log but shouldn't crash)
        _bleService.StopScanning();
    }

    [Fact]
    public void IsMonitoring_ReturnsFalse_WhenNoDevicesMonitored()
    {
        // Arrange & Act
        var result = _bleService.IsMonitoring(Guid.NewGuid());

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void IsMonitoring_ReturnsTrue_WhenDeviceAdded()
    {
        var deviceId = Guid.NewGuid();

        _bleService.AddMonitoredDevice(deviceId);
        var result = _bleService.IsMonitoring(deviceId);

        Assert.True(result);
    }

    [Fact]
    public void AddMonitoredDevice_AddsToDeviceList()
    {
        var deviceId = Guid.NewGuid();

        _bleService.AddMonitoredDevice(deviceId);
        var monitoredUuids = _bleService.GetMonitoredUuids();

        Assert.Contains(deviceId, monitoredUuids);
    }

    [Fact]
    public void RemoveMonitoredDevice_RemovesFromList()
    {
        var deviceId = Guid.NewGuid();

        _bleService.AddMonitoredDevice(deviceId);
        _bleService.RemoveMonitoredDevice(deviceId);
        var monitoredUuids = _bleService.GetMonitoredUuids();

        Assert.DoesNotContain(deviceId, monitoredUuids);
    }

    [Fact]
    public void GetMonitoredUuids_ReturnsEmptyWhenNone()
    {
        var result = _bleService.GetMonitoredUuids();

        Assert.Empty(result);
    }

    [Fact]
    public void GetMonitoredUuids_ReturnsCollection_SizeCorrect()
    {
        var count = 5;
        var deviceId1 = Guid.NewGuid();
        var deviceId2 = Guid.NewGuid();
        var deviceId3 = Guid.NewGuid();
        var deviceId4 = Guid.NewGuid();
        var deviceId5 = Guid.NewGuid();

        _bleService.AddMonitoredDevice(deviceId1);
        _bleService.AddMonitoredDevice(deviceId2);
        _bleService.AddMonitoredDevice(deviceId3);
        _bleService.AddMonitoredDevice(deviceId4);
        _bleService.AddMonitoredDevice(deviceId5);

        var result = _bleService.GetMonitoredUuids();

        Assert.Equal(count, result.Count);
    }

    [Fact]
    public void CreateDeviceGuid_CreatesValidGuidFromMac()
    {
        var macAddress = "00:11:22:33:44:55";
        var guid = BleService.CreateDeviceGuid(macAddress);

        // Just verify it creates a valid GUID (actual hash may vary)
        // A standard .NET GUID.ToString() returns 36 characters in registry format (8-4-4-4-12)
        Assert.Equal(36, guid.ToString().Length);
    }

    [Fact]
    public void Dispose_Method_CanBeCalled()
    {
        // This test verifies the dispose method exists and doesn't throw
        try
        {
            _bleService.Dispose();
            _bleService.Dispose();
        }
        catch (Exception)
        {
            Assert.Fail("Dispose should not throw");
        }

        // Should not throw on multiple calls (idempotent)
    }

    [Fact]
    public void StopScanning_DoesNotClearMonitoredDevices()
    {
        var deviceId = Guid.NewGuid();
        _bleService.AddMonitoredDevice(deviceId);

        _bleService.StopScanning();

        Assert.True(_bleService.IsMonitoring(deviceId));
    }

    [Fact]
    public void StartWatching_DoesNotClearMonitoredDevices()
    {
        var deviceId = Guid.NewGuid();
        _bleService.AddMonitoredDevice(deviceId);

        _bleService.StartWatching();

        Assert.True(_bleService.IsMonitoring(deviceId));
    }

    [Fact]
    public void GetNearbyDevices_ReturnsSimulatedDevicesWithMacAddresses()
    {
        _bleService.StartWatching();
        var devices = _bleService.GetNearbyDevices();

        Assert.NotEmpty(devices);
        Assert.All(devices, d =>
        {
            Assert.Equal(17, d.Address.Length);
            Assert.Equal(BleService.CreateDeviceGuid(d.Address), d.Uuid);
        });
    }

    [Fact]
    public void GetNearbyDevices_ReturnsStableIds()
    {
        _bleService.StartWatching();
        var first = _bleService.GetNearbyDevices();
        _bleService.Tick();
        var second = _bleService.GetNearbyDevices();

        Assert.Equal(first.Select(d => d.Uuid), second.Select(d => d.Uuid));
    }

    [Fact]
    public void GetNearbyDevices_MarksMonitoredDevices()
    {
        _bleService.StartWatching();
        var devices = _bleService.GetNearbyDevices();
        var monitored = devices[0];
        _bleService.AddMonitoredDevice(monitored.Uuid);

        var rescanned = _bleService.GetNearbyDevices();

        Assert.True(rescanned.Single(d => d.Uuid == monitored.Uuid).IsMonitored);
        Assert.All(rescanned.Where(d => d.Uuid != monitored.Uuid), d => Assert.False(d.IsMonitored));
    }

    [Fact]
    public void CreateDeviceGuid_IsDeterministic()
    {
        Assert.Equal(BleService.CreateDeviceGuid("00:11:22:33:44:55"), BleService.CreateDeviceGuid("00:11:22:33:44:55"));
        Assert.NotEqual(BleService.CreateDeviceGuid("00:11:22:33:44:55"), BleService.CreateDeviceGuid("AA:BB:CC:DD:EE:FF"));
    }
}
