namespace WanderLock.Services;

/// <summary>
/// Whether Bluetooth works: for the parts of the app that only report it. Part of <see cref="IBleService"/>.
/// </summary>
public interface IBluetoothStatus
{
    /// <summary>Whether Bluetooth scanning works.</summary>
    bool IsBluetoothAvailable { get; }

    /// <summary>Why Bluetooth is unavailable, or empty.</summary>
    string LastBluetoothError { get; }

    /// <summary>Raised when <see cref="IsBluetoothAvailable"/> changes.</summary>
    event EventHandler? BluetoothAvailabilityChanged;
}
