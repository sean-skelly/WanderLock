using BLEUnlockWin.Model;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace BLEUnlockWin.Model.Services;

/// <summary>
/// One RSSI reading for a device, as received from an advertisement.
/// </summary>
public readonly record struct RssiSample(Guid Device, int Rssi);

/// <summary>
/// Service for handling Bluetooth Low Energy operations
/// </summary>
public class BleService : IDeviceService
{
    private readonly object _lock = new();
    private readonly HashSet<Guid> _monitoredDevices = new();
    private readonly Dictionary<string, Guid> _macToUuidMap = new();
    private readonly TimeSpan _simulatedScanDuration;

    /// <summary>
    /// Devices returned by the simulated scan (SIMULATION MODE — replaced by real
    /// WinRT discovery in Phase 5). Address is a static MAC; RSSI is a fixed sample.
    /// </summary>
    private static readonly (string Mac, string Name, int Rssi)[] SimulatedDevices =
    {
        ("00:11:22:33:44:55", "Simulated Phone", -52),
        ("AA:BB:CC:DD:EE:FF", "Simulated Watch", -67),
        ("12:34:56:78:9A:BC", "Simulated Tag", -81)
    };

    /// <summary>
    /// Create a BLE service with the default simulated scan duration (1.5 s)
    /// </summary>
    public BleService() : this(TimeSpan.FromMilliseconds(1500)) { }

    /// <summary>
    /// Create a BLE service with a custom simulated scan duration (use TimeSpan.Zero in tests)
    /// </summary>
    public BleService(TimeSpan simulatedScanDuration)
    {
        _simulatedScanDuration = simulatedScanDuration;
    }

    /// <summary>
    /// Start BLE scanning (simulated for non-hardware builds)
    /// </summary>
    public async Task StartScanningAsync()
    {
        await ScanForDevices();
    }

    /// <summary>
    /// Stop BLE scanning. The simulated scan is a one-shot operation, so there is nothing
    /// to stop yet. This must never touch the monitored-device set.
    /// </summary>
    public void StopScanning()
    {
    }

    /// <summary>
    /// Raised for every RSSI reading of a device. In simulation mode only by <see cref="EmitSimulatedSamples"/>;
    /// in Phase 5 by the advertisement watcher.
    /// </summary>
    public event EventHandler<RssiSample>? RssiSampleReceived;

    /// <summary>
    /// Raised after the monitored set changes (raised outside the internal lock).
    /// </summary>
    public event EventHandler? MonitoredDevicesChanged;

    /// <summary>
    /// Add a device to the monitoring list
    /// </summary>
    public void AddMonitoredDevice(Guid deviceId)
    {
        bool changed;
        lock (_lock)
        {
            changed = _monitoredDevices.Add(deviceId);
        }
        if (changed)
            MonitoredDevicesChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Remove a device from the monitoring list
    /// </summary>
    public void RemoveMonitoredDevice(Guid deviceId)
    {
        bool changed;
        lock (_lock)
        {
            changed = _monitoredDevices.Remove(deviceId);
        }
        if (changed)
            MonitoredDevicesChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// SIMULATION MODE: send one reading, at its fixed RSSI, for each monitored simulated device.
    /// The automation host calls this once a second until real advertisements arrive in Phase 5.
    /// </summary>
    public void EmitSimulatedSamples()
    {
        var monitored = GetMonitoredUuids();
        foreach (var (mac, _, rssi) in SimulatedDevices)
        {
            var id = CreateDeviceGuid(mac);
            if (monitored.Contains(id))
                RssiSampleReceived?.Invoke(this, new RssiSample(id, rssi));
        }
    }

    /// <summary>
    /// Check if a device is being monitored
    /// </summary>
    public bool IsMonitoring(Guid deviceId)
    {
        lock (_lock)
        {
            return _monitoredDevices.Contains(deviceId);
        }
    }

    /// <summary>
    /// Get all monitored device GUIDs
    /// </summary>
    public HashSet<Guid> GetMonitoredUuids()
    {
        lock (_lock)
        {
            return new HashSet<Guid>(_monitoredDevices);
        }
    }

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
    /// Start scanning for devices and return discovered devices
    /// </summary>
    /// <returns>List of discovered BLE devices</returns>
    public async Task<List<Device>> ScanForDevices()
    {
        Console.WriteLine("[BLE] Starting device scan (simulated)...");

        if (_simulatedScanDuration > TimeSpan.Zero)
            await Task.Delay(_simulatedScanDuration);

        var discovered = new List<Device>();
        foreach (var (mac, name, rssi) in SimulatedDevices)
        {
            var uuid = CreateDeviceGuid(mac);
            UpdateMacToUuidMapping(mac, uuid);

            discovered.Add(new Device(uuid, mac)
            {
                Name = name,
                Rssi = rssi,
                IsMonitored = IsMonitoring(uuid)
            });
        }

        Console.WriteLine($"[BLE] Scan complete. Discovered {discovered.Count} device(s).");
        return discovered;
    }

    public void Dispose()
    {
        StopScanning();
        _monitoredDevices.Clear();
        _macToUuidMap.Clear();
        GC.SuppressFinalize(this);
    }
}
