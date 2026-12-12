namespace BLEUnlockWin.Model.Services;

/// <summary>
/// One received BLE advertisement.
/// </summary>
/// <param name="Address">The 48-bit Bluetooth address.</param>
/// <param name="LocalName">The advertised name, if any (often empty).</param>
/// <param name="Rssi">Received signal strength in dBm.</param>
public readonly record struct BleAdvertisement(ulong Address, string? LocalName, int Rssi);

/// <summary>
/// A continuous source of BLE advertisements (the WinRT advertisement watcher in the app, a fake in tests).
/// Events are raised on the automation (UI) thread.
/// </summary>
public interface IAdvertisementSource
{
    event EventHandler<BleAdvertisement>? Received;

    /// <summary>Raised with a reason when scanning stops on its own (radio off, access denied, ...).</summary>
    event EventHandler<string>? Failed;

    /// <summary>Start scanning. Throws if Bluetooth can't be used.</summary>
    void Start();

    void Stop();
}
