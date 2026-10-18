namespace BLEUnlockWin.Model.Services;

/// <summary>
/// Service interface for Bluetooth Low Energy operations
/// </summary>
public interface IDeviceService : IDisposable
{
    /// <summary>
    /// Gets the current BLE service instance (singleton pattern)
    /// </summary>
    static readonly IDeviceService Instance = new BleService();

    /// <summary>
    /// Start scanning for BLE devices
    /// </summary>
    Task StartScanningAsync();

    /// <summary>
    /// Stop BLE scanning
    /// </summary>
    void StopScanning();

    /// <summary>
    /// Add a device to the monitoring list
    /// </summary>
    void AddMonitoredDevice(Guid deviceId);

    /// <summary>
    /// Remove a device from the monitoring list
    /// </summary>
    void RemoveMonitoredDevice(Guid deviceId);

    /// <summary>
    /// Check if a device is being monitored
    /// </summary>
    bool IsMonitoring(Guid deviceId);

    /// <summary>
    /// Get all monitored device GUIDs
    /// </summary>
    HashSet<Guid> GetMonitoredUuids();

    /// <summary>
    /// Create a Guid from MAC address using SHA256 hash
    /// </summary>
    Guid CreateDeviceGuid(string macAddress);

    /// <summary>
    /// Update MAC to UUID mapping
    /// </summary>
    void UpdateMacToUuidMapping(string macAddress, Guid guid);

    /// <summary>
    /// Get UUID from MAC address mapping, or null if not found
    /// </summary>
    Guid? GetUuidFromMac(string macAddress);

    /// <summary>
    /// Check if a GUID exists in MAC mappings
    /// </summary>
    bool UuidExistsInMacMappings(Guid guid);
}
