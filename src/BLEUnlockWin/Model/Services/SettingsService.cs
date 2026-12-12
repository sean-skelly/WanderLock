using BLEUnlockWin.Model;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace BLEUnlockWin.Model.Services;

/// <summary>
/// Service for managing application settings with persistence.
/// The settings file is the full <see cref="Model.Settings"/> object serialized as JSON;
/// properties missing from the file keep their default values.
/// </summary>
public class SettingsService : IDisposable
{
    private static readonly JsonSerializerOptions ReadOptions = new() { PropertyNameCaseInsensitive = true };
    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };
    private static readonly Lazy<SettingsService> LazyInstance = new(() => new SettingsService());

    private readonly Dictionary<string, object> _settings = new();
    private readonly object _fileLock = new();
    private readonly BleService _bleService;
    private readonly bool _ownsBleService;
    private readonly string _filePath;
    private readonly ISecretProtector _protector;
    private Settings _currentSettings;

    /// <summary>
    /// Default settings file: %APPDATA%\BLEUnlockWin\settings.json
    /// </summary>
    public static string DefaultFilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BLEUnlockWin", "settings.json");

    /// <summary>
    /// Create settings service with optional file path for persistence and optional shared BLE service.
    /// When <paramref name="bleService"/> is supplied it is shared, not owned, and is not disposed by this service.
    /// Monitored and paired devices stored in the file are registered with the BLE service on load.
    /// </summary>
    /// <param name="protector">Encrypts paired-device keys; defaults to DPAPI for the current user.</param>
    public SettingsService(string? filePath = null, BleService? bleService = null, ISecretProtector? protector = null)
    {
        _filePath = filePath ?? DefaultFilePath;
        _ownsBleService = bleService is null;
        _bleService = bleService ?? new BleService();
        _protector = protector ?? new Platform.DpapiSecretProtector();

        _currentSettings = File.Exists(_filePath) ? LoadSettingsFromFile() : GetDefaultSettings();
        RegisterMonitoredDevicesWithBleService();
        RegisterPairedDevicesWithBleService();
    }

    /// <summary>
    /// Lazily-created singleton with the default file path. Prefer the DI-registered instance;
    /// this is kept for callers outside the container.
    /// </summary>
    public static SettingsService Instance => LazyInstance.Value;

    /// <summary>
    /// Get default settings (the defaults are defined once, on <see cref="Model.Settings"/>)
    /// </summary>
    public static Settings GetDefaultSettings() => new();

    /// <summary>
    /// Current settings: the values loaded from file (or defaults), including any unsaved changes.
    /// </summary>
    public Settings Settings => _currentSettings;

    /// <summary>
    /// Start monitoring a device and record it in the settings (call <see cref="SaveSettings"/> to persist)
    /// </summary>
    public void AddMonitoredUuid(Guid uuid)
    {
        _currentSettings.MonitoringUuids.Add(uuid);
        _bleService.AddMonitoredDevice(uuid);
    }

    /// <summary>
    /// Stop monitoring a device and remove it from the settings (call <see cref="SaveSettings"/> to persist)
    /// </summary>
    public void RemoveMonitoredUuid(Guid uuid)
    {
        _currentSettings.MonitoringUuids.Remove(uuid);
        _bleService.RemoveMonitoredDevice(uuid);
    }

    /// <summary>
    /// Save a paired device (replacing one with the same identity address), its key encrypted, and start
    /// resolving its addresses. Saved immediately.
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
        RegisterPairedDevicesWithBleService();
        SaveSettings();
    }

    /// <summary>Forget a paired device and stop resolving its addresses. Saved immediately.</summary>
    public void RemovePairedDevice(string identityAddress)
    {
        _currentSettings.PairedDevices.RemoveAll(p => p.IdentityAddress.Equals(identityAddress, StringComparison.OrdinalIgnoreCase));
        RegisterPairedDevicesWithBleService();
        SaveSettings();
    }

    private static bool IsAddress(string value) =>
        System.Text.RegularExpressions.Regex.IsMatch(value ?? "", "^[0-9A-Fa-f]{2}(:[0-9A-Fa-f]{2}){5}$");

    /// <summary>
    /// Hand the paired devices to the BLE service. A key that can't be decrypted (for example, a settings file
    /// copied from another account) is skipped but kept in the file.
    /// </summary>
    private void RegisterPairedDevicesWithBleService()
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
        _bleService.SetPairedDevices(identities);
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
            settings.SelectedMode ??= "Default";
            return settings;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return GetDefaultSettings();
        }
    }

    private void RegisterMonitoredDevicesWithBleService()
    {
        foreach (var uuid in _currentSettings.MonitoringUuids)
        {
            _bleService.AddMonitoredDevice(uuid);
        }
    }

    /// <summary>
    /// Get the current settings
    /// </summary>
    public Settings LoadSettings() => _currentSettings;

    /// <summary>
    /// Reload settings from file (defaults if the file does not exist), discarding unsaved changes.
    /// Monitored devices from the file are registered with the BLE service.
    /// </summary>
    public void LoadFromFile()
    {
        _currentSettings = File.Exists(_filePath) ? LoadSettingsFromFile() : GetDefaultSettings();
        RegisterMonitoredDevicesWithBleService();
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
    /// Save settings to file (deprecated - use SaveSettings instead)
    /// </summary>
    public void Save()
    {
        SaveSettings();
    }

    /// <summary>
    /// Copy every setting except the monitored-device set from <paramref name="newSettings"/>.
    /// Monitored devices are changed only through <see cref="AddMonitoredUuid"/> and
    /// <see cref="RemoveMonitoredUuid"/>, which keep the BLE service in sync.
    /// </summary>
    public void UpdateSettings(Settings newSettings)
    {
        _currentSettings.UnlockRssiThreshold = newSettings.UnlockRssiThreshold;
        _currentSettings.LockRssiThreshold = newSettings.LockRssiThreshold;
        _currentSettings.AutoCheckUpdates = newSettings.AutoCheckUpdates;
        _currentSettings.UseLegacyProtocol = newSettings.UseLegacyProtocol;
        _currentSettings.SelectedMode = newSettings.SelectedMode;
        _currentSettings.AutoConnectEnabled = newSettings.AutoConnectEnabled;
        _currentSettings.SignalTimeout = newSettings.SignalTimeout;
        _currentSettings.DelayToLock = newSettings.DelayToLock;
        _currentSettings.LockOnSignalLoss = newSettings.LockOnSignalLoss;
        _currentSettings.PreventLockWhileActive = newSettings.PreventLockWhileActive;
        _currentSettings.UnlockDeviceLogic = newSettings.UnlockDeviceLogic;
        _currentSettings.LockDeviceLogic = newSettings.LockDeviceLogic;
        _currentSettings.UnlockStrategy = newSettings.UnlockStrategy;
        _currentSettings.LockEnabled = newSettings.LockEnabled;
        _currentSettings.UnlockEnabled = newSettings.UnlockEnabled;
        _currentSettings.MinimumRssi = newSettings.MinimumRssi;
        _currentSettings.TurnOffScreenOnLock = newSettings.TurnOffScreenOnLock;
        _currentSettings.UseScreensaverToLock = newSettings.UseScreensaverToLock;
        _currentSettings.PauseMediaWhileLocked = newSettings.PauseMediaWhileLocked;
        _currentSettings.NotifyOnLock = newSettings.NotifyOnLock;
    }

    /// <summary>
    /// Get a setting value
    /// </summary>
    public T? GetValue<T>(string key, T defaultValue)
    {
        if (_settings.TryGetValue(key, out var value))
        {
            return (T)value!;
        }
        return defaultValue;
    }

    /// <summary>
    /// Set a setting value
    /// </summary>
    public void SetValue(string key, object value)
    {
        _settings[key] = value;
    }

    /// <summary>
    /// Reset all settings to defaults and persist. The monitored-device set is kept.
    /// </summary>
    public void ResetToDefaults()
    {
        UpdateSettings(GetDefaultSettings());
        SaveSettings();
    }

    public BleService GetBleService() => _bleService;

    public void Dispose()
    {
        if (_ownsBleService)
            _bleService.Dispose();
        GC.SuppressFinalize(this);
    }
}
