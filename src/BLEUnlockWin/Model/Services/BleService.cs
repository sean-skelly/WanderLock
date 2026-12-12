using BLEUnlockWin.Model;
using BLEUnlockWin.Model.Bluetooth;
using System.Collections.Generic;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace BLEUnlockWin.Model.Services;

/// <summary>
/// One RSSI reading for a device, as received from an advertisement.
/// </summary>
public readonly record struct RssiSample(Guid Device, int Rssi);

/// <summary>
/// Service for handling Bluetooth Low Energy operations: device discovery, the monitored set, and the RSSI
/// sample stream. With an <see cref="IAdvertisementSource"/> it uses real Bluetooth; without one it simulates
/// three fixed devices.
/// </summary>
/// <remarks>
/// The advertisement source raises its events on the UI thread, and the automation host ticks there too,
/// so <see cref="RssiSampleReceived"/> and <see cref="BluetoothAvailabilityChanged"/> are raised on that thread.
/// </remarks>
public class BleService : IDeviceService
{
    /// <summary>How long after its last advertisement a device still appears in scan results.</summary>
    public static readonly TimeSpan DiscoveryWindow = TimeSpan.FromSeconds(30);

    /// <summary>How often to try restarting scanning after Bluetooth became unavailable.</summary>
    public static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(5);

    private readonly object _lock = new();
    private readonly HashSet<Guid> _monitoredDevices = new();
    private readonly Dictionary<string, Guid> _macToUuidMap = new();
    private readonly Dictionary<Guid, SeenDevice> _seenDevices = new();
    private readonly TimeSpan _scanDuration;
    private readonly IAdvertisementSource? _source;
    private readonly Func<TimeSpan> _clock;

    private bool _wantWatching;
    private bool _watching;
    private TimeSpan _lastStartAttempt;
    private bool _available = true;

    private sealed record SeenDevice(string Mac, string Name, int Rssi, TimeSpan LastSeen,
        bool HasStableAddress = true, bool IsNameWeak = false);

    /// <summary>The 16-bit service FD6F (Exposure Notification) as a full UUID.</summary>
    private static readonly Guid ExposureNotificationService = Guid.Parse("0000fd6f-0000-1000-8000-00805f9b34fb");

    private List<PairedIdentity> _paired = new();
    private readonly Dictionary<ulong, PairedIdentity?> _resolved = new();

    /// <summary>
    /// Devices returned by the simulated scan (SIMULATION MODE, used when there is no advertisement source).
    /// Address is a static MAC; RSSI is a fixed sample.
    /// </summary>
    private static readonly (string Mac, string Name, int Rssi)[] SimulatedDevices =
    {
        ("00:11:22:33:44:55", "Simulated Phone", -52),
        ("AA:BB:CC:DD:EE:FF", "Simulated Watch", -67),
        ("12:34:56:78:9A:BC", "Simulated Tag", -81)
    };

    /// <summary>
    /// Create a simulated BLE service with the default simulated scan duration (1.5 s)
    /// </summary>
    public BleService() : this(TimeSpan.FromMilliseconds(1500)) { }

    /// <summary>
    /// Create a BLE service.
    /// </summary>
    /// <param name="scanDuration">How long <see cref="ScanForDevices"/> waits (use TimeSpan.Zero in tests).</param>
    /// <param name="source">Real advertisements; null simulates Bluetooth.</param>
    /// <param name="clock">Monotonic time; defaults to <see cref="Stopwatch"/>.</param>
    public BleService(TimeSpan scanDuration, IAdvertisementSource? source = null, Func<TimeSpan>? clock = null)
    {
        _scanDuration = scanDuration;
        _source = source;
        _clock = clock ?? (() => Stopwatch.GetElapsedTime(0));

        if (_source != null)
        {
            _source.Received += OnAdvertisementReceived;
            _source.Failed += OnSourceFailed;
        }
    }

    /// <summary>True when there is no real advertisement source.</summary>
    public bool IsSimulated => _source is null;

    /// <summary>Whether Bluetooth scanning works (always true when simulated).</summary>
    public bool IsBluetoothAvailable => _available;

    /// <summary>Why Bluetooth is unavailable, or null.</summary>
    public string? LastBluetoothError { get; private set; }

    /// <summary>
    /// Raised for every RSSI reading of a device: from advertisements, or in simulation mode from
    /// <see cref="EmitSimulatedSamples"/>.
    /// </summary>
    public event EventHandler<RssiSample>? RssiSampleReceived;

    /// <summary>
    /// Raised after the monitored set changes (raised outside the internal lock).
    /// </summary>
    public event EventHandler? MonitoredDevicesChanged;

    /// <summary>Raised when <see cref="IsBluetoothAvailable"/> changes.</summary>
    public event EventHandler? BluetoothAvailabilityChanged;

    /// <summary>
    /// Start BLE scanning
    /// </summary>
    public async Task StartScanningAsync()
    {
        await ScanForDevices();
    }

