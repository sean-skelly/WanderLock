using BLEUnlockWin.Model;
using BLEUnlockWin.Model.Bluetooth;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;

namespace BLEUnlockWin.Model.Services;

/// <summary>
/// One RSSI reading for a device, as received from an advertisement.
/// </summary>
public readonly record struct RssiSample(Guid Device, int Rssi);

/// <summary>
/// Service for handling Bluetooth Low Energy operations: device discovery, the monitored set, and the RSSI
/// sample stream (the macOS app's BLE class, minus presence, which is <see cref="Proximity.ProximityMonitor"/>).
/// Advertisements come from an <see cref="IAdvertisementSource"/>: real Bluetooth, or the simulated devices.
/// </summary>
/// <remarks>
/// The advertisement source raises its events on the UI thread, and the automation host ticks there too,
/// so <see cref="RssiSampleReceived"/> and <see cref="BluetoothAvailabilityChanged"/> are raised on that thread.
/// </remarks>
public sealed class BleService : IBleService, IDisposable
{
    /// <summary>How long after its last advertisement a device still appears in scan results.</summary>
    public static readonly TimeSpan DiscoveryWindow = TimeSpan.FromSeconds(30);

    /// <summary>How often to try restarting scanning after Bluetooth became unavailable.</summary>
    public static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(5);

    private readonly object _lock = new();
    private readonly HashSet<Guid> _monitoredDevices = new();
    private readonly Dictionary<Guid, SeenDevice> _seenDevices = new();
    private readonly TimeSpan _scanDuration;
    private readonly IAdvertisementSource _source;
    private readonly PairedDeviceResolver _paired = new();
    private readonly Func<TimeSpan> _clock;

    private bool _wantWatching;
    private bool _watching;
    private TimeSpan _lastStartAttempt;
    private bool _available = true;

    private sealed record SeenDevice(string Mac, string Name, int Rssi, TimeSpan LastSeen,
        bool HasStableAddress = true, bool IsNameWeak = false);

    /// <summary>The 16-bit service FD6F (Exposure Notification) as a full UUID.</summary>
    private static readonly Guid ExposureNotificationService = Guid.Parse("0000fd6f-0000-1000-8000-00805f9b34fb");


    /// <summary>
    /// Create a simulated BLE service (<see cref="SimulatedAdvertisementSource"/>) with a 1.5 s scan
    /// </summary>
    public BleService() : this(TimeSpan.FromMilliseconds(1500)) { }

    /// <summary>
    /// Create a BLE service.
    /// </summary>
    /// <param name="scanDuration">How long <see cref="ScanForDevices"/> waits (use TimeSpan.Zero in tests).</param>
    /// <param name="source">Where advertisements come from; null simulates Bluetooth.</param>
    /// <param name="clock">Monotonic time; defaults to <see cref="Stopwatch"/>.</param>
    public BleService(TimeSpan scanDuration, IAdvertisementSource? source = null, Func<TimeSpan>? clock = null)
    {
        _scanDuration = scanDuration;
        _source = source ?? new SimulatedAdvertisementSource();
        _clock = clock ?? (() => Stopwatch.GetElapsedTime(0));

        _source.Received += OnAdvertisementReceived;
        _source.Failed += OnSourceFailed;
    }

    /// <summary>True with the simulated devices.</summary>
    public bool IsSimulated => _source.IsSimulated;

    /// <summary>Whether Bluetooth scanning works.</summary>
    public bool IsBluetoothAvailable => _available;

    /// <summary>Why Bluetooth is unavailable, or null.</summary>
    public string? LastBluetoothError { get; private set; }

    /// <summary>
    /// Raised for every RSSI reading of a device, from its advertisements.
    /// </summary>
    public event EventHandler<RssiSample>? RssiSampleReceived;

    /// <summary>
    /// Raised after the monitored set changes (raised outside the internal lock).
    /// </summary>
    public event EventHandler? MonitoredDevicesChanged;

    /// <summary>Raised when <see cref="IsBluetoothAvailable"/> changes.</summary>
    public event EventHandler? BluetoothAvailabilityChanged;

