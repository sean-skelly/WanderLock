using BLEUnlockWin.Model.Bluetooth;

namespace BLEUnlockWin.Model.Services;

/// <summary>
/// Bluetooth as the rest of the app sees it: devices heard nearby, the monitored set, and the stream of RSSI
/// readings (the macOS app's BLE class). Implemented by <see cref="BleService"/>.
/// </summary>
public interface IBleService
{
    /// <summary>Whether Bluetooth scanning works.</summary>
    bool IsBluetoothAvailable { get; }

    /// <summary>Why Bluetooth is unavailable, or null.</summary>
    string? LastBluetoothError { get; }

    /// <summary>Raised for every RSSI reading of a device.</summary>
    event EventHandler<RssiSample>? RssiSampleReceived;

    /// <summary>Raised after the monitored set changes.</summary>
    event EventHandler? MonitoredDevicesChanged;

    /// <summary>Raised when <see cref="IsBluetoothAvailable"/> changes.</summary>
    event EventHandler? BluetoothAvailabilityChanged;

    /// <summary>Start continuous scanning.</summary>
    void StartWatching();

    /// <summary>Called once a second: retries scanning after a failure.</summary>
    void Tick();

    /// <summary>Scan, then list the devices heard recently, strongest first.</summary>
    /// <exception cref="InvalidOperationException">Bluetooth is unavailable.</exception>
    Task<List<Device>> ScanForDevices();

    /// <summary>The devices heard recently, strongest first, without waiting.</summary>
    List<Device> GetNearbyDevices();

    void AddMonitoredDevice(Guid deviceId);

    void RemoveMonitoredDevice(Guid deviceId);

    bool IsMonitoring(Guid deviceId);

    HashSet<Guid> GetMonitoredUuids();

    /// <summary>The paired devices whose rotating addresses are recognised; replaces any set before.</summary>
    void SetPairedDevices(IEnumerable<PairedIdentity> devices);

    /// <summary>The name a device was heard under (else its address); null if never heard.</summary>
    string? GetDeviceName(Guid id);

    /// <summary>The address a device was heard from (a paired device's identity address); null if never heard.</summary>
    string? GetDeviceAddress(Guid id);
}
