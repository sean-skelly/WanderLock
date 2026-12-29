using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace BLEUnlock.Bluetooth;

/// <summary>
/// Bluetooth addresses and the stable device IDs derived from them. A device is monitored by this ID, and the settings
/// file holds it, so the way it is worked out must never change (macOS gets the equivalent from CoreBluetooth's
/// peripheral identifier).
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
