namespace BLEUnlock.Bluetooth;

/// <summary>
/// Reads the name a device gives over a brief LE connection (the GATT Device Name, which a paired iPhone sets to
/// its own name only for a PC it is paired with). In the app: <c>WinRtDeviceNameReader</c>.
/// </summary>
public interface IDeviceNameReader
{
    /// <summary>
    /// Connect, read the name (and with <paramref name="includeModel"/> the model number, from the Device
    /// Information service, in the same connection) and disconnect; null if the name couldn't be read.
    /// </summary>
    Task<DeviceNameRead?> ReadNameAsync(ulong address, BleAddressType type, bool includeModel, CancellationToken token);
}

/// <summary>What a device gave over a connection: its name, and its model number if asked for and offered, or empty.</summary>
public sealed record DeviceNameRead(string Name, string Model = "");

/// <summary>A device followed by the name it gives (PLAN §4 Risk 4 step 4).</summary>
/// <param name="Name">The name read from it, compared exactly.</param>
/// <param name="CompanyId">Its maker's Bluetooth company ID from its advertisements; only addresses advertising
/// with it are asked. Null: any rotating address may be asked.</param>
/// <param name="Model">Its model number as read when it was added ("iPhone19,3"), for display; or empty.</param>
public sealed record FollowedIdentity(string Name, ushort? CompanyId = null, string Model = "")
{
    /// <summary>Its device ID, from its name.</summary>
    public Guid Id => DeviceIdentity.IdForName(Name);
}

/// <summary>
/// The name read from an address, the company ID it advertises with (if exactly one), and its model number or empty.
/// </summary>
public sealed record IdentifiedName(string Name, ushort? CompanyId, string Model = "");

/// <summary>
/// Follows devices whose rotating addresses can't be resolved with a key, by the name they give (PLAN §4 Risk 4
/// step 4, D4). While a followed device has no address heard within <see cref="QuietAfter"/> (at start, or once
/// its address has gone quiet after a rotation), nearby rotating addresses with the same maker are asked their
/// name, strongest first and one at a time, until one answers the followed name. Each address is asked at most
/// <see cref="MaxAttempts"/> times, and a name once read is remembered for that address. Thread-safe: reads
/// complete on any thread.
/// </summary>
/// <param name="log">Told about each read, without the address.</param>
/// <param name="readLimit">When a read is given up (<see cref="DefaultReadLimit"/> unless a test says otherwise).</param>
public sealed class NameFollower(IDeviceNameReader reader, Func<TimeSpan> clock, ILog log, TimeSpan? readLimit = null) : IDisposable
{
    /// <summary>A followed address silent this long is looked for again (a read pauses advertisements up to ~15 s).</summary>
    public static readonly TimeSpan QuietAfter = TimeSpan.FromSeconds(20);

    /// <summary>Only addresses heard this recently are asked.</summary>
    public static readonly TimeSpan CandidateWindow = TimeSpan.FromSeconds(60);

    /// <summary>Wait before asking an address again after a failed read.</summary>
    public static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(10);

    /// <summary>Addresses not heard for this long are forgotten.</summary>
    public static readonly TimeSpan ForgetAfter = TimeSpan.FromMinutes(10);

    /// <summary>Weaker addresses are not asked: reads from far away often time out.</summary>
    public const int MinimumProbeRssi = -70;

    /// <summary>Reads of one address before giving up on it.</summary>
    public const int MaxAttempts = 2;

    /// <summary>
    /// A read not finished by then is given up, even if the reader ignores cancellation, so one stuck Bluetooth
    /// call can't stop following for the rest of the session. Longer than the reader's own timeout (15 s).
    /// </summary>
    public static readonly TimeSpan DefaultReadLimit = TimeSpan.FromSeconds(30);

    private sealed class Heard
    {
        public TimeSpan LastHeard;
        public int Rssi;
        public ushort? CompanyId;
        public HashSet<ushort> Companies = [];
        public int Attempts;
        public TimeSpan NextAttempt;
        public string? Name;
    }

    private readonly Lock _lock = new();
    private readonly IDeviceNameReader _reader = reader ?? throw new ArgumentNullException(nameof(reader));
    private readonly Func<TimeSpan> _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly ILog _log = log ?? throw new ArgumentNullException(nameof(log));
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _oneRead = new(1); // background reads and those the user asks for never overlap
    private readonly Dictionary<ulong, Heard> _heard = [];
    private readonly Dictionary<string, ulong> _placed = [with(StringComparer.Ordinal)];
    private List<FollowedIdentity> _followed = [];
    private readonly TimeSpan _readLimit = readLimit ?? DefaultReadLimit;
    private bool _probing;

    /// <summary>Replace the followed devices; names already read from heard addresses are used at once.</summary>
    public void SetFollowed(IEnumerable<FollowedIdentity> devices)
    {
        ArgumentNullException.ThrowIfNull(devices);
        lock (_lock)
        {
            _followed = [.. devices];
            foreach (var name in _placed.Keys.Where(n => FollowedNamed(n) is null).ToList())
                _placed.Remove(name);
            foreach (var (address, heard) in _heard.OrderBy(kv => kv.Value.LastHeard))
                if (heard.Name is not null && FollowedNamed(heard.Name) is not null)
                    _placed[heard.Name] = address;
        }
    }

