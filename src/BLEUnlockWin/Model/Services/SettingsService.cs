using BLEUnlockWin.Model;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace BLEUnlockWin.Model.Services;

/// <summary>
/// Loads and saves the application settings. The settings file is the full <see cref="Model.Settings"/> object
/// serialized as JSON; properties missing from the file keep their default values.
/// </summary>
/// <remarks>
/// Settings change only through <see cref="Change"/>, <see cref="AddMonitoredUuid"/>/<see cref="RemoveMonitoredUuid"/>
/// and the paired-device methods. <see cref="SettingsBinding"/> applies them to the running services.
/// </remarks>
public sealed class SettingsService : ISettingsService, IDisposable
{
    private static readonly JsonSerializerOptions ReadOptions = new() { PropertyNameCaseInsensitive = true };
    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    private readonly object _fileLock = new();
    private readonly string _filePath;
    private readonly ISecretProtector _protector;
    private Settings _currentSettings;

    /// <summary>
    /// Default settings file: %APPDATA%\BLEUnlockWin\settings.json
    /// </summary>
    public static string DefaultFilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BLEUnlockWin", "settings.json");

    /// <summary>
    /// Load the settings file (defaults if missing or unreadable; invalid values fall back to their defaults).
    /// </summary>
    /// <param name="filePath">The settings file, usually <see cref="DefaultFilePath"/>.</param>
    /// <param name="protector">Encrypts paired-device keys (DPAPI for the current user in the app).</param>
    public SettingsService(string filePath, ISecretProtector protector)
    {
        _filePath = filePath ?? throw new ArgumentNullException(nameof(filePath));
        _protector = protector ?? throw new ArgumentNullException(nameof(protector));
        _currentSettings = File.Exists(_filePath) ? LoadSettingsFromFile() : GetDefaultSettings();
    }

    /// <summary>Raised after the settings changed (already applied, before saving).</summary>
    public event EventHandler? SettingsChanged;

    /// <summary>
    /// Get default settings (the defaults are defined once, on <see cref="Model.Settings"/>)
    /// </summary>
    public static Settings GetDefaultSettings() => new();

    /// <summary>
    /// Current settings. Treat as read-only: change them with <see cref="Change"/>, which replaces this object.
    /// </summary>
    public Settings Settings => _currentSettings;

    /// <summary>
    /// Record a monitored device (call <see cref="SaveSettings"/> to persist). Bluetooth is told separately.
    /// </summary>
    public void AddMonitoredUuid(Guid uuid)
    {
        _currentSettings.MonitoringUuids.Add(uuid);
    }

    /// <summary>
    /// Forget a monitored device (call <see cref="SaveSettings"/> to persist). Bluetooth is told separately.
    /// </summary>
    public void RemoveMonitoredUuid(Guid uuid)
    {
        _currentSettings.MonitoringUuids.Remove(uuid);
    }

    /// <summary>
    /// Save a paired device (replacing one with the same identity address), its key encrypted. Raises
    /// <see cref="SettingsChanged"/> and is saved immediately.
    /// </summary>
    /// <param name="identityAddress">"AA:BB:CC:DD:EE:FF"</param>
    /// <param name="irk">Its 16-byte Identity Resolving Key, most significant byte first.</param>
    public void AddPairedDevice(string identityAddress, string name, byte[] irk)
    {
        ArgumentNullException.ThrowIfNull(irk);
        if (!IsAddress(identityAddress))
            throw new ArgumentException("Expected an address like AA:BB:CC:DD:EE:FF.", nameof(identityAddress));
        if (irk.Length != Bluetooth.ResolvablePrivateAddress.IrkLength)
            throw new ArgumentException("An Identity Resolving Key is 16 bytes.", nameof(irk));

        var address = identityAddress.ToUpperInvariant();
        _currentSettings.PairedDevices.RemoveAll(p => p.IdentityAddress.Equals(address, StringComparison.OrdinalIgnoreCase));
        _currentSettings.PairedDevices.Add(new PairedDevice(address, name, Convert.ToBase64String(_protector.Protect(irk))));
        SettingsChanged?.Invoke(this, EventArgs.Empty);
        SaveSettings();
    }

    /// <summary>Forget a paired device. Raises <see cref="SettingsChanged"/> and is saved immediately.</summary>
    public void RemovePairedDevice(string identityAddress)
    {
        _currentSettings.PairedDevices.RemoveAll(p => p.IdentityAddress.Equals(identityAddress, StringComparison.OrdinalIgnoreCase));
        SettingsChanged?.Invoke(this, EventArgs.Empty);
        SaveSettings();
    }

    private static bool IsAddress(string value) =>
        System.Text.RegularExpressions.Regex.IsMatch(value ?? "", "^[0-9A-Fa-f]{2}(:[0-9A-Fa-f]{2}){5}$");

    /// <summary>
    /// The paired devices with their keys decrypted. A key that can't be decrypted (for example, a settings
    /// file copied from another account) is skipped but kept in the file.
    /// </summary>
    public IReadOnlyList<Bluetooth.PairedIdentity> GetPairedIdentities()
    {
        var identities = new List<Bluetooth.PairedIdentity>();
        foreach (var device in _currentSettings.PairedDevices)
        {
            try
            {
                var irk = _protector.Unprotect(Convert.FromBase64String(device.ProtectedIrk));
                identities.Add(new Bluetooth.PairedIdentity(device.IdentityAddress, device.Name, irk));
            }
            catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or FormatException)
            {
                System.Diagnostics.Debug.WriteLine($"[Settings] Skipping paired device {device.IdentityAddress}: {ex.Message}");
            }
        }
        return identities;
    }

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
            settings.MonitoringUuids ??= new HashSet<Guid>();
            settings.PairedDevices ??= new List<PairedDevice>();
            return WithValidValues(settings);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return GetDefaultSettings();
        }
    }

    /// <summary>
    /// Settings that fail <see cref="Settings.Validate"/> (a hand-edited file) fall back to the defaults,
    /// keeping the monitored and paired devices.
    /// </summary>
    private static Settings WithValidValues(Settings loaded)
    {
        try
        {
            loaded.Validate();
            return loaded;
        }
        catch (ArgumentOutOfRangeException)
        {
            return new Settings { MonitoringUuids = loaded.MonitoringUuids, PairedDevices = loaded.PairedDevices };
        }
    }

    /// <summary>
    /// Save the current settings to file, creating the settings folder if needed
    /// </summary>
    public void SaveSettings()
    {
        var json = JsonSerializer.Serialize(_currentSettings, WriteOptions);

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
    /// raises <see cref="SettingsChanged"/> and is saved.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The result is invalid; nothing changed.</exception>
    /// <exception cref="IOException">Saving failed; the change is applied but not saved.</exception>
    /// <exception cref="UnauthorizedAccessException">Saving failed; the change is applied but not saved.</exception>
    public void Change(Action<Settings> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var updated = _currentSettings.Clone();
        change(updated);
        updated.Validate();

        _currentSettings = updated;
        SettingsChanged?.Invoke(this, EventArgs.Empty);
        SaveSettings();
    }

    public void Dispose() { }
}
