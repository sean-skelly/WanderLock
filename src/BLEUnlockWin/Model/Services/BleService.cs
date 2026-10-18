using BLEUnlockWin.Model;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace BLEUnlockWin.Model.Services;

/// <summary>
/// Service for handling Bluetooth Low Energy operations
/// </summary>
public class BleService : IDeviceService
{
    private readonly object _lock = new();
    private HashSet<Guid> _monitoredDevices = new();
    private Dictionary<string, Guid> _macToUuidMap = new();

    /// <summary>
    /// Start BLE scanning (simulated for non-hardware builds)
    /// </summary>
    public async Task StartScanningAsync()
    {
        try
        {
            await Task.Delay(100); // Simulate scanning time
        }
        catch { }
    }

    /// <summary>
    /// Stop BLE scanning
    /// </summary>
    public void StopScanning()
    {
        _monitoredDevices.Clear();
    }

    /// <summary>
    /// Add a device to the monitoring list
    /// </summary>
    public void AddMonitoredDevice(Guid deviceId)
    {
        lock (_lock)
        {
            _monitoredDevices.Add(deviceId);
        }
    }

    /// <summary>
    /// Remove a device from the monitoring list
    /// </summary>
    public void RemoveMonitoredDevice(Guid deviceId)
    {
        lock (_lock)
        {
            _monitoredDevices.Remove(deviceId);
        }
    }

    /// <summary>
    /// Check if a device is being monitored
    /// </summary>
    public bool IsMonitoring(Guid deviceId) => _monitoredDevices.Contains(deviceId);

    /// <summary>
    /// Get all monitored device GUIDs
    /// </summary>
    public HashSet<Guid> GetMonitoredUuids() => new(_monitoredDevices);

    /// <summary>
    /// Create a Guid from MAC address using SHA256 hash
    /// </summary>
    public Guid CreateDeviceGuid(string macAddress)
    {
        // Remove colons and use first 12 bytes of SHA256 hash
        var cleanMac = macAddress.Replace(":", string.Empty);
        byte[] data = Encoding.UTF8.GetBytes(cleanMac);
        using (SHA256 sha256 = SHA256.Create())
        {
            byte[] hash = sha256.ComputeHash(data);
            return new Guid(hash.Take(16).ToArray());
        }
    }

    /// <summary>
    /// Update MAC to UUID mapping
    /// </summary>
    public void UpdateMacToUuidMapping(string macAddress, Guid guid)
    {
        lock (_lock)
        {
            _macToUuidMap[macAddress] = guid;
        }
    }

    /// <summary>
    /// Get UUID from MAC address mapping, or null if not found
    /// </summary>
    public Guid? GetUuidFromMac(string macAddress)
    {
        lock (_lock)
        {
            return _macToUuidMap.TryGetValue(macAddress, out var guid) ? guid : null;
        }
    }

    /// <summary>
    /// Check if a GUID exists in MAC mappings
    /// </summary>
    public bool UuidExistsInMacMappings(Guid guid)
    {
        lock (_lock)
        {
            foreach (var pair in _macToUuidMap)
            {
                if (pair.Value == guid) return true;
            }
            return false;
        }
    }

    /// <summary>
    /// Unlock a device (simulate BLE operation)
    /// </summary>
    public void Unlock(Guid deviceId)
    {
        // Simulated unlock - in real app would send unlock command via BLE
    }

    /// <summary>
    /// Lock a device (simulate BLE operation)
    /// </summary>
    public void Lock(Guid deviceId)
    {
        // Simulated lock - in real app would send lock command via BLE
    }

    /// <summary>
    /// Toggle monitoring status for a device
    /// </summary>
    public void ToggleMonitoring(Guid deviceId)
    {
        if (IsMonitoring(deviceId))
        {
            RemoveMonitoredDevice(deviceId);
        }
        else
        {
            AddMonitoredDevice(deviceId);
        }
    }

    /// <summary>
    /// Start scanning for devices
    /// </summary>
    public async Task ScanForDevices()
    {
        await StartScanningAsync();
    }

    public void Dispose()
    {
        StopScanning();
        _monitoredDevices.Clear();
        _macToUuidMap.Clear();
        GC.SuppressFinalize(this);
    }
}
