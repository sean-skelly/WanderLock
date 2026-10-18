namespace BLEUnlockWin.Model;

/// <summary>
/// Application settings model for persistence
/// </summary>
public class Settings
{
    /// <summary>
    /// RSSI threshold for device unlock - signals stronger than this will trigger unlock
    /// </summary>
    public int UnlockRssiThreshold { get; set; } = -60;

    /// <summary>
    /// RSSI threshold for lock requirement (more negative than unlock)
    /// </summary>
    public int LockRssiThreshold { get; set; } = -70;

    /// <summary>
    /// Whether to automatically check for updates
    /// </summary>
    public bool AutoCheckUpdates { get; set; } = true;

    /// <summary>
    /// Legacy protocol mode (for backwards compatibility)
    /// </summary>
    public bool UseLegacyProtocol { get; set; } = false;

    /// <summary>
    /// Selected operation mode
    /// </summary>
    public string SelectedMode { get; set; } = "Default";

    /// <summary>
    /// Whether to enable auto-connect
    /// </summary>
    public bool AutoConnectEnabled { get; set; } = true;

    /// <summary>
    /// Signal timeout in milliseconds
    /// </summary>
    public int SignalTimeout { get; set; } = 5000;

    /// <summary>
    /// Set of monitored UUIDs for the device
    /// </summary>
    public HashSet<Guid> MonitoringUuids { get; set; } = new();

    /// <summary>
    /// Validate settings are within acceptable ranges
    /// </summary>
    public void Validate()
    {
        if (UnlockRssiThreshold >= 0)
            throw new ArgumentOutOfRangeException(nameof(UnlockRssiThreshold), "RSSI threshold must be negative");
        
        if (LockRssiThreshold > UnlockRssiThreshold)
            throw new ArgumentOutOfRangeException(nameof(LockRssiThreshold), "Lock RSSI threshold must be worse than unlock threshold");
        
        if (SignalTimeout <= 0)
            throw new ArgumentOutOfRangeException(nameof(SignalTimeout), "Signal timeout must be positive");
    }
}
