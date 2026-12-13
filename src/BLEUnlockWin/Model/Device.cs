using System.ComponentModel;

namespace BLEUnlockWin.Model;

/// <summary>
/// A BLE device as listed in the Devices menu and the Status Window (the macOS app's <c>Device</c>).
/// Equal by <see cref="Uuid"/>. <see cref="Rssi"/> raises <see cref="PropertyChanged"/>, so lists show live readings.
/// </summary>
public sealed class Device : INotifyPropertyChanged
{
    private int _rssi = -90;

    /// <summary>Create a device with its stable ID and, if known, its Bluetooth address.</summary>
    public Device(Guid uuid, string address = "")
    {
        Uuid = uuid;
        Address = address;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>The stable ID used for monitoring (derived from the identity address).</summary>
    public Guid Uuid { get; }

    /// <summary>The Bluetooth address as AA:BB:CC:DD:EE:FF, or empty when unknown.</summary>
    public string Address { get; }

    public string Name { get; set; } = "";

    public int Rssi
    {
        get => _rssi;
        set
        {
            if (_rssi == value)
                return;
            _rssi = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Rssi)));
        }
    }

    public bool IsMonitored { get; set; }

    /// <summary>
    /// False while the device advertises from rotating random addresses that aren't recognised (listed in grey,
    /// as macOS lists devices without a known address); true for fixed addresses and recognised paired devices.
    /// </summary>
    public bool HasStableAddress { get; set; } = true;

    public override bool Equals(object? obj) => obj is Device other && Uuid == other.Uuid;

    public override int GetHashCode() => Uuid.GetHashCode();

    /// <summary>The name if set, otherwise the UUID in braces.</summary>
    public override string ToString() => !string.IsNullOrWhiteSpace(Name) ? Name : $"{{{Uuid}}}";
}
