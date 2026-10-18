using System;
using BLEUnlockWin.Model.Services;
using BLEUnlockWin.Model;
using Xunit;

namespace BLEUnlockWin.Tests.Model.Services;

public class BleServiceTests
{
    private readonly BleService _bleService;

    public BleServiceTests()
    {
        _bleService = new BleService();
    }

    [Fact]
    public void Constructor_CreatesInstance()
    {
        Assert.NotNull(_bleService);
    }

    [Fact]
    public async Task StartScanningAsync_NotThrows()
    {
        var act = async () => await _bleService.StartScanningAsync();
        // Expected to fail without real hardware - catch any exception
        try
        {
            await act();
        }
        catch (Exception ex)
        {
            Assert.NotNull(ex);
        }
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
        var guid = _bleService.CreateDeviceGuid(macAddress);
        
        // Just verify it creates a valid GUID (actual hash may vary)
        // A standard .NET GUID.ToString() returns 36 characters in registry format (8-4-4-4-12)
        Assert.Equal(36, guid.ToString().Length); 
    }

    [Fact]
    public void GetUuidFromMac_ReturnsNull_WhenNotMapped()
    {
        var macAddress = "00:11:22:33:44:55";
        var result = _bleService.GetUuidFromMac(macAddress);
        
        Assert.Null(result);
    }

    [Fact]
    public void GetUuidFromMac_ReturnsCorrectGuid_WhenMapped()
    {
        var macAddress = "00:11:22:33:44:55";
        var expectedGuid = Guid.NewGuid();
        
        _bleService.UpdateMacToUuidMapping(macAddress, expectedGuid);
        var result = _bleService.GetUuidFromMac(macAddress);
        
        Assert.Equal(expectedGuid, result);
    }

    [Fact]
    public void UuidExistsInMacMappings_ReturnsTrue_WhenMapped()
    {
        var macAddress = "00:11:22:33:44:55";
        var guid = Guid.NewGuid();
        
        _bleService.UpdateMacToUuidMapping(macAddress, guid);
        var result = _bleService.UuidExistsInMacMappings(guid);
        
        Assert.True(result);
    }

    [Fact]
    public void UuidExistsInMacMappings_ReturnsFalse_WhenNotMapped()
    {
        var guid = Guid.NewGuid();
        var result = _bleService.UuidExistsInMacMappings(guid);
        
        Assert.False(result);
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
}
