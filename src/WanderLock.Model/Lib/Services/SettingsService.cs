using System.Text.Json;

namespace WanderLock.Services;

/// <summary>
/// Loads and saves the application settings. The settings file is the full <see cref="WanderLock.Settings"/> object
/// serialized as JSON; properties missing from the file keep their default values.
/// </summary>
/// <remarks>
/// Settings change only through <see cref="Change"/>. <see cref="SettingsBinding"/> applies the changes to the running
/// services.
/// </remarks>
public sealed class SettingsService : ISettingsService
{
    private static readonly JsonSerializerOptions ReadOptions = new() { PropertyNameCaseInsensitive = true };
    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    private readonly Lock _fileLock = new();
    private readonly string _filePath;
    private readonly ILog _log;

    /// <summary>
    /// Load the settings file (defaults if missing or unreadable; each invalid value falls back to its default).
    /// </summary>
    /// <param name="filePath">The settings file; the app chooses it (<c>WindowsAppFiles</c>).</param>
    /// <param name="log">Told about each change, and about a file that can't be read or saved.</param>
    public SettingsService(string filePath, ILog log)
    {
        _filePath = filePath ?? throw new ArgumentNullException(nameof(filePath));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        Settings = File.Exists(_filePath) ? LoadSettingsFromFile() : GetDefaultSettings();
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
    /// Read and deserialize the settings file, falling back to defaults if it is unreadable
    /// </summary>
    private Settings LoadSettingsFromFile()
    {
        try
        {
            string json;
            lock (_fileLock)
            {
                json = File.ReadAllText(_filePath);
            }
            var settings = JsonSerializer.Deserialize<Settings>(json, ReadOptions) ?? GetDefaultSettings();
            settings.MonitoredDevices ??= [];
            settings.FollowedDevices ??= [];
            RemoveDamagedEntries(settings);
            JsonSerializer.Deserialize<RetiredSettings>(json, ReadOptions)?.ApplyTo(settings);
            settings.ResetInvalidValues();
            return settings;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _log.Problem("The settings file can't be read, so the defaults apply", ex);
            return GetDefaultSettings();
        }
    }

    /// <summary>
    /// Leave out what a damaged or hand-edited file holds but nothing can work with, and keep the rest: falling back to
    /// the defaults would lose every other setting and device
    /// </summary>
    private void RemoveDamagedEntries(Settings settings)
    {
        var damaged = settings.FollowedDevices.RemoveAll(f => f is null || string.IsNullOrWhiteSpace(f.Name));
        if (settings.PendingUpdate is { Version: null } or { ReleaseUrl: null })
        {
            settings.PendingUpdate = null; // the next check finds it again
            damaged++;
        }
        if (damaged > 0)
            _log.Info($"Damaged entries in the settings file, left out: {damaged}");
    }

    /// <summary>
    /// Save the current settings to file, creating the settings folder if needed
    /// </summary>
    private void Save()
    {
        var json = JsonSerializer.Serialize(Settings, WriteOptions);

        lock (_fileLock)
        {
            var directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            File.WriteAllText(_filePath, json);
        }
    }

    /// <summary>
    /// Change settings: <paramref name="change"/> edits a copy, which is validated, replaces <see cref="Settings"/>,
    /// reports the change and is saved.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The result is invalid; nothing changed.</exception>
    /// <exception cref="IOException">Saving failed; the change is applied but not saved.</exception>
    /// <exception cref="UnauthorizedAccessException">Saving failed; the change is applied but not saved.</exception>
    public void Change(Action<Settings> change)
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
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Problem("Saving the settings failed, so they apply only until the app stops", ex);
            throw;
        }
    }
}
