using BLEUnlockWin.Model;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace BLEUnlockWin.Model.Services;

/// <summary>
/// Service for managing application settings
/// </summary>
public class SettingsService : IDisposable
{
    private readonly Dictionary<string, object> _settings = new();
    private readonly BleService _bleService;
    private readonly string _testFilePath;

    /// <summary>
    /// Create settings service with optional file path for persistence
    /// </summary>
    public SettingsService(string? filePath = null)
    {
        _testFilePath = filePath ?? Path.Combine(Path.GetTempPath(), "bleunlock_settings.json");
        _bleService = new BleService();
        
        // Initialize default settings
        _settings["UseLegacyProtocol"] = false;
        _settings["SelectedMode"] = "Default";
        _settings["AutoConnectEnabled"] = true;
    }

    /// <summary>
    /// Static singleton instance with default file path
    /// </summary>
    public static readonly SettingsService Instance = new SettingsService();

    /// <summary>
    /// Get default settings
    /// </summary>
    public static Settings GetDefaultSettings()
    {
        return new Settings
        {
            UnlockRssiThreshold = -60,
            LockRssiThreshold = -70,
            SignalTimeout = 5000,
            MonitoringUuids = new HashSet<Guid>(),
            UseLegacyProtocol = false,
            SelectedMode = "Default",
            AutoConnectEnabled = true
        };
    }

    /// <summary>
    /// Add a monitored UUID to the service
    /// </summary>
    public void AddMonitoredUuid(Guid uuid)
    {
        _bleService.AddMonitoredDevice(uuid);
    }

    /// <summary>
    /// Remove a monitored UUID from the service
    /// </summary>
    public void RemoveMonitoredUuid(Guid uuid)
    {
        _bleService.RemoveMonitoredDevice(uuid);
    }

    /// <summary>
    /// Save settings to file (throws if file doesn't exist)
    /// </summary>
    public void Save()
    {
        if (!File.Exists(_testFilePath))
            throw new FileNotFoundException("Settings file not found", _testFilePath);
            
        var options = new JsonSerializerOptions { WriteIndented = true };
        var settingsDict = new Dictionary<string, object>
        {
            ["UseLegacyProtocol"] = Settings.UseLegacyProtocol,
            ["SelectedMode"] = Settings.SelectedMode,
            ["AutoConnectEnabled"] = Settings.AutoConnectEnabled,
            ["UnlockRssiThreshold"] = Settings.UnlockRssiThreshold,
            ["LockRssiThreshold"] = Settings.LockRssiThreshold,
            ["SignalTimeout"] = Settings.SignalTimeout
        };
        
        File.WriteAllText(_testFilePath, JsonSerializer.Serialize(settingsDict, options));
    }

    public BleService GetBleService() => _bleService;

    /// <summary>
    /// Get current settings (returns default settings)
    /// </summary>
    public Settings Settings => GetDefaultSettings();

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

    public void Dispose()
    {
        _bleService.Dispose();
        GC.SuppressFinalize(this);
    }
}
