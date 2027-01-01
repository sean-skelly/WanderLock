using System.Text.Json;

namespace WanderLock.Services;

/// <summary>
/// Loads and saves the application settings. What is saved is the full <see cref="WanderLock.Settings"/> object as JSON, with
/// whatever another version of the app saved in it (<see cref="SavedSettings"/>).
/// </summary>
/// <remarks>
/// Settings change only through <see cref="Change"/>. <see cref="SettingsBinding"/> applies the changes to the running
/// services.
/// </remarks>
public sealed class SettingsService : ISettingsService
{
    private readonly ISettingsStore _store;
    private readonly ILog _log;
    private readonly string _version;
    private SavedSettings _saved = SavedSettings.None;
    private bool _savedIsUnreadable;

    /// <summary>
    /// Load the saved settings (defaults if missing or unreadable; each one that can't be understood falls back alone).
    /// </summary>
    /// <param name="store">Where they are saved: a file in the app (<see cref="SettingsFile"/>).</param>
    /// <param name="log">Told about each change, and about a file that can't be read or saved.</param>
    /// <param name="version">This version of the app, which is saved with the settings; tests may leave it out.</param>
    public SettingsService(ISettingsStore store, ILog log, string version = "")
    {
        _version = version ?? throw new ArgumentNullException(nameof(version));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        Settings = Load();
    }

    private readonly SingleListener<Action> _listener = new();

    /// <summary>Report each change of the settings (already applied, before saving) to the one listener.</summary>
    public IDisposable Listen(Action settingsChanged) => _listener.Listen(settingsChanged);

    /// <summary>
    /// Get default settings (the defaults are defined once, on <see cref="WanderLock.Settings"/>)
    /// </summary>
    public static Settings GetDefaultSettings() => new();

    /// <summary>
    /// Current settings. Treat as read-only: change them with <see cref="Change"/>, which replaces this object.
    /// </summary>
    public Settings Settings { get; private set; }

    /// <summary>The devices followed by name, as Bluetooth uses them.</summary>
    public IReadOnlyList<FollowedIdentity> GetFollowedIdentities() =>
        [.. Settings.FollowedDevices.Select(f => new FollowedIdentity(f.Name, f.CompanyId, f.Model))];

    /// <summary>
    /// Read the saved settings, falling back to defaults if there are none or they are unreadable
    /// </summary>
    private Settings Load()
    {
        try
        {
            if (_store.Read() is not { } json)
                return GetDefaultSettings();
            _saved = SavedSettings.Parse(json);
            var settings = _saved.Read(out var notUnderstood);
            if (notUnderstood.Count > 0)
                _log.Info($"Not understood in the settings, so left as they are and not used: {string.Join(", ", notUnderstood)}");
            if (settings.IsFromNewerVersion)
                _log.Info($"The settings are from a newer version of the app, which is needed to change them. Until then, nothing is saved or unlocked");
            return settings;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _log.Problem("The settings file can't be read, so the defaults apply", ex);
            _savedIsUnreadable = true;
            return GetDefaultSettings();
        }
    }

    /// <summary>
    /// Save the current settings, unless they need a newer version. What couldn't be read is backed up first, since it may
    /// hold the user's devices, and so is what an earlier version saved; if that fails, it isn't replaced either.
    /// </summary>
    private void Save()
    {
        if (Settings.IsFromNewerVersion)
            return;
        if (_savedIsUnreadable)
        {
            _store.MakeBackup(SettingsBackup.Unreadable);
            _savedIsUnreadable = false;
            _log.Info($"Backed up the settings file that couldn't be read");
        }
        else if (_saved.AreFromBefore(_version))
        {
            _store.MakeBackup(SettingsBackup.EarlierVersion);
        }
        var updated = _saved.With(Settings, _version);
        _store.Write(updated.ToJson());
        _saved = updated;
    }

    /// <summary>
    /// Change settings: <paramref name="change"/> edits a copy, which is validated, replaces <see cref="Settings"/>,
    /// reports the change and is saved.
    /// </summary>
    /// <returns>Why it couldn't be saved, or empty. The change applies either way, until the app stops, and the log has the error.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The result is invalid; nothing changed.</exception>
    public string Change(Action<Settings> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var updated = Settings.Clone();
        change(updated);
        updated.Validate();

        var before = Settings;
        Settings = updated;
        foreach (var changed in SettingsText.Changes(before, updated))
            _log.Info($"Setting changed: {changed}");
        _listener.Current?.Invoke();
        try
        {
            Save();
            return "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Problem("Saving the settings failed, so they apply only until the app stops", ex);
            return ex.Message;
        }
    }
}
