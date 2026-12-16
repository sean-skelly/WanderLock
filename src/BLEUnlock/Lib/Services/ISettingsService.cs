namespace BLEUnlock.Services;

/// <summary>
/// The saved settings (the macOS app's UserDefaults). Implemented by <see cref="SettingsService"/>.
/// </summary>
public interface ISettingsService
{
    /// <summary>The current settings. Treat as read-only: <see cref="Change"/> replaces this object.</summary>
    Settings Settings { get; }

    /// <summary>
    /// Report each change of the settings to <paramref name="settingsChanged"/> (already applied, before saving), until
    /// the returned handle is disposed. The one listener is <see cref="SettingsBinding"/>, which hands changes on.
    /// </summary>
    /// <exception cref="InvalidOperationException">Someone already listens.</exception>
    IDisposable Listen(Action settingsChanged);

    /// <summary>
    /// The one way to change the settings: edit a copy, validate it, replace <see cref="Settings"/>, report the change
    /// and save.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The result is invalid; nothing changed.</exception>
    /// <exception cref="IOException">Saving failed; the change is applied but not saved.</exception>
    /// <exception cref="UnauthorizedAccessException">Saving failed; the change is applied but not saved.</exception>
    void Change(Action<Settings> change);

    /// <summary>The paired devices with their keys decrypted (undecryptable ones skipped).</summary>
    IReadOnlyList<PairedIdentity> GetPairedIdentities();

    /// <summary>The devices followed by name.</summary>
    IReadOnlyList<FollowedIdentity> GetFollowedIdentities();
}