    /// <summary>
    /// Start continuous scanning (no-op when already scanning). Failures are recorded in
    /// <see cref="IsBluetoothAvailable"/> and retried by <see cref="EnsureWatching"/>.
    /// </summary>
    public void StartWatching()
    {
        _wantWatching = true;
        if (_watching)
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
    /// Called once a second: restart scanning after a failure, at most every <see cref="RetryInterval"/>, and
    /// let the source act (the simulated source advertises).
    /// </summary>
    public void Tick()
    {
        if (_wantWatching && !_watching && _clock() - _lastStartAttempt >= RetryInterval)
            StartWatching();
        if (_watching)
            _source.Tick();
    }

    /// <summary>
    /// Stop scanning. This must never touch the monitored-device set.
    /// </summary>
    public void StopScanning()
    {
        _wantWatching = false;
        if (!_watching)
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

    /// <summary>The stable device ID for an address (<see cref="DeviceIdentity.IdFor"/>).</summary>
    public Guid CreateDeviceGuid(string address) => DeviceIdentity.IdFor(address);

    /// <summary>
    /// Scan for devices and return those discovered. With real Bluetooth this starts continuous scanning if
    /// needed, waits the scan duration, and returns devices heard within <see cref="DiscoveryWindow"/>,
    /// strongest first.
    /// </summary>
    /// <exception cref="InvalidOperationException">Bluetooth is unavailable.</exception>
    public async Task<List<Device>> ScanForDevices()
    {
        StartWatching();
        if (!_watching)
            throw new InvalidOperationException($"Bluetooth unavailable: {LastBluetoothError}");

        if (_scanDuration > TimeSpan.Zero)
            await Task.Delay(_scanDuration);

        return GetNearbyDevices();
    }

    /// <summary>
    /// The devices heard within <see cref="DiscoveryWindow"/>, strongest first, without waiting. Used by the tray menu's device list.
    /// </summary>
    public List<Device> GetNearbyDevices()
    {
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
    public void SetPairedDevices(IEnumerable<PairedIdentity> devices) => _paired.SetPairedDevices(devices);

    /// <summary>True for a paired device, identified by its identity address.</summary>
    public bool IsPaired(Guid id) => _paired.FindById(id) != null;

    /// <summary>
    /// The Bluetooth address of a device heard at any time this session; null if never heard.
    /// For a paired device, its identity address.
    /// </summary>
    public string? GetDeviceAddress(Guid id)
    {
        lock (_lock)
        {
            return _seenDevices.TryGetValue(id, out var seen) ? seen.Mac : _paired.FindById(id)?.IdentityAddress;
        }
    }

    /// <summary>
    /// The advertised name of a device heard at any time this session, else its address; null if never heard.
    /// </summary>
    public string? GetDeviceName(Guid id)
    {
        lock (_lock)
        {
            if (_seenDevices.TryGetValue(id, out var seen))
                return string.IsNullOrWhiteSpace(seen.Name) ? seen.Mac : seen.Name;
            return _paired.FindById(id)?.Name;
        }
    }

    private void OnAdvertisementReceived(object? sender, BleAdvertisement advertisement)
    {
        // Exposure Notification beacons rotate constantly and are never a device to monitor (as on macOS).
        if (advertisement.ServiceUuids?.Contains(ExposureNotificationService) == true)
            return;

        // A paired device is known by its identity address, whichever address it advertises from.
        var paired = _paired.Resolve(advertisement.Address);
        var mac = paired?.IdentityAddress ?? DeviceIdentity.FormatAddress(advertisement.Address);
        var id = CreateDeviceGuid(mac);
        var now = _clock();

        // Random addresses rotate unless they are static (top bits 11); a recognised paired device is stable anyway.
        var stable = paired != null
            || advertisement.AddressType != BleAddressType.Random
            || (advertisement.Address >> 46) == 0b11;

        lock (_lock)
        {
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
        _source.Received -= OnAdvertisementReceived;
        _source.Failed -= OnSourceFailed;
        lock (_lock)
        {
            _monitoredDevices.Clear();
            _seenDevices.Clear();
        }
        GC.SuppressFinalize(this);
    }
}
