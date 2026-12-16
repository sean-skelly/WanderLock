namespace BLEUnlock;

/// <summary>
/// A BLE device as listed in the Devices menu (the macOS app's <c>Device</c>).
/// Equal by <see cref="Uuid"/>. A snapshot: the menu reads a fresh list each time it opens.
/// </summary>
/// <remarks>Create a device with its stable ID and, if known, its Bluetooth address.</remarks>
public sealed class Device(Guid uuid, string address = "")
{
    /// <summary>The stable ID used for monitoring (derived from the identity address).</summary>
    public Guid Uuid { get; } = uuid;

    /// <summary>The Bluetooth address as AA:BB:CC:DD:EE:FF, or empty when unknown.</summary>
    public string Address { get; } = address;

    public string Name { get; set; } = "";

    public int Rssi { get; set; } = -90;

    public bool IsMonitored { get; set; }

    /// <summary>
    /// False while the device advertises from rotating random addresses that aren't recognised (listed in grey,
    /// as macOS lists devices without a known address); true for fixed addresses and recognised paired devices.
    /// </summary>
    public bool HasStableAddress { get; set; } = true;

    /// <summary>What its advertisements say it is (shown when it has no name), or null.</summary>
    public DeviceDescription? Description { get; set; }

    /// <summary>The model number read when it was added to follow by name ("iPhone19,3"), or empty.</summary>
    public string Model { get; set; } = "";

    public override bool Equals(object? obj) => obj is Device other && Uuid == other.Uuid;

    public override int GetHashCode() => Uuid.GetHashCode();

    /// <summary>The name if set, otherwise the UUID in braces.</summary>
    public override string ToString() => !string.IsNullOrWhiteSpace(Name) ? Name : $"{{{Uuid}}}";
}
