using System.Globalization;

namespace BLEUnlock.Bluetooth;

/// <summary>
/// Naming rules ported from macOS BLE.swift: which advertised names look temporary, and the label for iBeacons.
/// </summary>
public static class DeviceNaming
{
    /// <summary>Apple's Bluetooth company ID; iBeacons are Apple manufacturer data.</summary>
    public const ushort AppleCompanyId = 0x004C;

    /// <summary>
    /// A name that looks generated rather than chosen, such as a rotating token (macOS
    /// <c>looksLikeTemporaryBroadcastName</c>): "N/A"; 12+ characters with '/' and no space; or 16+ characters of
    /// letters, digits, '-', '_' and '/' mixing case or digits.
    /// </summary>
    public static bool LooksLikeTemporaryName(string name)
    {
        if (name == "N/A")
            return true;
        if (name.Length >= 12 && name.Contains('/') && !name.Contains(' '))
            return true;
        if (name.Length < 16)
            return false;

        var hasUpper = name.Any(char.IsUpper);
        var hasLower = name.Any(char.IsLower);
        var hasDigit = name.Any(char.IsDigit);
        var onlySimple = name.All(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '/');
        return onlySimple && ((hasUpper && hasLower) || (hasUpper && hasDigit) || (hasLower && hasDigit));
    }

    /// <summary>The names Apple devices give over a connection to a PC they aren't paired with.</summary>
    private static readonly HashSet<string> DefaultNames =
    [
        with(StringComparer.OrdinalIgnoreCase),
        "iPhone", "iPad", "iPod touch", "Mac", "MacBook", "MacBook Air", "MacBook Pro", "iMac", "Mac mini",
        "Mac Studio", "Mac Pro", "Apple Watch", "Apple TV", "HomePod", "Apple Vision Pro",
    ];

    /// <summary>
    /// A name that doesn't single out one device: empty, or a model's default ("iPhone"), which an iPhone gives
    /// to any PC it isn't paired with (PLAN §2 Phase 10 name probe). Such a name can't be followed.
    /// </summary>
    public static bool IsDefaultName(string name) =>
        string.IsNullOrWhiteSpace(name) || DefaultNames.Contains(name.Trim());

    /// <summary>
    /// "iBeacon [major, minor] 1.2m" for Apple iBeacon manufacturer data (without the company ID), with the
    /// distance estimated from the beacon's measured power at 1 m, as macOS does; null for other data.
    /// </summary>
    public static string? IBeaconLabel(byte[] appleData, int rssi)
    {
        if (appleData.Length < 23 || appleData[0] != 0x02 || appleData[1] != 0x15)
            return null;

        var major = appleData[18] << 8 | appleData[19];
        var minor = appleData[20] << 8 | appleData[21];
        var txPower = (sbyte)appleData[22];
        var distance = Math.Pow(10, (txPower - rssi) / 20.0);
        return string.Create(CultureInfo.InvariantCulture, $"iBeacon [{major}, {minor}] {distance:0.0}m");
    }
}
