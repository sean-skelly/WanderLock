namespace WanderLock.Services;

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
    private readonly NameFollower _named;
    private readonly MakerFilter _makers = new();
    private readonly ILog _log;
    private readonly bool _canReadNames;
    private readonly IPairedDeviceNames? _pairedNames;
    private readonly Func<TimeSpan> _clock;
    private readonly IDisposable _sourceListening;
    private readonly SingleListener<(Action<RssiSample> Sample, Action MonitoredChanged)> _listener = new();

    private bool _wantWatching;
    private bool _watching;
    private TimeSpan _lastStartAttempt;
    private TimeSpan? _failedAt; // the last time scanning stopped on its own
    private ushort? _maker; // the only maker listened to, or null for everything
    private TimeSpan _listenToAllUntil;
    private bool _reportedNoChange; // the source couldn't change what it listens to; once, until it can
    private readonly HashSet<string> _reportedErrors = []; // since Bluetooth stopped working
    private List<FollowedIdentity> _followed = [];

    /// <summary>Without a real name reader no name is ever read.</summary>
    private sealed class NoNameReader : IDeviceNameReader
    {
        public Task<DeviceNameRead?> ReadNameAsync(BleSender device, bool includeModel, CancellationToken token) =>
            Task.FromResult<DeviceNameRead?>(null);
    }

    private sealed record SeenDevice(BleSender Sender, string Name, int Rssi, TimeSpan LastSeen,
        bool HasStableAddress = true, bool IsNameWeak = false, DeviceDescription? Description = null,
        AdvertisedSignals Signals = AdvertisedSignals.None, bool IsExtraSignal = false)
    {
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
    /// <param name="log">Told about each name read, what is listened to, and another error while Bluetooth doesn't work.</param>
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
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _named = new NameFollower(nameReader ?? new NoNameReader(), _clock, _log);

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
            _maker = null;
            lock (_lock)
            {
                _makers.Clear();
            }
            SetAvailability(true, "");
        }
        catch (Exception ex)
        {
            SetAvailability(false, ex.Message);
        }
    }

    /// <summary>
    /// Called once a second: restart scanning after a failure, at most every <see cref="RetryInterval"/>,
    /// let the source act (the simulated source advertises), and choose what to listen to.
    /// </summary>
    public void Tick()
    {
        if (_wantWatching && !_watching && _clock() - _lastStartAttempt >= RetryInterval)
            StartWatching();
        if (_watching)
        {
            _source.Tick();
            _named.Tick();
            ChooseMaker();
        }
    }

    /// <summary>
    /// Listen to all devices for the next <see cref="DiscoveryWindow"/>, for the list of devices nearby.
    /// </summary>
    public void ListenToAllForNow()
    {
        _listenToAllUntil = _clock() + DiscoveryWindow;
        if (_watching)
            ChooseMaker();
    }

    /// <summary>
    /// Listen only to the maker of the monitored devices, if that is enough to hear them (<see cref="MakerFilter"/>), else
    /// to everything. A source that can't change now is asked again the next second.
    /// </summary>
    private void ChooseMaker()
    {
        var now = _clock();
        ushort? maker;
        lock (_lock)
        {
            maker = _makers.MakerOf(_monitoredDevices, now);
        }
        var isListShown = now < _listenToAllUntil;
        if (isListShown)
            maker = null;
        if (maker == _maker)
            return;
        if (!_source.ListenOnlyTo(maker))
        {
            if (!_reportedNoChange)
                _log.Info($"Couldn't change which devices Bluetooth listens to (still {(_maker is null ? "all devices" : "one maker's")}); trying again every second");
            _reportedNoChange = true;
            return;
        }
        _reportedNoChange = false;
        _maker = maker;
        if (maker is null)
            _log.Detail($"Listening to all devices: {(isListShown ? "the devices nearby are shown" : DescribeDoubt())}");
        else
            _log.Detail($"Listening to devices of the chosen device's maker only: it is known well enough");
    }

    private string DescribeDoubt()
    {
        MakerDoubt doubt;
        lock (_lock)
        {
            doubt = _makers.DoubtAbout(_monitoredDevices);
        }
        return doubt switch
        {
            MakerDoubt.NoDevices => "no device is chosen",
            MakerDoubt.WentQuiet => "a chosen device went quiet",
            MakerDoubt.NotKnownYet => "a chosen device isn't known well enough yet",
            MakerDoubt.MakerMissing => "a chosen device often doesn't say its maker",
            MakerDoubt.DifferentMakers => "the chosen devices have different makers",
            _ => doubt.ToString(),
        };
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
    /// Those heard before Bluetooth stopped working are left out: nobody knows whether they are still there.
    /// </summary>
    public List<Device> GetNearbyDevices()
    {
        var since = _clock() - DiscoveryWindow;
        List<(Guid Id, SeenDevice Seen)> recent;
        lock (_lock)
        {
            recent = [.. _seenDevices.Where(kv => kv.Value.LastSeen >= since && !(kv.Value.LastSeen <= _failedAt)).Select(kv => (kv.Key, kv.Value))];
        }

        return [.. recent
            .OrderByDescending(d => d.Seen.Rssi)
            .Select(d => new Device(d.Id, d.Seen.Sender.Address)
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
                    && d.Seen.Description?.Kind == DeviceKind.AppleNearby,
            })];
    }

    /// <summary>
    /// The devices followed by the name they give (DECISIONS.md 20); replaces any set before. Each is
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

        var found = await _named.IdentifyAsync(asked.Sender, token);
        if (found is not null)
            lock (_lock)
            {
                if (_seenDevices.TryGetValue(id, out var seen))
                    _seenDevices[id] = seen with { Details = found };
            }
        return found;
    }

    /// <summary>
    /// The Bluetooth address of a device heard at any time this session; null if never heard, or hidden by the system.
    /// </summary>
    public string? GetDeviceAddress(Guid id)
    {
        lock (_lock)
        {
            return _seenDevices.TryGetValue(id, out var seen) ? AddressOf(seen) : null;
        }
    }

    /// <summary>
    /// The name of a device heard at any time this session, else its address, or null if the system hides that; for one
    /// not heard yet, the name it is paired or followed under, or null.
    /// </summary>
    public string? GetDeviceName(Guid id)
    {
        lock (_lock)
        {
            if (_seenDevices.TryGetValue(id, out var seen))
                return string.IsNullOrWhiteSpace(seen.BestName) ? AddressOf(seen) : seen.BestName;
            return FollowedById(id)?.Name ?? PairedNameOf(id);
        }
    }

    private static string? AddressOf(SeenDevice seen) => seen.Sender.Address is { Length: > 0 } address ? address : null;

    /// <summary>The name the system keeps for the paired device with this ID, or null.</summary>
    private string? PairedNameOf(Guid id) => _pairedNames?.Names.GetValueOrDefault(id);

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

        // A device followed by name is known by its name, once its current address has given it.
        _named.Observe(advertisement);
        var sender = advertisement.Sender;
        var followed = _named.Resolve(sender.Id);
        var id = followed?.Id ?? sender.Id;
        var now = _clock();

        var stable = followed is not null || !sender.IsRotating;

        lock (_lock)
        {
            if (_monitoredDevices.Contains(id) && ProximityEvidence.IsValidRssi(advertisement.Rssi))
                _makers.Observe(id, advertisement.ManufacturerData?.Keys, now);

            // The address was listed on its own until its name was read.
            if (followed is not null)
                _seenDevices.Remove(sender.Id);
            _seenDevices.TryGetValue(id, out var previous);
            var (name, isWeak) = ChooseName(advertisement, previous,
                followed?.Name ?? (stable ? PairedNameOf(sender.Id) : null));
            // Kept from earlier advertisements: scan responses often carry less.
            var description = advertisement.Describe() ?? previous?.Description;
            var signals = advertisement.Signals() | (previous?.Signals ?? AdvertisedSignals.None);
            // A device with a fixed address, a known one or one with a name can be monitored, whatever it sends.
            var isExtra = signals == AdvertisedSignals.Extra && sender.AddressType == BleAddressType.Random
                && followed is null && name == "";
            _seenDevices[id] = new SeenDevice(sender, name, advertisement.Rssi, now, stable, isWeak, description, signals, isExtra)
            {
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
        _failedAt = _lastStartAttempt;
        SetAvailability(false, error);
    }

    private void SetAvailability(bool available, string error)
    {
        LastBluetoothError = error;
        if (available)
            _reportedErrors.Clear();
        var isNewError = !available && _reportedErrors.Add(error);
        if (IsBluetoothAvailable == available)
        {
            if (isNewError) // the host logs only the first one
                _log.Info($"Bluetooth still doesn't work, now because of: {error}");
            return;
        }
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
