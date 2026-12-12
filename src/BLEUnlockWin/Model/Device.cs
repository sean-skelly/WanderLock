using System.Collections.Generic;

namespace BLEUnlockWin.Model;

/// <summary>
/// Represents a BLE device discovered during scanning
/// </summary>
public class Device : IEqualityComparer<object>, System.ComponentModel.INotifyPropertyChanged
{
    private readonly string _statusText;
    private int _rssi;

    /// <summary>Raised when <see cref="Rssi"/> changes, so the device list shows live readings.</summary>
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    public Device() : this(Guid.NewGuid()) { }

    public Device(Guid uuid) : this(uuid, null) { }

    /// <summary>
    /// Create device with UUID and optional name or MAC address
    /// </summary>
    public Device(Guid uuid, string? additionalInfo = null)
    {
        Id = uuid;
        
        // Try to determine if this is a name or MAC address
        bool isMacAddress = !string.IsNullOrWhiteSpace(additionalInfo) && 
                            AdditionalInfoLooksLikeMacAddress(additionalInfo);
        
        Name = isMacAddress ? "" : (additionalInfo ?? "");
        Address = string.IsNullOrWhiteSpace(additionalInfo) ? GenerateAddressFromUuid(uuid) : additionalInfo;
        
        Rssi = -90; // Default RSSI value
        IsMonitored = false;
        IsVisible = true;
        _statusText = $"Found: {Name ?? Uuid.ToString()}";
        
        // If MAC address is provided, add to historical UUIDs
        if (isMacAddress && !string.IsNullOrWhiteSpace(Address))
            HistoricalUuids.Add(uuid);
    }

    /// <summary>
    /// Collection of historical UUIDs associated with this device (for MAC reassignments, etc.)
    /// </summary>
    public List<Guid> HistoricalUuids { get; } = new();

    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string Address { get; set; } = "";
    public int Rssi
    {
        get => _rssi;
        set
        {
            if (_rssi == value)
                return;
            _rssi = value;
            PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Rssi)));
        }
    }
    public bool IsMonitored { get; set; }
    public bool IsVisible { get; set; }

    /// <summary>
    /// False while the device advertises from rotating random addresses that aren't recognised (listed in grey,
    /// as macOS lists devices without a known address); true for fixed addresses and recognised paired devices.
    /// </summary>
    public bool HasStableAddress { get; set; } = true;

    /// <summary>
    /// Gets the Uuid property (alias for Id)
    /// </summary>
    public Guid Uuid => Id;

    /// <summary>
    /// Status text based on device state
    /// </summary>
    public string StatusText => _statusText;

    /// <summary>
    /// Check if device is present (monitored AND visible)
    /// </summary>
    public bool IsPresent() => IsMonitored && IsVisible;

    private static string GenerateAddressFromUuid(Guid uuid)
    {
        // Generate a realistic MAC-like address from GUID
        var bytes = uuid.ToByteArray();
        return $"00:{bytes[5].ToString("x2")}:{bytes[6].ToString("x2")}:33:44:55";
    }

    /// <summary>
    /// Check if a string looks like a MAC address
    /// </summary>
    private static bool AdditionalInfoLooksLikeMacAddress(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return false;
        
        // MAC addresses have 17 characters with colons (e.g., AA:BB:CC:DD:EE:FF)
        return s.Length == 17 && s.Contains(":");
    }

    /// <summary>
    /// Equals based on Uuid (ID)
    /// </summary>
    public override bool Equals(object? obj)
    {
        if (obj is null)
            return false;
        if (ReferenceEquals(this, obj))
            return true;
        if (obj.GetType() != GetType())
            return false;

        var other = (Device)obj;
        return Uuid == other.Uuid;
    }

    /// <summary>
    /// Hash code based on Uuid
    /// </summary>
    public override int GetHashCode() => Id.GetHashCode();

    /// <summary>
    /// Returns the Name if set, otherwise returns the UUID as string
    /// </summary>
    public override string ToString() => !string.IsNullOrWhiteSpace(Name) ? Name : $"{{{Uuid}}}";

    /// <summary>
    /// Custom comparer that compares devices by UUID
    /// </summary>
    bool IEqualityComparer<object>.Equals(object? x, object? y)
    {
        if (x is null && y is null)
            return true;
        if (x is null || y is null)
            return false;

        var deviceX = x as Device;
        var deviceY = y as Device;

        if (deviceX == null || deviceY == null)
            return false;

        return deviceX.Uuid == deviceY.Uuid;
    }

    int IEqualityComparer<object>.GetHashCode(object obj) => ((Device)obj).Id.GetHashCode();
}
