namespace BLEUnlock.Bluetooth;

/// <summary>
/// The names the system keeps for the Bluetooth LE devices paired with this PC, as macOS's Bluetooth database does
/// for the Mac app. A paired phone is heard under its fixed address but never advertises its name. In the app:
/// <c>WindowsPairedDeviceNames</c>.
/// </summary>
public interface IPairedDeviceNames
{
    /// <summary>Each paired device's name by its fixed address; a snapshot, safe to read from any thread.</summary>
    IReadOnlyDictionary<ulong, string> Names { get; }
}