    /// <summary>
    /// Start continuous scanning (no-op when simulated or already scanning). Failures are recorded in
    /// <see cref="IsBluetoothAvailable"/> and retried by <see cref="EnsureWatching"/>.
    /// </summary>
    public void StartWatching()
    {
        _wantWatching = true;
        if (_source is null || _watching)
            return;

        _lastStartAttempt = _clock();
        try
        {
            _source.Start();
            _watching = true;
            SetAvailability(true, null);
        }
        catch (Exception ex)
        {
            SetAvailability(false, ex.Message);
        }
    }

    /// <summary>
    /// Called once a second: restart scanning after a failure, at most every <see cref="RetryInterval"/>.
    /// </summary>
    public void EnsureWatching()
    {
        if (_wantWatching && !_watching && _clock() - _lastStartAttempt >= RetryInterval)
            StartWatching();
    }

    /// <summary>
    /// Stop scanning. This must never touch the monitored-device set.
    /// </summary>
    public void StopScanning()
    {
        _wantWatching = false;
        if (_source is null || !_watching)
            return;

        _watching = false;
        _source.Stop();
    }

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
    /// The automation host calls this once a second. Does nothing with a real advertisement source.
    /// </summary>
    public void EmitSimulatedSamples()
    {
        if (!IsSimulated)
            return;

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
    /// Format a 48-bit Bluetooth address as AA:BB:CC:DD:EE:FF.
    /// </summary>
    public static string FormatAddress(ulong address) =>
        string.Join(":", Enumerable.Range(0, 6).Select(i => ((address >> (40 - 8 * i)) & 0xFF).ToString("X2")));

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
    /// Scan for devices and return those discovered. With real Bluetooth this starts continuous scanning if
    /// needed, waits the scan duration, and returns devices heard within <see cref="DiscoveryWindow"/>,
    /// strongest first.
    /// </summary>
    /// <exception cref="InvalidOperationException">Bluetooth is unavailable.</exception>
    public async Task<List<Device>> ScanForDevices()
    {
        if (IsSimulated)
            return await SimulatedScan();

        StartWatching();
        if (!_watching)
            throw new InvalidOperationException($"Bluetooth unavailable: {LastBluetoothError}");

        if (_scanDuration > TimeSpan.Zero)
            await Task.Delay(_scanDuration);

        return GetNearbyDevices();
    }

    /// <summary>
    /// The devices heard within <see cref="DiscoveryWindow"/>, strongest first, without waiting
    /// (the three fixed devices when simulated). Used by the tray menu's device list.
    /// </summary>
    public List<Device> GetNearbyDevices()
    {
        if (IsSimulated)
        {
            return SimulatedDevices
                .OrderByDescending(d => d.Rssi)
                .Select(d =>
                {
                    var id = CreateDeviceGuid(d.Mac);
                    return new Device(id, d.Mac) { Name = d.Name, Rssi = d.Rssi, IsMonitored = IsMonitoring(id) };
                })
                .ToList();
        }

        var since = _clock() - DiscoveryWindow;
        List<(Guid Id, SeenDevice Seen)> recent;
        lock (_lock)
        {
            recent = _seenDevices.Where(kv => kv.Value.LastSeen >= since)
                .Select(kv => (kv.Key, kv.Value))
                .ToList();
        }

        return recent
            .OrderByDescending(d => d.Seen.Rssi)
            .Select(d => new Device(d.Id, d.Seen.Mac)
            {
                Name = d.Seen.Name,
                Rssi = d.Seen.Rssi,
                IsMonitored = IsMonitoring(d.Id),
                HasStableAddress = d.Seen.HasStableAddress,
            })
            .ToList();
    }

    /// <summary>
    /// The paired devices whose rotating addresses are resolved (PLAN §4 Risk 4); replaces any set before.
    /// </summary>
    public void SetPairedDevices(IEnumerable<PairedIdentity> devices)
    {
        ArgumentNullException.ThrowIfNull(devices);
        lock (_lock)
        {
            _paired = devices.Select(d => d with { IdentityAddress = d.IdentityAddress.ToUpperInvariant() }).ToList();
            _resolved.Clear();
        }
    }

    // Call with _lock held.
    private PairedIdentity? PairedWithId(Guid id) => _paired.FirstOrDefault(p => CreateDeviceGuid(p.IdentityAddress) == id);

    /// <summary>True for a paired device, identified by its identity address.</summary>
    public bool IsPaired(Guid id)
    {
        lock (_lock)
        {
            return PairedWithId(id) != null;
        }
    }

    /// <summary>
    /// The Bluetooth address of a device heard at any time this session (or a simulated one); null if never heard.
    /// For a paired device, its identity address.
    /// </summary>
    public string? GetDeviceAddress(Guid id)
    {
        if (IsSimulated)
            return SimulatedDevices.Select(d => d.Mac).FirstOrDefault(mac => CreateDeviceGuid(mac) == id);

        lock (_lock)
        {
            return _seenDevices.TryGetValue(id, out var seen) ? seen.Mac : PairedWithId(id)?.IdentityAddress;
        }
    }

    /// <summary>
    /// The advertised name of a device heard at any time this session, else its address; null if never heard.
    /// </summary>
    public string? GetDeviceName(Guid id)
    {
        if (IsSimulated)
        {
            foreach (var (mac, name, _) in SimulatedDevices)
            {
                if (CreateDeviceGuid(mac) == id)
                    return name;
            }
            return null;
        }

        lock (_lock)
        {
            if (_seenDevices.TryGetValue(id, out var seen))
                return string.IsNullOrWhiteSpace(seen.Name) ? seen.Mac : seen.Name;
            return PairedWithId(id)?.Name;
        }
    }

    private async Task<List<Device>> SimulatedScan()
    {
        Console.WriteLine("[BLE] Starting device scan (simulated)...");

        if (_scanDuration > TimeSpan.Zero)
            await Task.Delay(_scanDuration);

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

    private void OnAdvertisementReceived(object? sender, BleAdvertisement advertisement)
    {
        // Exposure Notification beacons rotate constantly and are never a device to monitor (as on macOS).
        if (advertisement.ServiceUuids?.Contains(ExposureNotificationService) == true)
            return;

        // A paired device is known by its identity address, whichever address it advertises from.
        var paired = Resolve(advertisement.Address);
        var mac = paired?.IdentityAddress ?? FormatAddress(advertisement.Address);
        var id = CreateDeviceGuid(mac);
        var now = _clock();

        // Random addresses rotate unless they are static (top bits 11); a recognised paired device is stable anyway.
        var stable = paired != null
            || advertisement.AddressType != BleAddressType.Random
            || (advertisement.Address >> 46) == 0b11;

        lock (_lock)
        {
            _macToUuidMap[mac] = id;
            _seenDevices.TryGetValue(id, out var previous);
            var (name, isWeak) = ChooseName(advertisement, previous, paired);
            _seenDevices[id] = new SeenDevice(mac, name, advertisement.Rssi, now, stable, isWeak);
        }

        RssiSampleReceived?.Invoke(this, new RssiSample(id, advertisement.Rssi));
    }

    /// <summary>
    /// The name to list a device under, following macOS: a real advertised name; else the name already known
    /// (names often come in a separate scan response); else the paired name; else a temporary-looking advertised
    /// name or the iBeacon label, which are "weak": any real name replaces them later.
    /// </summary>
    private static (string Name, bool IsWeak) ChooseName(BleAdvertisement advertisement, SeenDevice? previous,
        PairedIdentity? paired)
    {
        var advertised = advertisement.LocalName?.Trim();
        if (string.IsNullOrEmpty(advertised))
            advertised = null;

        if (advertised != null && !DeviceNaming.LooksLikeTemporaryName(advertised))
            return (advertised, false);
        if (previous is { IsNameWeak: false, Name: not "" })
            return (previous.Name, false);
        if (paired != null)
            return (paired.Name, false);
        if (advertised != null)
            return (advertised, true);
        if (advertisement.ManufacturerData?.GetValueOrDefault(DeviceNaming.AppleCompanyId) is { } apple
            && DeviceNaming.IBeaconLabel(apple, advertisement.Rssi) is { } beacon)
            return (beacon, true);
        return (previous?.Name ?? "", true);
    }

    /// <summary>
    /// The paired device this address belongs to: its identity address, or a resolvable private address made
    /// with its key. Results are cached per address, since a phone keeps one address for many minutes.
    /// </summary>
    private PairedIdentity? Resolve(ulong address)
    {
        lock (_lock)
        {
            if (_paired.Count == 0)
                return null;
            if (_resolved.TryGetValue(address, out var cached))
                return cached;

            var mac = FormatAddress(address);
            var match = _paired.FirstOrDefault(p => p.IdentityAddress == mac)
                ?? (ResolvablePrivateAddress.IsResolvable(address)
                    ? _paired.FirstOrDefault(p => ResolvablePrivateAddress.Resolves(p.Irk, address))
                    : null);
            if (_resolved.Count >= 4096) // bound the cache: strangers' addresses rotate too
                _resolved.Clear();
            _resolved[address] = match;
            return match;
        }
    }

    private void OnSourceFailed(object? sender, string error)
    {
        _watching = false;
        _lastStartAttempt = _clock();
        SetAvailability(false, error);
    }

    private void SetAvailability(bool available, string? error)
    {
        LastBluetoothError = error;
        if (_available == available)
            return;
        _available = available;
        BluetoothAvailabilityChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        StopScanning();
        if (_source != null)
        {
            _source.Received -= OnAdvertisementReceived;
            _source.Failed -= OnSourceFailed;
        }
        lock (_lock)
        {
            _monitoredDevices.Clear();
            _macToUuidMap.Clear();
            _seenDevices.Clear();
        }
        GC.SuppressFinalize(this);
    }
}
