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
    private HashSet<Guid> _monitoredDevices = []; // as the settings say (SettingsBinding)
    private readonly Dictionary<Guid, SeenDevice> _seenDevices = [];
    private readonly IAdvertisementSource _source;
    private readonly PairedDeviceResolver _paired = new();
    private readonly NameFollower _named;
    private readonly bool _canReadNames;
    private readonly IPairedDeviceNames? _pairedNames;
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
        public Task<DeviceNameRead?> ReadNameAsync(ulong address, BleAddressType type, bool includeModel, CancellationToken token) =>
            Task.FromResult<DeviceNameRead?>(null);
    }

    private sealed record SeenDevice(string Mac, string Name, int Rssi, TimeSpan LastSeen,
        bool HasStableAddress = true, bool IsNameWeak = false, DeviceDescription? Description = null,
        AdvertisedSignals Signals = AdvertisedSignals.None, bool IsExtraSignal = false)
    {
        public BleAddressType AddressType { get; init; }

        public bool IsConnectable { get; init; }

        /// <summary>What it gave when asked, or null. Kept with the address, so a new address starts without it.</summary>
        public IdentifiedName? Details { get; init; }

        /// <summary>The name to show: heard or known, else the one it gave when asked, or its model; or empty.</summary>
        public string BestName => !string.IsNullOrWhiteSpace(Name) || Details is null ? Name
            : !string.IsNullOrWhiteSpace(Details.Name) ? Details.Name : AppleModelNames.Describe(Details.Model);
    }

    /// <summary>The 16-bit service FD6F (Exposure Notification) as a full UUID.</summary>
    private static readonly Guid ExposureNotificationService = Guid.Parse("0000fd6f-0000-1000-8000-00805f9b34fb");

    /// <summary>
    /// Create a BLE service.
    /// </summary>
    /// <param name="source">Where advertisements come from: real Bluetooth, or <see cref="SimulatedAdvertisementSource"/>.</param>
    /// <param name="log">Told about each name read.</param>
    /// <param name="clock">Monotonic time; defaults to <see cref="MonotonicClock"/>.</param>
    /// <param name="nameReader">Reads the name a device gives over a connection, for following devices by name;
    /// null: names can't be read (the simulated devices).</param>
    /// <param name="pairedNames">The names the system keeps for paired devices; null: none (the simulated devices).</param>
    public BleService(IAdvertisementSource source, ILog log, Func<TimeSpan>? clock = null,
        IDeviceNameReader? nameReader = null, IPairedDeviceNames? pairedNames = null)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _clock = clock ?? MonotonicClock.Now;
        _canReadNames = nameReader is not null;
        _pairedNames = pairedNames;
        _named = new NameFollower(nameReader ?? new NoNameReader(), _clock, log ?? throw new ArgumentNullException(nameof(log)));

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
    /// The devices to monitor; replaces any set before. The settings own the set: only <see cref="SettingsBinding"/>
    /// hands it over, after each change of any setting, so the listener is told only if it differs.
    /// </summary>
    public void SetMonitoredDevices(IEnumerable<Guid> devices)
    {
        ArgumentNullException.ThrowIfNull(devices);
        var wanted = devices.ToHashSet();
        lock (_lock)
        {
            if (_monitoredDevices.SetEquals(wanted))
                return;
            _monitoredDevices = wanted;
        }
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
                Name = d.Seen.BestName,
                Rssi = d.Seen.Rssi,
                IsMonitored = IsMonitoring(d.Id),
                HasStableAddress = d.Seen.HasStableAddress,
                Description = d.Seen.Description,
                IsExtraSignal = d.Seen.IsExtraSignal,
                Model = FollowedById(d.Id)?.Model ?? d.Seen.Details?.Model ?? "",
                IsIdentified = d.Seen.Details is not null,
                CanIdentify = _canReadNames && d.Seen is { Details: null, Name: "", IsConnectable: true }
                    && d.Seen.Description?.Kind == DeviceKind.AppleNearby && !IsPaired(d.Id),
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
    public async Task<IdentifiedName?> ReadDeviceNameAsync(Guid id, CancellationToken token = default)
    {
        SeenDevice? asked;
        lock (_lock)
        {
            asked = _seenDevices.GetValueOrDefault(id);
        }
        if (asked is null || !_canReadNames)
            return null;

        var type = asked.AddressType == BleAddressType.Public ? BleAddressType.Public : BleAddressType.Random;
        var found = await _named.IdentifyAsync(DeviceIdentity.ParseAddress(asked.Mac), type, token);
        if (found is not null)
            lock (_lock)
            {
                if (_seenDevices.TryGetValue(id, out var seen))
                    _seenDevices[id] = seen with { Details = found };
            }
        return found;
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
    /// The name of a device heard at any time this session, else its address; for one not heard yet, the name it is
    /// paired or followed under, or null.
    /// </summary>
    public string? GetDeviceName(Guid id)
    {
        lock (_lock)
        {
            if (_seenDevices.TryGetValue(id, out var seen))
                return string.IsNullOrWhiteSpace(seen.BestName) ? seen.Mac : seen.BestName;
            return _paired.FindById(id)?.Name ?? FollowedById(id)?.Name ?? PairedNameOf(id);
        }
    }

    /// <summary>The name the system keeps for the paired device with this fixed address, or null.</summary>
    private string? PairedNameOf(ulong address) => _pairedNames?.Names.GetValueOrDefault(address);

    /// <summary>The same by device ID, for a device not heard yet.</summary>
    private string? PairedNameOf(Guid id) => _pairedNames?.Names
        .FirstOrDefault(d => CreateDeviceGuid(DeviceIdentity.FormatAddress(d.Key)) == id).Value;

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
            var (name, isWeak) = ChooseName(advertisement, previous,
                paired?.Name ?? followed?.Name ?? (stable ? PairedNameOf(advertisement.Address) : null));
            // Kept from earlier advertisements: scan responses often carry less.
            var description = advertisement.Describe() ?? previous?.Description;
            var signals = advertisement.Signals() | (previous?.Signals ?? AdvertisedSignals.None);
            // A device with a fixed address, a known one or one with a name can be monitored, whatever it sends.
            var isExtra = signals == AdvertisedSignals.Extra && advertisement.AddressType == BleAddressType.Random
                && paired is null && followed is null && name == "";
            _seenDevices[id] = new SeenDevice(mac, name, advertisement.Rssi, now, stable, isWeak, description, signals, isExtra)
            {
                AddressType = advertisement.AddressType,
                IsConnectable = advertisement.IsConnectable || previous?.IsConnectable == true, // scan responses may not say
                Details = now - previous?.LastSeen <= NameFollower.ForgetAfter ? previous?.Details : null,
            };
        }

        _listener.Current.Sample?.Invoke(new RssiSample(id, advertisement.Rssi));
    }

    /// <summary>
    /// The name to list a device under, following macOS: a real advertised name; else the name already known
    /// (names often come in a separate scan response); else the paired name (the system's too) or the name it is
    /// followed by; else a temporary-looking advertised name or the iBeacon label, which are "weak": any real name
    /// replaces them later.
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
