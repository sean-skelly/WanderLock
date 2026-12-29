namespace BLEUnlock.Services;

/// <summary>The kind of address a device advertises from, as the scanner reports it.</summary>
public enum BleAddressType
{
    Unspecified,
    Public,
    Random,
}

/// <summary>
/// One received BLE advertisement.
/// </summary>
/// <param name="Address">The 48-bit Bluetooth address.</param>
/// <param name="LocalName">The advertised name (often empty).</param>
/// <param name="Rssi">Received signal strength in dBm.</param>
/// <param name="ServiceUuids">The advertised service UUIDs, if any.</param>
/// <param name="ManufacturerData">Manufacturer-specific data by company ID (without the ID), if any.</param>
/// <param name="AddressType">Public or random address.</param>
/// <param name="IsConnectable">Whether the device accepts a connection.</param>
public readonly record struct BleAdvertisement(ulong Address, string LocalName, int Rssi,
    IReadOnlyList<Guid>? ServiceUuids = null,
    IReadOnlyDictionary<ushort, byte[]>? ManufacturerData = null,
    BleAddressType AddressType = BleAddressType.Unspecified, bool IsConnectable = true);

/// <summary>
/// A continuous source of BLE advertisements (the WinRT advertisement watcher in the app, a fake in tests),
/// reported on the automation (UI) thread to the one listener (<see cref="BleService"/>).
/// </summary>
public interface IAdvertisementSource
{
    /// <summary>
    /// Report each advertisement to <paramref name="received"/>, and the reason to <paramref name="failed"/> when
    /// scanning stops on its own (radio off, access denied, ...), until the returned handle is disposed.
    /// </summary>
    /// <exception cref="InvalidOperationException">Someone already listens.</exception>
    IDisposable Listen(Action<BleAdvertisement> received, Action<string> failed);

    /// <summary>Start scanning. Throws if Bluetooth can't be used.</summary>
    void Start();

    void Stop();

    /// <summary>Called about once a second by the app while scanning; only the simulated source uses it.</summary>
    void Tick() { }

    /// <summary>True for the simulated source (--simulate).</summary>
    bool IsSimulated => false;
}
