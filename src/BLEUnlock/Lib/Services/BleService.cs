namespace BLEUnlock.Services;

/// <summary>
/// One RSSI reading for a device, as received from an advertisement.
/// </summary>
public readonly record struct RssiSample(Guid Device, int Rssi);

/// <summary>
/// Service for handling Bluetooth Low Energy operations: device discovery, the monitored set, and the RSSI
/// sample stream (the macOS app's BLE class, minus presence, which is <see cref="ProximityMonitor"/>).
/// Advertisements come from an <see cref="IAdvertisementSource"/>: real Bluetooth, or the simulated devices.
/// </summary>
/// <remarks>
/// The advertisement source reports on the UI thread, and the automation host ticks there too, so samples (see
/// <see cref="Listen"/>) and <see cref="BluetoothAvailabilityChanged"/> are reported on that thread.
/// </remarks>
public sealed class BleService : IBleService, IDisposable
{
    /// <summary>How long after its last advertisement a device still appears in scan results.</summary>
    public static readonly TimeSpan DiscoveryWindow = TimeSpan.FromSeconds(30);

    /// <summary>How often to try restarting scanning after Bluetooth became unavailable.</summary>
    public static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(5);

    private readonly Lock _lock = new();
    private readonly HashSet<Guid> _monitoredDevices = [];
    private readonly Dictionary<Guid, SeenDevice> _seenDevices = [];
    private readonly IAdvertisementSource _source;
    private readonly PairedDeviceResolver _paired = new();
    private readonly NameFollower _named;
    private readonly bool _canReadNames;
    private readonly Func<TimeSpan> _clock;
    private readonly IDisposable _sourceListening;
    private readonly SingleListener<(Action<RssiSample> Sample, Action MonitoredChanged)> _listener = new();

    private bool _wantWatching;
    private bool _watching;
    private TimeSpan _lastStartAttempt;
    private List<FollowedIdentity> _followed = [];

    /// <summary>Without a real name reader no name is ever read.</summary>
    private sealed class NoNameReader : IDeviceNameReader
    {
        public Task<DeviceNameRead?> ReadNameAsync(ulong address, bool includeModel, CancellationToken token) =>
            Task.FromResult<DeviceNameRead?>(null);
    }

    private sealed record SeenDevice(string Mac, string Name, int Rssi, TimeSpan LastSeen,
        bool HasStableAddress = true, bool IsNameWeak = false, DeviceDescription? Description = null);

    /// <summary>The 16-bit service FD6F (Exposure Notification) as a full UUID.</summary>
    private static readonly Guid ExposureNotificationService = Guid.Parse("0000fd6f-0000-1000-8000-00805f9b34fb");

    /// <summary>
    /// Create a BLE service; with no source it simulates Bluetooth.
    /// </summary>
    /// <param name="source">Where advertisements come from; null simulates Bluetooth.</param>
    /// <param name="clock">Monotonic time; defaults to <see cref="MonotonicClock"/>.</param>
    /// <param name="nameReader">Reads the name a device gives over a connection, for following devices by name;
    /// null: names can't be read (the simulated devices).</param>
    public BleService(IAdvertisementSource? source = null, Func<TimeSpan>? clock = null,
        IDeviceNameReader? nameReader = null)
    {
        _source = source ?? new SimulatedAdvertisementSource();
        _clock = clock ?? MonotonicClock.Now;
        _canReadNames = nameReader is not null;
        _named = new NameFollower(nameReader ?? new NoNameReader(), _clock);

        _sourceListening = _source.Listen(OnAdvertisementReceived, OnSourceFailed);
    }

    /// <summary>True with the simulated devices.</summary>
    public bool IsSimulated => _source.IsSimulated;

    /// <summary>Whether Bluetooth scanning works.</summary>
    public bool IsBluetoothAvailable { get; private set; } = true;

    /// <summary>Why Bluetooth is unavailable, or empty.</summary>
    public string LastBluetoothError { get; private set; } = "";

