namespace WanderLock.Bluetooth;

/// <summary>
/// Who sent an advertisement. Windows gives the Bluetooth address, and the device's ID is worked out from it; macOS
/// hides the address and gives an ID of its own. Everything beyond the advertisement source goes by <see cref="Id"/>.
/// </summary>
public readonly record struct BleSender
{
    private readonly string? _address; // null only in default(BleSender)

    private BleSender(Guid id, string address, BleAddressType addressType, bool isRotating, bool isResolvable)
    {
        Id = id;
        _address = address;
        AddressType = addressType;
        IsRotating = isRotating;
        IsResolvable = isResolvable;
    }

    /// <summary>A device known by its 48-bit address; its ID is <see cref="DeviceIdentity.IdFor"/>.</summary>
    public static BleSender FromAddress(ulong address, BleAddressType type)
    {
        var text = DeviceIdentity.FormatAddress(address);
        // The top two bits of a random address: 11 static (fixed until a power cycle), 01 resolvable private.
        var kind = type == BleAddressType.Random ? address >> 46 & 0b11 : 0b11;
        return new BleSender(DeviceIdentity.IdFor(text), text, type, isRotating: kind != 0b11, isResolvable: kind == 0b01);
    }

    /// <summary>A device known only by the ID the system gives it (CoreBluetooth's peripheral identifier).</summary>
    public static BleSender FromSystemId(Guid id) =>
        new(id, "", BleAddressType.Unspecified, isRotating: false, isResolvable: false);

    /// <summary>The device's ID while it keeps this address; a device followed by name has another.</summary>
    public Guid Id { get; }

    /// <summary>"AA:BB:CC:DD:EE:FF", or empty where the system hides it.</summary>
    public string Address => _address ?? "";

    public BleAddressType AddressType { get; }

    /// <summary>
    /// True for a random address that changes, so its ID doesn't last. False too where the system doesn't say.
    /// </summary>
    public bool IsRotating { get; }

    /// <summary>
    /// True for a resolvable private address, the rotating kind that phones use: only those are asked their name to
    /// follow a device (<see cref="NameFollower"/>).
    /// </summary>
    public bool IsResolvable { get; }
}
