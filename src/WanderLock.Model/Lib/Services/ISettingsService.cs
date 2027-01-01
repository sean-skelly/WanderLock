namespace WanderLock.Services;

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
    /// <returns>
    /// Why it couldn't be saved, or empty. The change applies either way, until the app stops, and the log has the error.
    /// Empty too if it isn't saved because of <see cref="Settings.IsFromNewerVersion"/>, which is known from the start.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">The result is invalid; nothing changed.</exception>
    string Change(Action<Settings> change);

    /// <summary>The devices followed by name.</summary>
    IReadOnlyList<FollowedIdentity> GetFollowedIdentities();
}
