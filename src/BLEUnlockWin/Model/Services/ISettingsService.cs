using BLEUnlockWin.Model.Bluetooth;

namespace BLEUnlockWin.Model.Services;

/// <summary>
/// The saved settings (the macOS app's UserDefaults). Implemented by <see cref="SettingsService"/>.
/// </summary>
public interface ISettingsService
{
    /// <summary>The current settings. Treat as read-only: <see cref="Change"/> replaces this object.</summary>
    Settings Settings { get; }

    /// <summary>Raised after the settings changed (already applied, before saving).</summary>
    event EventHandler? SettingsChanged;

    /// <summary>Edit a copy, validate it, replace <see cref="Settings"/>, raise <see cref="SettingsChanged"/> and save.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The result is invalid; nothing changed.</exception>
    /// <exception cref="IOException">Saving failed; the change is applied but not saved.</exception>
    /// <exception cref="UnauthorizedAccessException">Saving failed; the change is applied but not saved.</exception>
    void Change(Action<Settings> change);

    /// <summary>Record a monitored device (call <see cref="SaveSettings"/> to persist).</summary>
    void AddMonitoredUuid(Guid uuid);

    /// <summary>Forget a monitored device (call <see cref="SaveSettings"/> to persist).</summary>
    void RemoveMonitoredUuid(Guid uuid);

    /// <summary>Save a paired device, its key encrypted; raises <see cref="SettingsChanged"/> and saves.</summary>
    void AddPairedDevice(string identityAddress, string name, byte[] irk);

    /// <summary>Forget a paired device; raises <see cref="SettingsChanged"/> and saves.</summary>
    void RemovePairedDevice(string identityAddress);

    /// <summary>The paired devices with their keys decrypted (undecryptable ones skipped).</summary>
    IReadOnlyList<PairedIdentity> GetPairedIdentities();

    /// <summary>Save the current settings.</summary>
    void SaveSettings();
}