    /// <summary>
    /// Report every RSSI reading of a device, from its advertisements, and each change of the monitored set
    /// (outside the internal lock) to the one listener.
    /// </summary>
    public IDisposable Listen(Action<RssiSample> sampleReceived, Action monitoredDevicesChanged)
    {
        ArgumentNullException.ThrowIfNull(sampleReceived);
        ArgumentNullException.ThrowIfNull(monitoredDevicesChanged);
        return _listener.Listen((sampleReceived, monitoredDevicesChanged));
    }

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
            SetAvailability(true, "");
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
        {
            _source.Tick();
            _named.Tick();
        }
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
            _listener.Current.MonitoredChanged?.Invoke();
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
            _listener.Current.MonitoredChanged?.Invoke();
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
            return [with(_monitoredDevices)];
        }
    }

    /// <summary>The stable device ID for an address (<see cref="DeviceIdentity.IdFor"/>).</summary>
    public static Guid CreateDeviceGuid(string address) => DeviceIdentity.IdFor(address);

    /// <summary>
    /// The devices heard within <see cref="DiscoveryWindow"/>, strongest first, without waiting. Used by the tray menu's device list.
    /// </summary>
    public List<Device> GetNearbyDevices()
    {
        var since = _clock() - DiscoveryWindow;
        List<(Guid Id, SeenDevice Seen)> recent;
        lock (_lock)
        {
            recent = [.. _seenDevices.Where(kv => kv.Value.LastSeen >= since).Select(kv => (kv.Key, kv.Value))];
        }

        return [.. recent
            .OrderByDescending(d => d.Seen.Rssi)
            .Select(d => new Device(d.Id, d.Seen.Mac)
            {
                Name = d.Seen.Name,
                Rssi = d.Seen.Rssi,
                IsMonitored = IsMonitoring(d.Id),
                HasStableAddress = d.Seen.HasStableAddress,
                Description = d.Seen.Description,
                Model = FollowedById(d.Id)?.Model ?? "",
            })];
    }

    /// <summary>
    /// The paired devices whose rotating addresses are resolved (PLAN §4 Risk 4); replaces any set before.
    /// </summary>
    public void SetPairedDevices(IEnumerable<PairedIdentity> devices) => _paired.SetPairedDevices(devices);

    /// <summary>True for a paired device, identified by its identity address.</summary>
    public bool IsPaired(Guid id) => _paired.FindById(id) is not null;

    /// <summary>
    /// The devices followed by the name they give (PLAN §4 Risk 4 step 4); replaces any set before. Each is
    /// identified by <see cref="DeviceIdentity.IdForName"/>.
    /// </summary>
    public void SetFollowedDevices(IEnumerable<FollowedIdentity> devices)
    {
        var list = devices.ToList();
        lock (_lock)
        {
            _followed = list;
        }
        _named.SetFollowed(list);
    }

    /// <summary>
    /// Read the name a listed device gives over a brief connection, and its maker; null if the device hasn't been
    /// heard or the name couldn't be read.
    /// </summary>
    public async Task<IdentifiedName?> ReadDeviceNameAsync(Guid id)
    {
        string? mac;
        lock (_lock)
        {
            mac = _seenDevices.TryGetValue(id, out var seen) ? seen.Mac : null;
        }
        if (mac is null || !_canReadNames)
            return null;
        return await _named.IdentifyAsync(DeviceIdentity.ParseAddress(mac));
    }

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
            return _paired.FindById(id)?.Name ?? FollowedById(id)?.Name;
        }
    }

    private FollowedIdentity? FollowedById(Guid id)
    {
        lock (_lock)
        {
            return _followed.FirstOrDefault(f => f.Id == id);
        }
    }

    private void OnAdvertisementReceived(BleAdvertisement advertisement)
    {
        // Exposure Notification beacons rotate constantly and are never a device to monitor (as on macOS).
        if (advertisement.ServiceUuids?.Contains(ExposureNotificationService) == true)
            return;

        // A paired device is known by its identity address, whichever address it advertises from; a device
        // followed by name, by its name once its current address has given it.
        _named.Observe(advertisement);
        var paired = _paired.Resolve(advertisement.Address);
        var followed = paired is null ? _named.Resolve(advertisement.Address) : null;
        var address = DeviceIdentity.FormatAddress(advertisement.Address);
        var mac = paired?.IdentityAddress ?? address;
        var id = followed?.Id ?? paired?.Id ?? CreateDeviceGuid(address);
        var now = _clock();

        // Random addresses rotate unless they are static (top bits 11); a recognised device is stable anyway.
        var stable = paired is not null || followed is not null
            || advertisement.AddressType != BleAddressType.Random
            || (advertisement.Address >> 46) == 0b11;

        lock (_lock)
        {
            // The address was listed on its own until its name was read.
            if (followed is not null)
                _seenDevices.Remove(CreateDeviceGuid(address));
            _seenDevices.TryGetValue(id, out var previous);
            var (name, isWeak) = ChooseName(advertisement, previous, paired?.Name ?? followed?.Name);
            // Kept from earlier advertisements: scan responses often carry less.
            var description = advertisement.Describe() ?? previous?.Description;
            _seenDevices[id] = new SeenDevice(mac, name, advertisement.Rssi, now, stable, isWeak, description);
        }

        _listener.Current.Sample?.Invoke(new RssiSample(id, advertisement.Rssi));
    }

    /// <summary>
    /// The name to list a device under, following macOS: a real advertised name; else the name already known
    /// (names often come in a separate scan response); else the paired name or the name it is followed by; else a
    /// temporary-looking advertised name or the iBeacon label, which are "weak": any real name replaces them later.
    /// </summary>
    private static (string Name, bool IsWeak) ChooseName(BleAdvertisement advertisement, SeenDevice? previous,
        string? knownName)
    {
        var advertised = advertisement.LocalName.Trim();

        if (advertised != "" && !DeviceNaming.LooksLikeTemporaryName(advertised))
            return (advertised, false);
        if (previous is { IsNameWeak: false, Name: not "" })
            return (previous.Name, false);
        if (knownName is not null)
            return (knownName, false);
        if (advertised != "")
            return (advertised, true);
        if (advertisement.ManufacturerData?.GetValueOrDefault(DeviceNaming.AppleCompanyId) is { } apple
            && DeviceNaming.IBeaconLabel(apple, advertisement.Rssi) is { } beacon)
            return (beacon, true);
        return (previous?.Name ?? "", true);
    }

    private void OnSourceFailed(string error)
    {
        _watching = false;
        _lastStartAttempt = _clock();
        SetAvailability(false, error);
    }

    private void SetAvailability(bool available, string error)
    {
        LastBluetoothError = error;
        if (IsBluetoothAvailable == available)
            return;
        IsBluetoothAvailable = available;
        BluetoothAvailabilityChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        StopScanning();
        _sourceListening.Dispose();
        _named.Dispose();
        lock (_lock)
        {
            _monitoredDevices.Clear();
            _seenDevices.Clear();
        }
    }
}