    /// <summary>The followed device this address currently belongs to, or null.</summary>
    public FollowedIdentity? Resolve(ulong address)
    {
        lock (_lock)
        {
            foreach (var (name, placed) in _placed)
                if (placed == address)
                    return FollowedNamed(name);
            return null;
        }
    }

    /// <summary>Note an advertisement: when and how strongly each rotating address was heard, and its makers.</summary>
    public void Observe(BleAdvertisement advertisement)
    {
        if (advertisement.AddressType != BleAddressType.Random
            || !ResolvablePrivateAddress.IsResolvable(advertisement.Address))
            return;

        lock (_lock)
        {
            if (!_heard.TryGetValue(advertisement.Address, out var heard))
                _heard[advertisement.Address] = heard = new Heard();
            heard.LastHeard = _clock();
            heard.Rssi = advertisement.Rssi;
            if (advertisement.ManufacturerData is not null)
                heard.Companies.UnionWith(advertisement.ManufacturerData.Keys);
            heard.CompanyId = heard.Companies.Count == 1 ? heard.Companies.First() : null;
        }
    }

    /// <summary>Called about once a second: start the next read if a followed device needs looking for.</summary>
    public void Tick()
    {
        ulong address;
        lock (_lock)
        {
            var now = _clock();
            foreach (var stale in _heard.Where(kv => now - kv.Value.LastHeard > ForgetAfter).Select(kv => kv.Key).ToList())
                _heard.Remove(stale);

            if (_probing)
                return;
            var lost = _followed.Where(f => !IsHeard(f, now)).ToList();
            if (lost.Count == 0)
                return;

            var candidate = _heard
                .Where(kv => kv.Value.Name is null
                    && kv.Value.Attempts < MaxAttempts
                    && now >= kv.Value.NextAttempt
                    && now - kv.Value.LastHeard <= CandidateWindow
                    && kv.Value.Rssi >= MinimumProbeRssi
                    && lost.Any(f => f.CompanyId is not { } company || kv.Value.Companies.Contains(company)))
                .OrderByDescending(kv => kv.Value.Rssi)
                .Select(kv => (ulong?)kv.Key)
                .FirstOrDefault();
            if (candidate is not { } found)
                return;

            address = found;
            _probing = true;
        }

        _ = ReadAsync(address, BleAddressType.Random, background: true, CancellationToken.None);
    }

    /// <summary>
    /// Read the name of this address now (when the user picks a device), whether or not anything is followed.
    /// Null if it couldn't be read, or <paramref name="token"/> stopped it.
    /// </summary>
    public async Task<IdentifiedName?> IdentifyAsync(ulong address, BleAddressType type = BleAddressType.Random,
        CancellationToken token = default)
    {
        var read = await ReadAsync(address, type, background: false, token);
        if (read is null)
            return null;
        lock (_lock)
        {
            return new IdentifiedName(read.Name, _heard.TryGetValue(address, out var heard) ? heard.CompanyId : null,
                read.Model);
        }
    }

    /// <summary>Cancel any read in progress. The token source isn't disposed, so a read still running can't fail on it.</summary>
    public void Dispose()
    {
        if (!_stop.IsCancellationRequested)
            _stop.Cancel();
    }

    /// <summary>Read an address's name; only a read the user asked for includes the model (it takes longer).</summary>
    private async Task<DeviceNameRead?> ReadAsync(ulong address, BleAddressType type, bool background, CancellationToken token)
    {
        DeviceNameRead? read;
        var started = _clock();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token, token);
        try
        {
            await _oneRead.WaitAsync(stop.Token);
            try
            {
                // Bounded here too: a reader that ignores cancellation would otherwise leave _probing set for good.
                read = await _reader.ReadNameAsync(address, type, includeModel: !background, stop.Token)
                    .WaitAsync(_readLimit, stop.Token);
            }
            finally
            {
                _oneRead.Release();
            }
        }
        catch (Exception ex)
        {
            _log.Detail($"Reading a nearby device's name failed: {ex.GetType().Name}: {ex.Message}");
            read = null;
        }
        _log.Detail($"Asked a nearby device for its name, {(background ? "to follow it" : "on request")}: {(read is null ? "no answer" : "it answered")} after {(_clock() - started).TotalSeconds:F0} s");

        lock (_lock)
        {
            if (background)
                _probing = false;
            if (read is not null || !stop.IsCancellationRequested) // one that was stopped says nothing about the device
                Record(address, read?.Name);
        }
        return read;
    }

    private void Record(ulong address, string? name)
    {
        if (!_heard.TryGetValue(address, out var heard))
            _heard[address] = heard = new Heard { LastHeard = _clock() };

        if (name is null)
        {
            heard.Attempts++;
            heard.NextAttempt = _clock() + RetryDelay;
            return;
        }

        heard.Name = name;
        if (FollowedNamed(name) is not null)
            _placed[name] = address;
    }

    private bool IsHeard(FollowedIdentity followed, TimeSpan now) =>
        _placed.TryGetValue(followed.Name, out var address)
        && _heard.TryGetValue(address, out var heard)
        && now - heard.LastHeard <= QuietAfter;

    private FollowedIdentity? FollowedNamed(string name) =>
        _followed.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.Ordinal));
}
