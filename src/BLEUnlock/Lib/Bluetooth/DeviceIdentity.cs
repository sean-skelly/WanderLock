using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace BLEUnlock.Bluetooth;

/// <summary>
/// Bluetooth addresses and the stable device IDs derived from them. A device is monitored by this ID, which for a
/// paired device comes from its identity address, so it survives address rotation (macOS gets the equivalent
/// from CoreBluetooth's peripheral identifier).
/// </summary>
public static class DeviceIdentity
{
    /// <summary>Format a 48-bit address as AA:BB:CC:DD:EE:FF.</summary>
    public static string FormatAddress(ulong address) =>
        string.Join(":", Enumerable.Range(0, 6).Select(i => ((address >> (40 - 8 * i)) & 0xFF).ToString("X2")));

    /// <summary>Parse AA:BB:CC:DD:EE:FF (either case).</summary>
    public static ulong ParseAddress(string address) =>
        ulong.Parse(address.Replace(":", string.Empty), NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    /// <summary>The device ID for an address: the first 16 bytes of the SHA-256 of its hex digits.</summary>
    public static Guid IdFor(string address)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(address.Replace(":", string.Empty)));
        return new Guid(hash.AsSpan(0, 16));
    }

    /// <summary>
    /// The device ID for a device followed by its name (PLAN §4 Risk 4 step 4): like <see cref="IdFor"/>, of
    /// "name:" and the exact name, so it never equals an address's ID.
    /// </summary>
    public static Guid IdForName(string name)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes("name:" + name));
        return new Guid(hash.AsSpan(0, 16));
    }
}

/// <summary>
/// Recognises paired devices by their identity address or by a resolvable private address made with their
/// Identity Resolving Key (PLAN §4 Risk 4). Results are cached per address, since a phone keeps one address for
/// many minutes. Thread-safe.
/// </summary>
public sealed class PairedDeviceResolver
{
    private const int CacheLimit = 4096; // strangers' addresses rotate too

    private readonly Lock _lock = new();
    private List<PairedIdentity> _paired = [];
    private readonly Dictionary<ulong, PairedIdentity?> _cache = [];

    /// <summary>Replace the paired devices (identity addresses are kept upper-case).</summary>
    public void SetPairedDevices(IEnumerable<PairedIdentity> devices)
    {
        ArgumentNullException.ThrowIfNull(devices);
        lock (_lock)
        {
            _paired = [.. devices.Select(d => d with { IdentityAddress = d.IdentityAddress.ToUpperInvariant() })];
            _cache.Clear();
        }
    }

    /// <summary>The paired device this address belongs to, or null.</summary>
    public PairedIdentity? Resolve(ulong address)
    {
        lock (_lock)
        {
            if (_paired.Count == 0)
                return null;
            if (_cache.TryGetValue(address, out var cached))
                return cached;

            var formatted = DeviceIdentity.FormatAddress(address);
            var match = _paired.FirstOrDefault(p => p.IdentityAddress == formatted)
                     ?? (ResolvablePrivateAddress.IsResolvable(address) ? _paired.FirstOrDefault(p => p.Irk.Resolves(address)) : null);
            if (_cache.Count >= CacheLimit)
                _cache.Clear();
            _cache[address] = match;
            return match;
        }
    }

    /// <summary>The paired device with this device ID, or null.</summary>
    public PairedIdentity? FindById(Guid id)
    {
        lock (_lock)
        {
            return _paired.FirstOrDefault(p => p.Id == id);
        }
    }
}
