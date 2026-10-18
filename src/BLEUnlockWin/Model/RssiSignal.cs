namespace BLEUnlockWin.Model;

/// <summary>
/// Represents RSSI signal strength with display-friendly names
/// </summary>
public enum RssiSignal
{
    VeryWeak,  // -100 to -85
    Weak,      // -84 to -65
    Fair,      // -64 to -45
    Good,      // -44 to -25
    Excellent  // -24 to 0
}
